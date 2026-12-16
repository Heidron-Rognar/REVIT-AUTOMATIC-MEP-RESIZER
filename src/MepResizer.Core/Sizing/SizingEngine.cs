using System;
using System.Collections.Generic;
using System.Globalization;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;

namespace MepResizer.Core.Sizing
{
    /// <summary>
    /// Selects a size for every pipe of a network from the design flows and a rule set,
    /// works out which fittings and valves must change with the pipes, and calculates the
    /// pressure loss of every item along each run.
    /// </summary>
    public static class SizingEngine
    {
        private const double Tolerance = 1e-9;

        /// <summary>Nominal diameters closer than 0.01 mm are considered the same size.</summary>
        private const double NominalMatchToleranceM = 1e-5;

        /// <summary>
        /// Two sizes count as the same when they differ by less than 0.5 %: enough to absorb
        /// the rounding of a model's diameters, far below the step between two pipe sizes.
        /// </summary>
        private static bool SameSize(double a, double b)
        {
            return Math.Abs(a - b) <= Math.Max(1e-4, 0.005 * Math.Max(a, b));
        }

        public static SizingReport Size(NetworkGraph graph, RuleSet rules, double rootFlowM3s)
        {
            return Size(graph, rules, rootFlowM3s, null, null);
        }

        /// <summary>
        /// Sizes a network. <paramref name="typeProvider"/> finds the type a fitting or
        /// valve must switch to when its size changes; without one, such items are only
        /// reported.
        /// </summary>
        public static SizingReport Size(
            NetworkGraph graph,
            RuleSet rules,
            double rootFlowM3s,
            IFittingTypeProvider typeProvider)
        {
            return Size(graph, rules, rootFlowM3s, typeProvider, null);
        }

        /// <summary>
        /// Sizes a network. <paramref name="connectorProvider"/> recognises pipe items
        /// whose connector diameters follow the pipes directly instead of requiring a
        /// size-coded family type.
        /// </summary>
        public static SizingReport Size(
            NetworkGraph graph,
            RuleSet rules,
            double rootFlowM3s,
            IFittingTypeProvider typeProvider,
            IFittingConnectorProvider connectorProvider)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (rules == null) throw new ArgumentNullException(nameof(rules));

            FlowSolution solution = NetworkFlowSolver.Solve(graph, rootFlowM3s);
            FluidProperties fluid = rules.GetFluid();
            FrictionModel friction = rules.GetFrictionModel();

            var report = new SizingReport
            {
                RootName = graph.Root.Name,
                RootFlowM3s = Math.Abs(rootFlowM3s)
            };

            foreach (string warning in solution.Warnings)
                report.Warnings.Add(warning);

            var results = new Dictionary<int, PipeSizingResult>();
            var candidates = new Dictionary<int, IList<PipeSize>>();

            foreach (NetworkNode node in graph.Nodes)
            {
                if (node.Kind != NodeKind.Pipe) continue;

                PipeSizingResult result = CreateResult(graph, node);
                results[node.Index] = result;
                report.Pipes.Add(result);

                PipeFlow pipeFlow;
                if (solution.PipeFlows.TryGetValue(node.Index, out pipeFlow) && pipeFlow != null)
                {
                    result.FlowM3s = pipeFlow.FlowM3s;
                    result.FlowBasis = pipeFlow.Basis;
                }

                // Hydraulic state of the pipe as it is today, for comparison and for the
                // total head-loss calculation of pipes that are left alone.
                double existingInner = node.InnerDiameterM > 0.0 ? node.InnerDiameterM : node.NominalDiameterM;
                if (existingInner > 0.0 && result.FlowM3s > 0.0)
                {
                    result.CurrentVelocity = HydraulicCalculator.Velocity(result.FlowM3s, existingInner);
                    result.CurrentGradientPaPerM = HydraulicCalculator.HeadLossGradientPaPerM(result.FlowM3s, existingInner, fluid, friction);
                    result.CurrentHeadLossPa = result.CurrentGradientPaPerM * result.LengthM;
                }

                if (!rules.Matches(node.SystemName, node.PipeTypeName))
                {
                    result.Status = SizingStatus.SkippedByFilter;
                    result.Notes = "Excluded by the rule set filters.";
                    continue;
                }

                if (pipeFlow == null || pipeFlow.FlowM3s <= 0.0)
                {
                    result.Status = SizingStatus.NoFlow;
                    result.Notes = "The pipe carries no flow.";
                    continue;
                }

                if (pipeFlow.Basis == FlowBasis.LoopConservative && rules.Loops == LoopPolicy.Skip)
                {
                    result.Status = SizingStatus.LoopSkipped;
                    result.Notes = "The pipe is on a loop and the rule set leaves loops unchanged.";
                    continue;
                }

                string source;
                IList<PipeSize> sizes = GetCandidates(node, rules, out source);
                candidates[node.Index] = sizes;
                result.SizeSource = source;

                if (sizes.Count == 0)
                {
                    result.Status = SizingStatus.NoSizeTable;
                    result.Notes = "No size table is available for this pipe type.";
                    continue;
                }

                SelectSize(result, node, sizes, rules, fluid, friction);

                if (!node.IsResizable)
                    result.Status |= SizingStatus.NotResizable;
            }

            // Fittings and inline accessories.
            var fittings = new List<FittingResult>();
            var fittingByNode = new Dictionary<int, FittingResult>();
            List<NetworkEdge>[] edgesByNode = BuildEdgeAdjacency(graph);

