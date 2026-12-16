using System;
using System.Collections.Generic;
using System.Globalization;

namespace MepResizer.Core.Network
{
    /// <summary>How the design flow of a pipe was determined.</summary>
    public enum FlowBasis
    {
        None = 0,

        /// <summary>Sum of the known equipment flows and stub-out demands beyond the pipe.</summary>
        DownstreamEquipment = 1,

        /// <summary>Equipment flow minus what is already accounted for on the equipment side.</summary>
        UpstreamBalance = 2,

        /// <summary>No flow data on either side; the equipment flow was assumed.</summary>
        AssumedSourceFlow = 3,

        /// <summary>The pipe is part of a loop and was sized for the largest adjacent flow.</summary>
        LoopConservative = 4,

        /// <summary>The pipe is part of a loop and was left for the user to size.</summary>
        LoopSkipped = 5,

        /// <summary>Sum of the entered open stub-out demands downstream of this pipe.</summary>
        DownstreamStubOut = 6
    }

    public sealed class PipeFlow
    {
        public int NodeIndex { get; internal set; }
        public double FlowM3s { get; internal set; }
        public FlowBasis Basis { get; internal set; }
        public string Note { get; internal set; }
    }

    public sealed class FlowSolution
    {
        public FlowSolution()
        {
            PipeFlows = new Dictionary<int, PipeFlow>();
            Warnings = new List<string>();
        }

        public IDictionary<int, PipeFlow> PipeFlows { get; private set; }
        public IList<string> Warnings { get; private set; }

        /// <summary>
        /// Spanning tree used for the analysis: for every node, the node and the connection on
        /// its way to the root equipment (-1 for the root itself).
        /// </summary>
        public int[] ParentNode { get; internal set; }

        public int[] ParentEdge { get; internal set; }
    }

    /// <summary>
    /// Works out the design flow in every pipe of a network from the flow assigned to each
    /// root connector and the flows of connected equipment and open stub-out demands.
    ///
    /// The pipework is treated as a tree. Each connector of the root equipment feeds its own
    /// branch of the network (for example a supply side and a return side). For every pipe,
    /// its branch splits into the side toward the equipment and the far side:
    ///   * when all downstream terminals are known and include entered open stub-out demands,
    ///     their net demand is authoritative, even if it disagrees with source flow;
    ///   * otherwise, if every end on the far side is known, the flow is that side's net demand;
    ///   * otherwise, if every end on the equipment side is known, the flow is that side's
    ///     net supply;
    ///   * otherwise the root equipment's flow is assumed (conservative).
    /// When an open stub-out demand is entered downstream, those demands are authoritative:
    /// each branch uses its own demand and upstream headers use the sum of the remaining
    /// downstream demands, regardless of the equipment source flow. When there are no known
    /// downstream stub-out demands, the source/equipment balancing rules apply. Pipes on a
    /// loop cannot be resolved this way and are sized for the largest flow on the pipes feeding
    /// the loop.
    /// </summary>
    public static class NetworkFlowSolver
    {
        private sealed class Frame
        {
            public int Node;
            public int ParentEdge;
            public int Next;
        }

