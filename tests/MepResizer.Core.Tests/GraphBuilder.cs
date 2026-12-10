using System.Collections.Generic;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;

namespace MepResizer.Core.Tests
{
    /// <summary>Builds small pipe networks for the tests.</summary>
    internal sealed class GraphBuilder
    {
        public GraphBuilder(string rootName)
        {
            Graph = new NetworkGraph("root", rootName);
        }

        public NetworkGraph Graph { get; private set; }

        public NetworkNode Root
        {
            get { return Graph.Root; }
        }

        public NetworkPort AddRootPort(PortDirection direction)
        {
            return Root.AddPort(direction, false);
        }

        public NetworkNode Pipe(
            string key,
            double lengthM,
            double nominalMm = 0.0,
            double innerMm = 0.0,
            string pipeType = "Steel Schedule 40",
            string system = "Chilled Water",
            bool resizable = true,
            IList<PipeSize> sizes = null)
        {
            int index = Graph.AddNode(NodeKind.Pipe, key, key);
            NetworkNode node = Graph.Nodes[index];
            node.LengthM = lengthM;
            node.NominalDiameterM = nominalMm / 1000.0;
            node.InnerDiameterM = innerMm / 1000.0;
            node.PipeTypeName = pipeType;
            node.SystemName = system;
            node.IsResizable = resizable;
            node.CandidateSizes = sizes;
            node.SizeSource = sizes != null ? "Pipe type size table" : null;
            node.AddPort(PortDirection.In, false);
            node.AddPort(PortDirection.Out, false);
            return node;
        }

        /// <summary>
        /// A fitting or inline accessory with the given number of connectors. The family
        /// name defaults to the key; the size is the connector size in millimetres.
        /// </summary>
        public NetworkNode Fitting(
            string key,
            int ports = 2,
            string family = null,
            double sizeMm = 0.0,
            FittingLossData loss = null,
            bool accessory = false)
        {
            int index = Graph.AddNode(NodeKind.PassThrough, key, key);
            NetworkNode node = Graph.Nodes[index];
            node.FamilyName = family ?? key;
            node.SizeM = sizeMm / 1000.0;
            node.Loss = loss;
            node.IsAccessory = accessory;
            for (int i = 0; i < ports; i++) node.AddPort(PortDirection.Bidirectional, false);
            return node;
        }

        public NetworkNode Equipment(string key)
        {
            int index = Graph.AddNode(NodeKind.Equipment, key, key);
            NetworkNode node = Graph.Nodes[index];
            node.AddPort(PortDirection.Bidirectional, false);
            return node;
        }

        public void Connect(NetworkNode a, int portA, NetworkNode b, int portB)
        {
            Graph.Connect(a.Index, portA, b.Index, portB);
        }

        /// <summary>Leaves a connector open.</summary>
        public void DeadEnd(NetworkNode node, int port)
        {
            Graph.AddTerminal(new NetworkTerminal
            {
                NodeIndex = node.Index,
                PortIndex = port,
                ElementNodeIndex = node.Index,
                Kind = TerminalKind.DeadEnd,
                Direction = PortDirection.None,
                Name = "Open end"
            });
        }

        /// <summary>Ends the run at another piece of equipment.</summary>
        public void EquipmentTerminal(
            NetworkNode node,
            int port,
            NetworkNode equipment,
            PortDirection direction,
            double? flowLitersPerSecond,
            string name = null)
        {
            Graph.AddTerminal(new NetworkTerminal
            {
                NodeIndex = node.Index,
                PortIndex = port,
                ElementNodeIndex = equipment.Index,
                Kind = TerminalKind.Equipment,
                Direction = direction,
                FlowM3s = flowLitersPerSecond.HasValue ? flowLitersPerSecond.Value / 1000.0 : (double?)null,
                Name = name ?? equipment.Name
            });
        }

        public double FlowLitersPerSecond(int nodeIndex)
        {
            PipeFlow flow;
            return Graph.Nodes[nodeIndex].Kind == NodeKind.Pipe && FlowSolver.PipeFlows.TryGetValue(nodeIndex, out flow)
                ? flow.FlowM3s * 1000.0
                : double.NaN;
        }

        public FlowSolution FlowSolver { get; set; }

        public void Solve(double rootFlowLitersPerSecond)
        {
            FlowSolver = NetworkFlowSolver.Solve(Graph, rootFlowLitersPerSecond / 1000.0);
        }
    }
}