            foreach (NetworkNode node in graph.Nodes)
            {
                if (node.Kind != NodeKind.PassThrough) continue;

                var fitting = new FittingResult
                {
                    NodeIndex = node.Index,
                    Key = node.Key,
                    EquipmentName = graph.Root.Name,
                    Name = node.Name,
                    FamilyName = node.FamilyName ?? string.Empty,
                    IsAccessory = node.IsAccessory,
                    HasCurrentSize = node.SizeM > 0.0,
                    CurrentSizeM = node.SizeM,
                    Notes = string.Empty,
                    PipeKeys = new List<string>(),
                    ReachedPipes = new List<int>(),
                    LossData = node.Loss,
                    LossLabel = string.Empty
                };

                fittings.Add(fitting);
                fittingByNode[node.Index] = fitting;
            }

            foreach (FittingResult fitting in fittings)
                EvaluateFitting(graph, rules, fluid, typeProvider, connectorProvider, edgesByNode, results, fitting);

            // Pressure loss from the equipment to every end of the run.
            BuildPaths(graph, rules, solution, report);

            if (rules.MaxTotalHeadLossPa.HasValue)
            {
                ApplyTotalHeadLossRule(
                    graph, rules, fluid, friction, typeProvider, connectorProvider, edgesByNode,
                    results, candidates, fittingByNode, report);
            }

            foreach (PathResult path in report.Paths)
            {
                UpdatePathTotals(path, results, fittingByNode, rules);
                BuildPathItems(path, results, fittingByNode, rules);
            }

            foreach (FittingResult fitting in fittings)
                report.Fittings.Add(fitting);

            return report;
        }

        private static PipeSizingResult CreateResult(NetworkGraph graph, NetworkNode node)
        {
            return new PipeSizingResult
            {
                NodeIndex = node.Index,
                Key = node.Key,
                EquipmentName = graph.Root.Name,
                PipeName = node.Name,
                PipeTypeName = node.PipeTypeName,
                SystemName = node.SystemName,
                SizeSource = node.SizeSource,
                LengthM = node.LengthM,
                HasCurrentSize = node.NominalDiameterM > 0.0,
                CurrentNominalM = node.NominalDiameterM,
                CurrentInnerM = node.InnerDiameterM,
                CurrentConnectorM = node.ConnectorDiameterM,
                FlowBasis = FlowBasis.None,
                Notes = string.Empty
            };
        }

        /// <summary>
        /// Sizes that may be selected for a pipe: the pipe type's own table when it has one,
        /// otherwise the built-in table if the rule set allows it.
        /// </summary>
        public static IList<PipeSize> GetCandidates(NetworkNode node, RuleSet rules, out string source)
        {
            var usable = new List<PipeSize>();

            if (node.CandidateSizes != null && node.CandidateSizes.Count > 0)
            {
                foreach (PipeSize size in node.CandidateSizes)
                {
                    if (size != null && size.InnerDiameterM > 0.0 && size.UsedInSizing)
                        usable.Add(size);
                }

                if (usable.Count == 0)
                {
                    foreach (PipeSize size in node.CandidateSizes)
                    {
                        if (size != null && size.InnerDiameterM > 0.0)
                            usable.Add(size);
                    }
                }

                usable.Sort(CompareSizes);
                source = string.IsNullOrEmpty(node.SizeSource) ? "Pipe type size table" : node.SizeSource;
                return usable;
            }

            if (rules.UseFallbackSizeTable)
            {
                source = "Built-in size table (steel Schedule 40)";
                return StandardPipeSizes.MetricSteelSchedule40();
            }

            source = string.Empty;
            return usable;
        }

        private static int CompareSizes(PipeSize a, PipeSize b)
        {
            int byInner = a.InnerDiameterM.CompareTo(b.InnerDiameterM);
            return byInner != 0 ? byInner : a.NominalDiameterM.CompareTo(b.NominalDiameterM);
        }

        private static void SelectSize(
            PipeSizingResult result,
            NetworkNode node,
            IList<PipeSize> sizes,
            RuleSet rules,
            FluidProperties fluid,
            FrictionModel friction)
        {
            double flow = result.FlowM3s;

            // Existing size: look up its inner diameter in the size table.
            PipeSize current = FindByNominal(sizes, node.NominalDiameterM);
            double currentInner = current != null ? current.InnerDiameterM : node.InnerDiameterM;
            bool approximate = false;
            if (currentInner <= 0.0 && node.NominalDiameterM > 0.0)
            {
                currentInner = node.NominalDiameterM;
                approximate = true;
            }

            result.CurrentInnerM = currentInner;
            if (approximate) result.Status |= SizingStatus.ExistingSizeApproximate;

            // Smallest size that meets every limit; failing that, the smallest that meets the
            // maximum limits; failing that, the largest size there is.
            PipeSize firstMeetingAll = null;
            PipeSize firstMeetingMax = null;

            foreach (PipeSize size in sizes)
            {
                double velocity = HydraulicCalculator.Velocity(flow, size.InnerDiameterM);
                double gradient = HydraulicCalculator.HeadLossGradientPaPerM(flow, size.InnerDiameterM, fluid, friction);

                if (!MeetsMaximums(velocity, gradient, rules)) continue;
                if (firstMeetingMax == null) firstMeetingMax = size;

                if (MeetsMinimum(velocity, rules))
                {
                    firstMeetingAll = size;
                    break;
                }
            }

            PipeSize chosen;
            SizingStatus status;
            string note;

            if (firstMeetingAll != null)
            {
                chosen = firstMeetingAll;
                status = SizingStatus.Ok;
                note = string.Empty;
            }
            else if (firstMeetingMax != null)
            {
                chosen = firstMeetingMax;
                status = SizingStatus.MinVelocityNotMet;
                note = "The minimum velocity cannot be met without exceeding a maximum limit; the maximum limits were given priority.";
            }
            else
            {
                chosen = sizes[sizes.Count - 1];
                status = SizingStatus.LimitsExceeded;
                note = "Even the largest available size exceeds a limit.";
            }

            // Leave the pipe alone when its current size already satisfies every limit.
            if (rules.KeepCompliantSizes && currentInner > 0.0)
            {
                double velocity = HydraulicCalculator.Velocity(flow, currentInner);
                double gradient = HydraulicCalculator.HeadLossGradientPaPerM(flow, currentInner, fluid, friction);
                if (MeetsMaximums(velocity, gradient, rules) && MeetsMinimum(velocity, rules))
                {
                    chosen = current ?? new PipeSize(node.NominalDiameterM, currentInner, 0.0)
                    {
                        InnerDiameterIsApproximate = approximate
                    };
                    status = SizingStatus.Ok | SizingStatus.Unchanged;
                    note = "The current size already satisfies every limit.";
                }
            }

            ApplySize(result, chosen, flow, fluid, friction);
            result.Status |= status;
            result.Notes = note;
        }

