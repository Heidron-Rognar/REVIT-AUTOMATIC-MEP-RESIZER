using System;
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
            IList<PipeSize> sizes = null,
            double connectorMm = 0.0)
        {
            int index = Graph.AddNode(NodeKind.Pipe, key, key);
            NetworkNode node = Graph.Nodes[index];
            node.LengthM = lengthM;
            node.NominalDiameterM = nominalMm / 1000.0;
            node.InnerDiameterM = innerMm / 1000.0;
            node.ConnectorDiameterM = connectorMm / 1000.0;
            node.PipeTypeName = pipeType;
            node.SystemName = system;
            node.IsResizable = resizable;
            node.CandidateSizes = sizes;
            node.SizeSource = sizes != null ? "Pipe type size table" : null;
            NetworkPort first = node.AddPort(PortDirection.In, false);
            NetworkPort second = node.AddPort(PortDirection.Out, false);
            first.Key = key + "|port:0";
            second.Key = key + "|port:1";
            first.SizeM = second.SizeM = node.ConnectorDiameterM;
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
            bool accessory = false,
            double[] portSizesMm = null)
        {
            int index = Graph.AddNode(NodeKind.PassThrough, key, key);
            NetworkNode node = Graph.Nodes[index];
            node.FamilyName = family ?? key;
            node.Loss = loss;
            node.IsAccessory = accessory;

            double common = sizeMm / 1000.0;
            bool hasMixedSizes = portSizesMm != null && portSizesMm.Length > 0;
            if (hasMixedSizes)
            {
                common = portSizesMm[0] / 1000.0;
                foreach (double portSize in portSizesMm)
                {
                    if (Math.Abs(portSize - portSizesMm[0]) > 1e-6) common = 0.0;
                }
            }

            node.SizeM = common;
            for (int i = 0; i < ports; i++)
            {
                NetworkPort port = node.AddPort(PortDirection.Bidirectional, false);
                port.Key = key + "|port:" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                port.SizeM = hasMixedSizes && i < portSizesMm.Length
                    ? portSizesMm[i] / 1000.0
                    : sizeMm / 1000.0;
            }

            return node;
        }

        /// <summary>
        /// A duct with its current size and the size table of its shape.
        /// </summary>
        public NetworkNode Duct(
            string key,
            double lengthM,
            DuctSize current = null,
            DuctSizeCatalog catalog = null,
            string ductType = "Galvanized Steel",
            string system = "Supply Air",
            bool resizable = true)
        {
            int index = Graph.AddNode(NodeKind.Pipe, key, key);
            NetworkNode node = Graph.Nodes[index];
            node.LengthM = lengthM;
            node.CurrentDuctSize = current;
            node.DuctSizes = catalog;
            node.PipeTypeName = ductType;
            node.SystemName = system;
            node.IsResizable = resizable;
            node.AddPort(PortDirection.In, false);
            node.AddPort(PortDirection.Out, false);
            return node;
        }

        /// <summary>A duct fitting, damper or air terminal.</summary>
        public NetworkNode DuctItem(
            string key,
            int ports = 2,
            string family = null,
            DuctSize size = null,
            FittingLossData loss = null,
            bool accessory = false,
            bool airTerminal = false)
        {
            int index = Graph.AddNode(NodeKind.PassThrough, key, key);
            NetworkNode node = Graph.Nodes[index];
            node.FamilyName = family ?? key;
            node.CurrentDuctSize = size;
            node.Loss = loss;
            node.IsAccessory = accessory;
            node.IsAirTerminal = airTerminal;
            for (int i = 0; i < ports; i++) node.AddPort(PortDirection.Bidirectional, false);
            return node;
        }

        /// <summary>A round duct size table with the given diameters in millimetres.</summary>
        public static DuctSizeCatalog RoundSizes(params double[] diametersMm)
        {
            var catalog = new DuctSizeCatalog(DuctShape.Round, "Duct size table");
            foreach (double diameter in diametersMm) catalog.Add(diameter / 1000.0, true);
            return catalog;
        }

        /// <summary>A rectangular duct size table with the given side lengths in millimetres.</summary>
        public static DuctSizeCatalog RectangularSizes(params double[] sidesMm)
        {
            var catalog = new DuctSizeCatalog(DuctShape.Rectangular, "Duct size table");
            foreach (double side in sidesMm) catalog.Add(side / 1000.0, true);
            return catalog;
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