        public static FlowSolution Solve(NetworkGraph graph, double rootFlowM3s)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));

            var solution = new FlowSolution();
            int count = graph.Nodes.Count;
            int root = graph.RootIndex;
            int edgeCount = graph.Edges.Count;
            double rootFlow = Math.Abs(rootFlowM3s);

            // Adjacency over the nodes flow can pass through (root, pipes, fittings, accessories).
            var adjacency = new List<int>[count];
            for (int i = 0; i < count; i++) adjacency[i] = new List<int>();

            for (int i = 0; i < edgeCount; i++)
            {
                NetworkEdge edge = graph.Edges[i];
                if (!IsPassThrough(graph.Nodes[edge.NodeA].Kind) || !IsPassThrough(graph.Nodes[edge.NodeB].Kind))
                    continue;
                adjacency[edge.NodeA].Add(i);
                adjacency[edge.NodeB].Add(i);
            }

            // What each node's own terminals contribute.
            var sink = new double[count];
            var source = new double[count];
            var unknown = new int[count];
            var knownStubOuts = new int[count];
            var missingStubOuts = new List<string>();

            foreach (NetworkTerminal terminal in graph.Terminals)
            {
                if (terminal.NodeIndex < 0 || terminal.NodeIndex >= count) continue;
                if (!IsPassThrough(graph.Nodes[terminal.NodeIndex].Kind)) continue;

                if (terminal.FlowM3s.HasValue && terminal.FlowM3s.Value >= 0.0)
                {
                    double q = terminal.FlowM3s.Value;
                    if (terminal.IsOpenPipeEnd) knownStubOuts[terminal.NodeIndex]++;
                    // Equipment that feeds the run (an Out connector) supplies flow; everything
                    // else is taken to draw its design flow from the run. An open stub-out gets
                    // an In direction when its user-entered demand is applied.
                    if (terminal.Direction == PortDirection.Out) source[terminal.NodeIndex] += q;
                    else sink[terminal.NodeIndex] += q;
                }
                else
                {
                    unknown[terminal.NodeIndex]++;
                    if (terminal.IsOpenPipeEnd)
                        missingStubOuts.Add(string.IsNullOrWhiteSpace(terminal.Name) ? Describe(graph.Nodes[terminal.NodeIndex]) : terminal.Name);
                }
            }

            // Depth-first search from the root that finds bridges (connections whose removal
            // splits the network). Iterative, so long pipe runs cannot overflow the stack.
            var tin = new int[count];
            var low = new int[count];
            var parent = new int[count];
            var parentEdge = new int[count];
            for (int i = 0; i < count; i++)
            {
                tin[i] = -1;
                parent[i] = -1;
                parentEdge[i] = -1;
            }

            var isBridge = new bool[edgeCount];
            var postOrder = new List<int>(count);
            int timer = 0;
            var stack = new Stack<Frame>();

            tin[root] = low[root] = timer++;
            stack.Push(new Frame { Node = root, ParentEdge = -1, Next = 0 });

            while (stack.Count > 0)
            {
                Frame frame = stack.Peek();
                List<int> edges = adjacency[frame.Node];

                if (frame.Next < edges.Count)
                {
                    int edgeIndex = edges[frame.Next];
                    frame.Next++;
                    if (edgeIndex == frame.ParentEdge) continue;

                    NetworkEdge edge = graph.Edges[edgeIndex];
                    int other = edge.NodeA == frame.Node ? edge.NodeB : edge.NodeA;

                    if (tin[other] < 0)
                    {
                        parent[other] = frame.Node;
                        parentEdge[other] = edgeIndex;
                        tin[other] = low[other] = timer++;
                        stack.Push(new Frame { Node = other, ParentEdge = edgeIndex, Next = 0 });
                    }
                    else if (tin[other] < low[frame.Node])
                    {
                        low[frame.Node] = tin[other];
                    }
                }
                else
                {
                    stack.Pop();
                    postOrder.Add(frame.Node);

                    if (frame.ParentEdge >= 0)
                    {
                        int p = parent[frame.Node];
                        if (low[frame.Node] < low[p]) low[p] = low[frame.Node];
                        isBridge[frame.ParentEdge] = low[frame.Node] > tin[p];
                    }
                }
            }

            // For every node, the connection that leaves the root equipment on its way to the
            // root (its "branch"). Reverse post-order visits parents before children.
            var branchEdge = new int[count];
            var branchChild = new int[edgeCount];
            for (int i = 0; i < count; i++) branchEdge[i] = -1;
            for (int i = 0; i < edgeCount; i++) branchChild[i] = -1;

            for (int i = postOrder.Count - 1; i >= 0; i--)
            {
                int node = postOrder[i];
                int p = parent[node];
                if (p < 0) continue;

                if (p == root)
                {
                    branchEdge[node] = parentEdge[node];
                    branchChild[parentEdge[node]] = node;
                }
                else
                {
                    branchEdge[node] = branchEdge[p];
                }
            }

            // The root equipment feeds a branch through an Out (or bidirectional) connector and
            // draws from it through an In connector. Each branch keeps its own contribution so
            // that, for example, a supply side and a return side stay independent.
            var branchSource = new double[edgeCount];
            var branchSink = new double[edgeCount];
            var branchRootFlow = new double[edgeCount];
            var branchHasRootFlow = new bool[edgeCount];
            bool hasUnknownFeedingFlow = false;

            for (int i = 0; i < edgeCount; i++)
            {
                NetworkEdge edge = graph.Edges[i];
                if (!IsPassThrough(graph.Nodes[edge.NodeA].Kind) || !IsPassThrough(graph.Nodes[edge.NodeB].Kind))
                    continue;

                bool aIsRoot = edge.NodeA == root;
                bool bIsRoot = edge.NodeB == root;
                if (!aIsRoot && !bIsRoot) continue;

                int other = aIsRoot ? edge.NodeB : edge.NodeA;
                bool isBranchEdge = other != root && parent[other] == root && parentEdge[other] == i;

                if (aIsRoot)
                {
                    if (RootPortFeeds(graph, edge.PortA) && !HasRootPortFlow(graph, edge.PortA))
                        hasUnknownFeedingFlow = true;

                    double portFlow = FlowForRootPort(graph, edge.PortA, rootFlow);
                    AddRootContribution(graph, isBranchEdge ? i : -1, edge.PortA, portFlow,
                        branchSource, branchSink, branchRootFlow, branchHasRootFlow, source, sink);
                }

                if (bIsRoot)
                {
                    if (RootPortFeeds(graph, edge.PortB) && !HasRootPortFlow(graph, edge.PortB))
                        hasUnknownFeedingFlow = true;

                    double portFlow = FlowForRootPort(graph, edge.PortB, rootFlow);
                    AddRootContribution(graph, isBranchEdge ? i : -1, edge.PortB, portFlow,
                        branchSource, branchSink, branchRootFlow, branchHasRootFlow, source, sink);
                }
            }

            // When several feeding connectors exist and any lacks its own flow, each affected
            // run falls back to the equipment total; report that the split is uncertain.
            int feedingBranches = 0;
            for (int i = 0; i < edgeCount; i++)
            {
                if (branchSource[i] > 0.0) feedingBranches++;
            }

            if (feedingBranches > 1 && hasUnknownFeedingFlow)
            {
                solution.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                    "The equipment feeds {0} separate runs and at least one connector flow is missing. A full equipment flow was assumed for any such run; enter connector flows to resolve the split.",
                    feedingBranches));
            }

            // Roll the per-node sums up to the root so each node holds the totals of its subtree.
            foreach (int node in postOrder)
            {
                int p = parent[node];
                if (p < 0) continue;
                sink[p] += sink[node];
                source[p] += source[node];
                unknown[p] += unknown[node];
                knownStubOuts[p] += knownStubOuts[node];
            }

            double totalSink = sink[root];
            double totalSource = source[root];
            for (int i = 0; i < edgeCount; i++)
            {
                totalSink += branchSink[i];
                totalSource += branchSource[i];
            }

            // Flow through every bridge, i.e. every connection that is not part of a loop.
            var edgeFlow = new double[edgeCount];
            var edgeBasis = new FlowBasis[edgeCount];
            var edgeMismatch = new double[edgeCount];

            for (int i = 0; i < edgeCount; i++)
            {
                if (!isBridge[i]) continue;

                NetworkEdge edge = graph.Edges[i];
                int child = parentEdge[edge.NodeA] == i ? edge.NodeA : edge.NodeB;
                if (parentEdge[child] != i) continue; // not a tree edge (cannot happen for a bridge)

                // Far side: everything beyond the connection.
                double sourceFar = source[child];
                double sinkFar = sink[child];
                int unknownFar = unknown[child];
                bool farKnown = unknownFar == 0;
                double fromFar = Math.Abs(sinkFar - sourceFar);

                // Equipment side: the root connector plus the rest of the same branch.
                double sourceNear;
                double sinkNear;
                int unknownNear;
                bool nearKnown;

                if (parent[child] == root)
                {
                    sourceNear = branchSource[i];
                    sinkNear = branchSink[i];
                    unknownNear = 0;
                    nearKnown = true;
                }
                else
                {
                    int branch = branchEdge[child];
                    int branchRoot = branchChild[branch];
                    sourceNear = branchSource[branch] + (source[branchRoot] - sourceFar);
                    sinkNear = branchSink[branch] + (sink[branchRoot] - sinkFar);
                    unknownNear = unknown[branchRoot] - unknownFar;
                    // If the branch is part of a loop through the root equipment, the
                    // equipment's own contribution to this pipe cannot be told apart.
                    nearKnown = isBridge[branch] && unknownNear == 0;
                }

                double fromNear = Math.Abs(sourceNear - sinkNear);

                if (farKnown && knownStubOuts[child] > 0)
                {
                    // Tenant/open-end demands are the design load. Do not let a larger or
                    // smaller equipment connector flow override their sum on this branch.
                    edgeFlow[i] = fromFar;
                    edgeBasis[i] = FlowBasis.DownstreamStubOut;
                }
                else if (farKnown && nearKnown)
                {
                    edgeFlow[i] = Math.Max(fromFar, fromNear);
                    edgeBasis[i] = fromFar >= fromNear ? FlowBasis.DownstreamEquipment : FlowBasis.UpstreamBalance;
                    edgeMismatch[i] = Math.Abs(fromFar - fromNear);
                }
                else if (farKnown)
                {
                    edgeFlow[i] = fromFar;
                    edgeBasis[i] = FlowBasis.DownstreamEquipment;
                }
                else if (nearKnown)
                {
                    edgeFlow[i] = fromNear;
                    edgeBasis[i] = FlowBasis.UpstreamBalance;
                }
                else
                {
                    int branch = branchEdge[child];
                    edgeFlow[i] = branch >= 0 && branchHasRootFlow[branch]
                        ? branchRootFlow[branch]
                        : rootFlow;
                    edgeBasis[i] = FlowBasis.AssumedSourceFlow;
                }
            }

            solution.ParentNode = parent;
            solution.ParentEdge = parentEdge;

            // Assign a flow to every pipe.
            int assumedCount = 0;
            int loopCount = 0;
            int mismatchCount = 0;
            int unreachableCount = 0;

            foreach (NetworkNode node in graph.Nodes)
            {
                if (node.Kind != NodeKind.Pipe) continue;

                int index = node.Index;
                int treeEdge = parentEdge[index];
                double flow;
                FlowBasis basis;

                if (treeEdge < 0)
                {
                    // Not connected to the root equipment at all (the add-in never adds such
                    // pipes, but a hand-built graph may contain them).
                    flow = 0.0;
                    basis = FlowBasis.None;
                    unreachableCount++;
                }
                else if (isBridge[treeEdge])
                {
                    flow = edgeFlow[treeEdge];
                    basis = edgeBasis[treeEdge];

                    if (edgeMismatch[treeEdge] > 0.0)
                    {
                        double tolerance = Math.Max(1e-9, 0.01 * flow);
                        if (edgeMismatch[treeEdge] > tolerance)
                        {
                            mismatchCount++;
                            solution.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                                "{0}: the source flow and the downstream equipment or stub-out demands disagree; the larger value was used.",
                                Describe(node)));
                        }
                    }
                }
                else
                {
                    flow = LoopFlow(graph, adjacency, isBridge, edgeFlow, index, root, rootFlow, totalSource, totalSink);
                    basis = FlowBasis.LoopConservative;
                    loopCount++;
                }

                if (basis == FlowBasis.AssumedSourceFlow) assumedCount++;

                solution.PipeFlows[index] = new PipeFlow
                {
                    NodeIndex = index,
                    FlowM3s = flow,
                    Basis = basis,
                    Note = DescribeBasis(basis)
                };
            }

            if (rootFlow <= 0.0 && totalSource <= 0.0 && totalSink <= 0.0)
            {
                solution.Warnings.Add("The equipment flow is zero, so no pipe carries any flow.");
            }

            if (missingStubOuts.Count > 0)
            {
                solution.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                    "No flow was entered for open stub-out(s): {0}. Affected pipes may fall back to equipment source flow; enter each required tenant demand for demand-based sizing.",
                    string.Join(", ", missingStubOuts)));
            }

            if (assumedCount > 0)
            {
                solution.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                    "{0} pipe(s) have no flow data on either side and were sized for the full equipment flow.",
                    assumedCount));
            }

            if (loopCount > 0)
            {
                solution.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                    "{0} pipe(s) are part of a loop. Their flow split cannot be determined, so they were sized for the largest adjacent flow.",
                    loopCount));
            }

            if (unreachableCount > 0)
            {
                solution.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                    "{0} pipe(s) are not connected to the equipment and were not sized.",
                    unreachableCount));
            }

            if (mismatchCount > 0)
            {
                solution.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                    "{0} pipe(s) have a flow mismatch between the source connector and downstream equipment or stub-out demands.", mismatchCount));
            }

            return solution;
        }

        private static bool IsPassThrough(NodeKind kind)
        {
            return kind != NodeKind.Equipment;
        }

        private static bool HasRootPortFlow(NetworkGraph graph, int portIndex)
        {
            if (portIndex < 0 || portIndex >= graph.Nodes[graph.RootIndex].Ports.Count) return false;
            double? flow = graph.Nodes[graph.RootIndex].Ports[portIndex].FlowM3s;
            return flow.HasValue && flow.Value >= 0.0;
        }

        private static bool RootPortFeeds(NetworkGraph graph, int portIndex)
        {
            PortDirection direction = PortDirection.Out;
            if (portIndex >= 0 && portIndex < graph.Nodes[graph.RootIndex].Ports.Count)
                direction = graph.Nodes[graph.RootIndex].Ports[portIndex].Direction;
            return direction != PortDirection.In;
        }

        private static double FlowForRootPort(NetworkGraph graph, int portIndex, double fallbackFlow)
        {
            if (!HasRootPortFlow(graph, portIndex)) return fallbackFlow;
            return Math.Abs(graph.Nodes[graph.RootIndex].Ports[portIndex].FlowM3s.Value);
        }

        private static void AddRootContribution(
            NetworkGraph graph,
            int branchEdgeIndex,
            int portIndex,
            double rootFlow,
            double[] branchSource,
            double[] branchSink,
            double[] branchRootFlow,
            bool[] branchHasRootFlow,
            double[] source,
            double[] sink)
        {
            int root = graph.RootIndex;
            PortDirection direction = PortDirection.Out;
            if (portIndex >= 0 && portIndex < graph.Nodes[root].Ports.Count)
                direction = graph.Nodes[root].Ports[portIndex].Direction;

            bool feeds = direction != PortDirection.In;

            if (branchEdgeIndex >= 0)
            {
                branchRootFlow[branchEdgeIndex] += rootFlow;
                branchHasRootFlow[branchEdgeIndex] = true;
                if (feeds) branchSource[branchEdgeIndex] += rootFlow;
                else branchSink[branchEdgeIndex] += rootFlow;
            }
            else
            {
                // A second connector of the root equipment reaching the same pipework: keep the
                // contribution in the root's own totals.
                if (feeds) source[root] += rootFlow;
                else sink[root] += rootFlow;
            }
        }

        /// <summary>
        /// Largest flow among the connections leaving the loop that contains the pipe.
        /// A loop through the root equipment also carries the root flow itself.
        /// </summary>
        private static double LoopFlow(
            NetworkGraph graph,
            List<int>[] adjacency,
            bool[] isBridge,
            double[] edgeFlow,
            int startNode,
            int root,
            double rootFlow,
            double totalSource,
            double totalSink)
        {
            var seen = new HashSet<int>();
            var queue = new Queue<int>();
            seen.Add(startNode);
            queue.Enqueue(startNode);

            while (queue.Count > 0)
            {
                int node = queue.Dequeue();
                foreach (int edgeIndex in adjacency[node])
                {
                    if (isBridge[edgeIndex]) continue;
                    NetworkEdge edge = graph.Edges[edgeIndex];
                    int other = edge.NodeA == node ? edge.NodeB : edge.NodeA;
                    if (seen.Add(other)) queue.Enqueue(other);
                }
            }

            double best = -1.0;
            bool containsRoot = false;

            foreach (int node in seen)
            {
                if (node == root) containsRoot = true;
                foreach (int edgeIndex in adjacency[node])
                {
                    if (isBridge[edgeIndex] && edgeFlow[edgeIndex] > best)
                        best = edgeFlow[edgeIndex];
                }
            }

            if (containsRoot && rootFlow > best) best = rootFlow;
            if (best < 0.0) best = Math.Max(rootFlow, Math.Abs(totalSource - totalSink));
            return best;
        }

        private static string Describe(NetworkNode node)
        {
            if (!string.IsNullOrEmpty(node.Name)) return node.Name;
            if (!string.IsNullOrEmpty(node.Key)) return node.Key;
            return "Pipe #" + node.Index.ToString(CultureInfo.InvariantCulture);
        }

        public static string DescribeBasis(FlowBasis basis)
        {
            switch (basis)
            {
                case FlowBasis.DownstreamEquipment:
                    return "Sum of connected equipment flows and stub-out demands beyond this pipe";
                case FlowBasis.DownstreamStubOut:
                    return "Sum of entered open stub-out demands beyond this pipe; equipment source flow ignored";
                case FlowBasis.UpstreamBalance:
                    return "Source connector flow minus the flow already accounted for on the equipment side";
                case FlowBasis.AssumedSourceFlow:
                    return "No flow data on either side; the equipment flow was assumed";
                case FlowBasis.LoopConservative:
                    return "Part of a loop; sized for the largest adjacent flow";
                case FlowBasis.LoopSkipped:
                    return "Part of a loop; left unchanged";
                default:
                    return string.Empty;
            }
        }
    }
}