        private static bool MeetsMaximums(double velocity, double gradient, RuleSet rules)
        {
            if (velocity > rules.MaxVelocity * (1.0 + Tolerance)) return false;
            if (rules.MaxGradientPaPerM.HasValue && gradient > rules.MaxGradientPaPerM.Value * (1.0 + Tolerance)) return false;
            return true;
        }

        private static bool MeetsMinimum(double velocity, RuleSet rules)
        {
            return !rules.MinVelocity.HasValue || velocity >= rules.MinVelocity.Value * (1.0 - Tolerance);
        }

        private static void ApplySize(PipeSizingResult result, PipeSize size, double flow, FluidProperties fluid, FrictionModel friction)
        {
            result.HasNewSize = true;
            result.NewNominalM = size.NominalDiameterM;
            result.NewInnerM = size.InnerDiameterM;
            result.NewConnectorM = size.NominalDiameterM;
            result.Velocity = HydraulicCalculator.Velocity(flow, size.InnerDiameterM);
            result.GradientPaPerM = HydraulicCalculator.HeadLossGradientPaPerM(flow, size.InnerDiameterM, fluid, friction);
            result.HeadLossPa = result.GradientPaPerM * result.LengthM;
        }

        private static PipeSize FindByNominal(IList<PipeSize> sizes, double nominalM)
        {
            if (nominalM <= 0.0) return null;
            foreach (PipeSize size in sizes)
            {
                if (Math.Abs(size.NominalDiameterM - nominalM) <= NominalMatchToleranceM)
                    return size;
            }

            return null;
        }

        // ---- fittings and valves ---------------------------------------------------------

        private static List<NetworkEdge>[] BuildEdgeAdjacency(NetworkGraph graph)
        {
            int count = graph.Nodes.Count;
            var edgesByNode = new List<NetworkEdge>[count];
            for (int i = 0; i < count; i++) edgesByNode[i] = new List<NetworkEdge>();

            foreach (NetworkEdge edge in graph.Edges)
            {
                edgesByNode[edge.NodeA].Add(edge);
                edgesByNode[edge.NodeB].Add(edge);
            }

            return edgesByNode;
        }

        private sealed class FittingEdgeSearch
        {
            public int NodeIndex;
            public NetworkEdge Edge;
        }

        private static int OtherNode(NetworkEdge edge, int nodeIndex)
        {
            return edge.NodeA == nodeIndex ? edge.NodeB : edge.NodeA;
        }

        private static int LocalPort(NetworkEdge edge, int nodeIndex)
        {
            return edge.NodeA == nodeIndex ? edge.PortA : edge.PortB;
        }

        /// <summary>
        /// Pipes reached from one port of a fitting, through a chain of fittings but not
        /// through the fitting itself. This keeps the two sides of a reducer separate.
        /// </summary>
        private static IList<int> PipesBeyondPort(
            NetworkGraph graph,
            int nodeIndex,
            int portIndex,
            List<NetworkEdge>[] edgesByNode)
        {
            var pipes = new List<int>();
            var visited = new HashSet<int>();
            var queue = new Queue<FittingEdgeSearch>();
            visited.Add(nodeIndex);

            foreach (NetworkEdge edge in edgesByNode[nodeIndex])
            {
                if (LocalPort(edge, nodeIndex) == portIndex)
                    queue.Enqueue(new FittingEdgeSearch { NodeIndex = nodeIndex, Edge = edge });
            }

            while (queue.Count > 0)
            {
                FittingEdgeSearch frame = queue.Dequeue();
                int neighbour = OtherNode(frame.Edge, frame.NodeIndex);
                NodeKind kind = graph.Nodes[neighbour].Kind;

                if (kind == NodeKind.Pipe)
                {
                    if (!pipes.Contains(neighbour)) pipes.Add(neighbour);
                    continue;
                }

                if (kind != NodeKind.PassThrough || !visited.Add(neighbour)) continue;

                foreach (NetworkEdge next in edgesByNode[neighbour])
                {
                    if (object.ReferenceEquals(next, frame.Edge)) continue;
                    queue.Enqueue(new FittingEdgeSearch { NodeIndex = neighbour, Edge = next });
                }
            }

            return pipes;
        }

        private static string PortKey(NetworkNode node, NetworkPort port)
        {
            return !string.IsNullOrEmpty(port.Key)
                ? port.Key
                : (node.Key ?? "#" + node.Index.ToString(CultureInfo.InvariantCulture)) +
                  "|port:" + port.Index.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Diameter a fitting connector must have. Revit pipe connectors are sized by the
        /// pipe's nominal diameter (the Diameter parameter / segment nominal size), so the
        /// fitting connector follows the nominal diameter of the pipe on that side.
        /// </summary>
        private static double ConnectorSizeForPipe(PipeSizingResult result)
        {
            if (result == null) return 0.0;

            if (result.HasNewSize)
            {
                if (result.NewNominalM > 0.0) return result.NewNominalM;
                if (result.NewConnectorM > 0.0) return result.NewConnectorM;
            }

            if (result.CurrentNominalM > 0.0) return result.CurrentNominalM;
            return result.CurrentConnectorM;
        }

        /// <summary>Smallest flowing pipe bore around an item, used for its loss velocity.</summary>
        private static double InnerForFittingLoss(
            Dictionary<int, PipeSizingResult> results,
            IList<int> reachedPipes)
        {
            double inner = 0.0;
            foreach (int index in reachedPipes)
            {
                PipeSizingResult result;
                if (!results.TryGetValue(index, out result) || !(result.FlowM3s > 0.0)) continue;

                double candidate = InnerOf(result);
                if (candidate > 0.0 && (!(inner > 0.0) || candidate < inner)) inner = candidate;
            }

            return inner;
        }

        /// <summary>
        /// Works out which pipes a fitting or valve sits between, the size each connector
        /// must have, whether a type change or a connector resize is needed, and its
        /// pressure loss. Called again whenever a pipe next to the item changes size.
        /// </summary>
        private static void EvaluateFitting(
            NetworkGraph graph,
            RuleSet rules,
            FluidProperties fluid,
            IFittingTypeProvider typeProvider,
            IFittingConnectorProvider connectorProvider,
            List<NetworkEdge>[] edgesByNode,
            Dictionary<int, PipeSizingResult> results,
            FittingResult fitting)
        {
            NetworkNode node = graph.Nodes[fitting.NodeIndex];

            fitting.Status &= ~(FittingStatus.Ok | FittingStatus.Resize | FittingStatus.NoMatchingType |
                                FittingStatus.DifferentSizes | FittingStatus.SizeUnknown |
                                FittingStatus.NoPipes | FittingStatus.ConnectorResize);
            fitting.Notes = string.Empty;
            fitting.NewTypeKey = null;
            fitting.NewTypeName = null;
            fitting.HasTargetSize = false;
            fitting.TargetSizeM = 0.0;
            fitting.LossData = node.Loss;
            fitting.ReachedPipes.Clear();
            fitting.PipeKeys.Clear();
            fitting.CurrentConnectorSizes = new Dictionary<string, double>(StringComparer.Ordinal);
            fitting.ConnectorTargets = new Dictionary<string, double>(StringComparer.Ordinal);

            foreach (NetworkPort port in node.Ports)
            {
                double current = port.SizeM > 0.0 ? port.SizeM : node.SizeM;
                if (current > 0.0) fitting.CurrentConnectorSizes[PortKey(node, port)] = current;
            }

            // Pipes reached through a chain of fittings (valve - flange - pipe).
            var seen = new HashSet<int>();
            seen.Add(node.Index);
            var queue = new Queue<int>();
            queue.Enqueue(node.Index);

            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                foreach (NetworkEdge edge in edgesByNode[current])
                {
                    int neighbour = OtherNode(edge, current);
                    NodeKind kind = graph.Nodes[neighbour].Kind;
                    if (kind == NodeKind.Pipe)
                    {
                        if (!fitting.ReachedPipes.Contains(neighbour)) fitting.ReachedPipes.Add(neighbour);
                    }
                    else if (kind == NodeKind.PassThrough && seen.Add(neighbour))
                    {
                        queue.Enqueue(neighbour);
                    }
                }
            }

            foreach (int index in fitting.ReachedPipes)
                fitting.PipeKeys.Add(graph.Nodes[index].Key);

            // The pipe with the largest flow sets the flow of the item.
            PipeSizingResult reference = null;
            foreach (int index in fitting.ReachedPipes)
            {
                PipeSizingResult result = results[index];
                if (result.FlowM3s > 0.0 && (reference == null || result.FlowM3s > reference.FlowM3s))
                    reference = result;
            }

            fitting.FlowM3s = reference != null ? reference.FlowM3s : 0.0;
            if (reference != null) fitting.SystemName = reference.SystemName;

            // Common size of every pipe around the fitting, for type-coded families.
            double commonTarget = 0.0;
            bool mixed = false;
            bool unknown = false;

            foreach (int index in fitting.ReachedPipes)
            {
                double size = ConnectorSizeForPipe(results[index]);
                if (!(size > 0.0))
                {
                    unknown = true;
                    continue;
                }

                if (!(commonTarget > 0.0)) commonTarget = size;
                else if (!SameSize(size, commonTarget)) mixed = true;
            }

            // Target of each connector: follow the pipe on that side, even when the two
            // sides have different sizes (a reducer or transition).
            double smallestTarget = 0.0;
            double largestTarget = 0.0;
            bool unknownSide = false;

            foreach (NetworkPort port in node.Ports)
            {
                if (!port.IsConnected) continue;

                IList<int> pipes = PipesBeyondPort(graph, node.Index, port.Index, edgesByNode);
                if (pipes.Count == 0) continue;

                double portTarget = 0.0;
                bool portMixed = false;
                bool portUnknown = false;

                foreach (int index in pipes)
                {
                    double size = ConnectorSizeForPipe(results[index]);
                    if (!(size > 0.0))
                    {
                        portUnknown = true;
                        continue;
                    }

                    if (!(portTarget > 0.0)) portTarget = size;
                    else if (!SameSize(size, portTarget)) portMixed = true;
                }

                if (portUnknown || portMixed || !(portTarget > 0.0))
                {
                    unknownSide = true;
                    continue;
                }

                fitting.ConnectorTargets[PortKey(node, port)] = portTarget;
                if (!(smallestTarget > 0.0) || portTarget < smallestTarget) smallestTarget = portTarget;
                if (portTarget > largestTarget) largestTarget = portTarget;
            }

            fitting.HasTargetSize = fitting.ConnectorTargets.Count > 0;
            fitting.TargetSizeM = smallestTarget;
            bool mixedTargets = smallestTarget > 0.0 && !SameSize(smallestTarget, largestTarget);

            bool needsConnectorResize = false;
            foreach (KeyValuePair<string, double> target in fitting.ConnectorTargets)
            {
                double current;
                if (!fitting.CurrentConnectorSizes.TryGetValue(target.Key, out current) ||
                    !SameSize(current, target.Value))
                {
                    needsConnectorResize = true;
                    break;
                }
            }

            FittingTypeProposal connectorProposal = null;
            // A missing current connector diameter must not prevent a proposal: some Revit
            // families expose a valid round connector and a writable size parameter even
            // though Connector.Radius could not be read. The connected pipe still provides
            // an unambiguous target, and the Revit provider verifies the connector itself.
            if (needsConnectorResize && connectorProvider != null)
                connectorProposal = connectorProvider.ProposeConnectorResize(node, fitting.ConnectorTargets);

            // A size-coded 90-degree elbow has a single selected size, unlike a connector-driven
            // elbow that can independently follow both ports. If its adjacent pipes differ, use
            // the size on the downstream side so Revit can place one transition on the upstream
            // side instead of leaving the old elbow size between both resized pipes.
            double downstreamElbowTarget = 0.0;
            FittingTypeProposal downstreamElbowProposal = null;
            if (connectorProposal == null && (mixed || mixedTargets) && IsNinetyDegreeElbow(node) &&
                TryGetDownstreamTarget(graph, node, fitting.ConnectorTargets, edgesByNode, out downstreamElbowTarget) &&
                typeProvider != null)
            {
                downstreamElbowProposal = typeProvider.Propose(node, downstreamElbowTarget);
            }

            bool connectorsAlreadyMatch = fitting.ConnectorTargets.Count > 0 && !needsConnectorResize;

            if (fitting.ReachedPipes.Count == 0)
            {
                fitting.Status |= FittingStatus.NoPipes;
                fitting.Notes = "No pipe is connected to this item.";
            }
            else if (unknown || fitting.ConnectorTargets.Count == 0 || unknownSide)
            {
                fitting.Status |= FittingStatus.SizeUnknown;
                fitting.Notes = unknownSide
                    ? "The size required on one side of this item could not be determined."
                    : "The size of a connected pipe is not known.";
            }
            else if (connectorsAlreadyMatch)
            {
                fitting.Status |= FittingStatus.Ok;
                fitting.HasTargetSize = false;
                fitting.TargetSizeM = 0.0;
                fitting.ConnectorTargets.Clear();
            }
            else if (connectorProposal != null && connectorProposal.ResizeConnectors)
            {
                fitting.Status |= FittingStatus.ConnectorResize;
                fitting.Notes = mixedTargets
                    ? "Each connector follows the pipe on its side; the item connects different sizes."
                    : "The round connectors follow the connected pipes; no type change is needed.";
            }
            else if (downstreamElbowProposal != null && !string.IsNullOrEmpty(downstreamElbowProposal.TypeKey))
            {
                fitting.Status |= FittingStatus.Resize;
                fitting.HasTargetSize = true;
                fitting.TargetSizeM = downstreamElbowTarget;
                fitting.NewTypeKey = downstreamElbowProposal.TypeKey;
                fitting.NewTypeName = downstreamElbowProposal.TypeName;
                if (downstreamElbowProposal.Loss != null) fitting.LossData = downstreamElbowProposal.Loss;
                fitting.Notes = "The 90-degree elbow follows the downstream pipe; a reducer is needed on the upstream side where sizes differ.";
            }
            else if (mixed || mixedTargets)
            {
                fitting.Status |= FittingStatus.DifferentSizes;
                fitting.Notes = "The pipes on either side have different sizes; the item is left unchanged. " +
                                "Check that it is a reducer or reducing fitting for these sizes.";
            }
            else if (!fitting.HasCurrentSize && fitting.CurrentConnectorSizes.Count == 0)
            {
                fitting.Status |= FittingStatus.SizeUnknown;
                fitting.Notes = "The size of the item could not be read from its connectors.";
            }
            else if (SameSize(commonTarget, fitting.CurrentSizeM))
            {
                fitting.Status |= FittingStatus.Ok;
                fitting.HasTargetSize = false;
                fitting.TargetSizeM = 0.0;
                fitting.ConnectorTargets.Clear();
            }
            else
            {
                fitting.HasTargetSize = true;
                fitting.TargetSizeM = commonTarget;

                FittingTypeProposal proposal = typeProvider != null ? typeProvider.Propose(node, commonTarget) : null;
                if (proposal != null && !string.IsNullOrEmpty(proposal.TypeKey))
                {
                    fitting.Status |= FittingStatus.Resize;
                    fitting.NewTypeKey = proposal.TypeKey;
                    fitting.NewTypeName = proposal.TypeName;
                    if (proposal.Loss != null) fitting.LossData = proposal.Loss;
                    if (!proposal.SizeVerified)
                        fitting.Notes = "The size of the type could not be read from the model; " +
                                        "it is checked when the change is applied.";
                }
                else
                {
                    fitting.Status |= FittingStatus.NoMatchingType;
                    fitting.Notes = typeProvider == null
                        ? "The item needs a type of the new size."
                        : "The family has no type for the new size.";
                }
            }

            UpdateFittingLoss(node, rules, fluid, InnerForFittingLoss(results, fitting.ReachedPipes), fitting);
        }

        private static bool IsNinetyDegreeElbow(NetworkNode node)
        {
            if (node == null) return false;

            string description = (node.FamilyName ?? string.Empty) + " " + (node.Name ?? string.Empty);
            return description.IndexOf("elbow", StringComparison.OrdinalIgnoreCase) >= 0 &&
                   description.IndexOf("90", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Gets the size target of the elbow port farther from the selected equipment. In the
        /// rooted network graph, that is the downstream side; ties are treated as ambiguous.
        /// </summary>
        private static bool TryGetDownstreamTarget(
            NetworkGraph graph,
            NetworkNode node,
            IDictionary<string, double> connectorTargets,
            List<NetworkEdge>[] edgesByNode,
            out double targetM)
        {
            targetM = 0.0;
            if (graph == null || node == null || connectorTargets == null || edgesByNode == null) return false;

            var portTargets = new List<KeyValuePair<int, double>>();
            foreach (NetworkPort port in node.Ports)
            {
                if (!port.IsConnected) continue;

                double size;
                if (!connectorTargets.TryGetValue(PortKey(node, port), out size) || !(size > 0.0)) continue;
                portTargets.Add(new KeyValuePair<int, double>(port.Index, size));
            }

            if (portTargets.Count != 2) return false;

            var distances = new int[graph.Nodes.Count];
            for (int i = 0; i < distances.Length; i++) distances[i] = -1;

            var queue = new Queue<int>();
            distances[graph.RootIndex] = 0;
            queue.Enqueue(graph.RootIndex);
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                foreach (NetworkEdge edge in edgesByNode[current])
                {
                    int neighbour = OtherNode(edge, current);
                    if (distances[neighbour] >= 0) continue;
                    distances[neighbour] = distances[current] + 1;
                    queue.Enqueue(neighbour);
                }
            }

            int firstDistance = DownstreamDistance(graph, node, portTargets[0].Key, edgesByNode, distances);
            int secondDistance = DownstreamDistance(graph, node, portTargets[1].Key, edgesByNode, distances);
            if (firstDistance < 0 || secondDistance < 0 || firstDistance == secondDistance) return false;

            targetM = firstDistance > secondDistance ? portTargets[0].Value : portTargets[1].Value;
            return targetM > 0.0;
        }

        private static int DownstreamDistance(
            NetworkGraph graph,
            NetworkNode node,
            int portIndex,
            List<NetworkEdge>[] edgesByNode,
            int[] distances)
        {
            int farthest = -1;
            foreach (int pipeIndex in PipesBeyondPort(graph, node.Index, portIndex, edgesByNode))
            {
                if (pipeIndex >= 0 && pipeIndex < distances.Length && distances[pipeIndex] > farthest)
                    farthest = distances[pipeIndex];
            }

            return farthest;
        }

        private static void UpdateFittingLoss(
            NetworkNode node,
            RuleSet rules,
            FluidProperties fluid,
            double innerDiameterM,
            FittingResult fitting)
        {
            fitting.Status &= ~(FittingStatus.NoFlow | FittingStatus.NoLossData | FittingStatus.LossFromFamily |
                                FittingStatus.LossFromTypical | FittingStatus.LossMethodNotEvaluated);

            FittingLossData typical = rules.UseTypicalFittingLosses
                ? TypicalFittingLosses.Suggest(node.FamilyName, node.Name)
                : null;

            FittingLoss loss = FittingLossCalculator.Calculate(
                fitting.LossData, typical, fitting.FlowM3s, innerDiameterM, fluid.DensityKgPerM3);

            fitting.Velocity = loss.Velocity;
            fitting.LossPa = loss.LossPa;
            fitting.LossMethod = loss.Method;
            fitting.LossSource = loss.Source;
            fitting.LossCoefficient = loss.Coefficient;
            fitting.LossCv = loss.Cv;
            fitting.LossLabel = loss.Label ?? string.Empty;

            if (!(fitting.FlowM3s > 0.0)) fitting.Status |= FittingStatus.NoFlow;
            else if (loss.Source == FittingLossSource.None) fitting.Status |= FittingStatus.NoLossData;

            if (loss.Source == FittingLossSource.Family) fitting.Status |= FittingStatus.LossFromFamily;
            if (loss.Source == FittingLossSource.Typical) fitting.Status |= FittingStatus.LossFromTypical;
            if (loss.FamilyMethodNotEvaluated != FittingLossMethod.None) fitting.Status |= FittingStatus.LossMethodNotEvaluated;
        }

        /// <summary>Inner diameter a pipe has after sizing (or has today when it was not sized).</summary>
        private static double InnerOf(PipeSizingResult result)
        {
            if (result == null) return 0.0;
            if (result.HasNewSize && result.NewInnerM > 0.0) return result.NewInnerM;
            if (result.CurrentInnerM > 0.0) return result.CurrentInnerM;
            return result.CurrentNominalM;
        }

        // ---- pressure loss along the run -------------------------------------------------

        private static void BuildPaths(NetworkGraph graph, RuleSet rules, FlowSolution solution, SizingReport report)
        {
            RunPaths.Build(graph, rules.MaxTotalHeadLossPa ?? 0.0, solution, report);
        }

        private static void UpdatePathTotals(
            PathResult path,
            Dictionary<int, PipeSizingResult> results,
            Dictionary<int, FittingResult> fittingByNode,
            RuleSet rules)
        {
            RunPaths.UpdateTotals(path, results, fittingByNode, rules);
        }

        private static void BuildPathItems(
            PathResult path,
            Dictionary<int, PipeSizingResult> results,
            Dictionary<int, FittingResult> fittingByNode,
            RuleSet rules)
        {
            RunPaths.BuildItems(path, results, fittingByNode, rules);
        }

        /// <summary>Family and type name of a fitting or valve, for the report.</summary>
        public static string DescribeFitting(FittingResult fitting)
        {
            if (fitting == null) return string.Empty;

            string family = fitting.FamilyName ?? string.Empty;
            string type = fitting.Name ?? string.Empty;

            if (family.Length == 0) return type;
            if (type.Length == 0 || string.Equals(family, type, StringComparison.OrdinalIgnoreCase)) return family;
            if (type.IndexOf(family, StringComparison.OrdinalIgnoreCase) >= 0) return type;
            return family + " - " + type;
        }

        /// <summary>Where the loss value of a fitting or valve came from, for the report.</summary>
        public static string DescribeLoss(FittingResult fitting)
        {
            if (fitting == null) return string.Empty;

            switch (fitting.LossSource)
            {
                case FittingLossSource.Family:
                    return fitting.LossMethod == FittingLossMethod.Cv
                        ? string.Format(CultureInfo.InvariantCulture, "Cv = {0:0.###} from the family", fitting.LossCv)
                        : string.Format(CultureInfo.InvariantCulture, "K = {0:0.###} from the family", fitting.LossCoefficient);

                case FittingLossSource.Typical:
                    string text = string.Format(CultureInfo.InvariantCulture, "typical K = {0:0.###}", fitting.LossCoefficient);
                    if (!string.IsNullOrEmpty(fitting.LossLabel)) text += " (" + fitting.LossLabel + ")";
                    if ((fitting.Status & FittingStatus.LossMethodNotEvaluated) != 0)
                        text += "; the family loss method is not evaluated";
                    return text;

                default:
                    return (fitting.Status & FittingStatus.NoFlow) != 0 ? string.Empty : "no loss data";
            }
        }

        private static void ApplyTotalHeadLossRule(
            NetworkGraph graph,
            RuleSet rules,
            FluidProperties fluid,
            FrictionModel friction,
            IFittingTypeProvider typeProvider,
            IFittingConnectorProvider connectorProvider,
            List<NetworkEdge>[] edgesByNode,
            Dictionary<int, PipeSizingResult> results,
            Dictionary<int, IList<PipeSize>> candidates,
            Dictionary<int, FittingResult> fittingByNode,
            SizingReport report)
        {
            double limit = rules.MaxTotalHeadLossPa.Value;

            // A run whose loss stays above the limit even with every pipe at its largest
            // size cannot comply: leave its pipes alone.
            foreach (PathResult path in report.Paths)
            {
                UpdatePathTotals(path, results, fittingByNode, rules);
                double bestCase = BestCaseLoss(path, rules, fluid, friction, results, candidates, fittingByNode);
                if (bestCase <= limit * (1.0 + Tolerance)) continue;

                path.Unresolvable = true;
                path.Complies = false;
                report.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                    "The total head-loss limit of {0:0.###} Pa cannot be met on the run to {1}; no pipe on it can be made large enough.",
                    limit, path.TerminalName));
            }

            for (int iteration = 0; iteration < 10000; iteration++)
            {
                PathResult worst = null;
                double worstLoss = limit;

                foreach (PathResult path in report.Paths)
                {
                    UpdatePathTotals(path, results, fittingByNode, rules);
                    if (path.Unresolvable) continue;
                    if (path.TotalHeadLossPa > worstLoss * (1.0 + Tolerance))
                    {
                        worstLoss = path.TotalHeadLossPa;
                        worst = path;
                    }
                }

                if (worst == null) break;

                // Increase the pipe that contributes the most loss and can still grow.
                PipeSizingResult best = null;
                double bestLoss = -1.0;

                foreach (int nodeIndex in worst.PipeNodes)
                {
                    PipeSizingResult candidate = results[nodeIndex];
                    if (!CanBeResized(candidate)) continue;

                    IList<PipeSize> sizes;
                    if (!candidates.TryGetValue(nodeIndex, out sizes)) continue;
                    if (FindLarger(sizes, candidate.NewInnerM) == null) continue;

                    double loss = candidate.GradientPaPerM * candidate.LengthM;
                    if (loss > bestLoss)
                    {
                        bestLoss = loss;
                        best = candidate;
                    }
                }

                if (best == null)
                {
                    worst.Unresolvable = true;
                    worst.Complies = false;
                    report.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                        "The total head-loss limit of {0:0.###} Pa cannot be met on the run to {1}; no pipe on it can be made larger.",
                        limit, worst.TerminalName));
                    continue;
                }

                PipeSize next = FindLarger(candidates[best.NodeIndex], best.NewInnerM);
                ApplySize(best, next, best.FlowM3s, fluid, friction);
                best.Status = (best.Status & ~SizingStatus.Unchanged) | SizingStatus.UpsizedForTotalHeadLoss;
                best.Notes = AppendNote(best.Notes, "Increased to meet the total head-loss limit of the run.");

                // A pipe that carries the same flow and sits on the other side of a fitting
                // or valve follows the new size, so that the item between them does not end
                // up between two different sizes.
                var changed = new HashSet<int>();
                changed.Add(best.NodeIndex);
                var queue = new Queue<int>();
                queue.Enqueue(best.NodeIndex);

                while (queue.Count > 0)
                {
                    int changedIndex = queue.Dequeue();
                    PipeSizingResult changedPipe = results[changedIndex];

                    foreach (FittingResult fitting in fittingByNode.Values)
                    {
                        if (!fitting.ReachedPipes.Contains(changedIndex)) continue;

                        foreach (int otherIndex in fitting.ReachedPipes)
                        {
                            if (changed.Contains(otherIndex)) continue;

                            PipeSizingResult other = results[otherIndex];
                            if (!CanBeResized(other)) continue;
                            if (Math.Abs(other.FlowM3s - changedPipe.FlowM3s) >
                                1e-9 + 0.001 * Math.Abs(changedPipe.FlowM3s)) continue;
                            if (other.NewNominalM >= changedPipe.NewNominalM - NominalMatchToleranceM) continue;

                            IList<PipeSize> otherSizes;
                            if (!candidates.TryGetValue(otherIndex, out otherSizes)) continue;

                            PipeSize match = FindByNominal(otherSizes, changedPipe.NewNominalM);
                            if (match == null || match.InnerDiameterM <= other.NewInnerM * (1.0 + Tolerance)) continue;

                            ApplySize(other, match, other.FlowM3s, fluid, friction);
                            other.Status = (other.Status & ~SizingStatus.Unchanged) | SizingStatus.UpsizedForTotalHeadLoss;
                            other.Notes = AppendNote(other.Notes, "Increased to keep the same size as the pipe beside it.");

                            changed.Add(otherIndex);
                            queue.Enqueue(otherIndex);
                        }
                    }
                }

                // The fittings and valves next to the changed pipes follow their new size.
                foreach (FittingResult fitting in fittingByNode.Values)
                {
                    bool touches = false;
                    foreach (int index in fitting.ReachedPipes)
                    {
                        if (!changed.Contains(index)) continue;
                        touches = true;
                        break;
                    }

                    if (touches) EvaluateFitting(
                        graph, rules, fluid, typeProvider, connectorProvider, edgesByNode, results, fitting);
                }
            }
        }

        /// <summary>
        /// The lowest loss a run can reach: every pipe at its largest size and every
        /// fitting or valve losing what it would at the velocity of those pipes.
        /// </summary>
        private static double BestCaseLoss(
            PathResult path,
            RuleSet rules,
            FluidProperties fluid,
            FrictionModel friction,
            Dictionary<int, PipeSizingResult> results,
            Dictionary<int, IList<PipeSize>> candidates,
            Dictionary<int, FittingResult> fittingByNode)
        {
            var largestInner = new Dictionary<int, double>();

            double pipeLoss = 0.0;
            foreach (int nodeIndex in path.PipeNodes)
            {
                PipeSizingResult result = results[nodeIndex];
                double inner = LargestInner(nodeIndex, results, candidates);
                largestInner[nodeIndex] = inner;
                pipeLoss += HydraulicCalculator.HeadLossGradientPaPerM(result.FlowM3s, inner, fluid, friction) * result.LengthM;
            }

            double fittingLoss = 0.0;
            bool unknown = false;

            foreach (int nodeIndex in path.FittingNodes)
            {
                FittingResult fitting = fittingByNode[nodeIndex];

                double inner = 0.0;
                double flow = 0.0;
                foreach (int pipeIndex in fitting.ReachedPipes)
                {
                    double pipeFlow = results[pipeIndex].FlowM3s;
                    if (!(pipeFlow > flow)) continue;

                    flow = pipeFlow;
                    double candidateInner;
                    inner = largestInner.TryGetValue(pipeIndex, out candidateInner)
                        ? candidateInner
                        : LargestInner(pipeIndex, results, candidates);
                }

                FittingLossData typical = rules.UseTypicalFittingLosses
                    ? TypicalFittingLosses.Suggest(fitting.FamilyName, fitting.Name)
                    : null;

                FittingLoss loss = FittingLossCalculator.Calculate(fitting.LossData, typical, flow, inner, fluid.DensityKgPerM3);
                fittingLoss += loss.LossPa;
                if (flow > 0.0 && loss.Source == FittingLossSource.None) unknown = true;
            }

            double allowance = unknown ? pipeLoss * rules.FittingAllowancePercent / 100.0 : 0.0;
            return pipeLoss + fittingLoss + allowance;
        }

        /// <summary>Inner diameter of a pipe at the largest size it can be given.</summary>
        private static double LargestInner(
            int nodeIndex,
            Dictionary<int, PipeSizingResult> results,
            Dictionary<int, IList<PipeSize>> candidates)
        {
            PipeSizingResult result = results[nodeIndex];
            double inner = InnerOf(result);

            IList<PipeSize> sizes;
            if (CanBeResized(result) && candidates.TryGetValue(nodeIndex, out sizes) && sizes.Count > 0)
                inner = sizes[sizes.Count - 1].InnerDiameterM;

            return inner;
        }

        private static bool CanBeResized(PipeSizingResult result)
        {
            const SizingStatus blocked =
                SizingStatus.SkippedByFilter | SizingStatus.NoFlow | SizingStatus.LoopSkipped |
                SizingStatus.NoSizeTable | SizingStatus.NotResizable;

            return result.HasNewSize && (result.Status & blocked) == 0;
        }

        private static PipeSize FindLarger(IList<PipeSize> sizes, double innerDiameterM)
        {
            foreach (PipeSize size in sizes)
            {
                if (size.InnerDiameterM > innerDiameterM * (1.0 + Tolerance))
                    return size;
            }

            return null;
        }

        private static string AppendNote(string existing, string addition)
        {
            if (string.IsNullOrEmpty(existing)) return addition;
            return existing + " " + addition;
        }
    }
}
