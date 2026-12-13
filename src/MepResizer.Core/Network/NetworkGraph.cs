using System;
using System.Collections.Generic;
using MepResizer.Core.Hydraulics;

namespace MepResizer.Core.Network
{
    /// <summary>The part of an MEP system a network belongs to.</summary>
    public enum MepDomain
    {
        Piping = 0,
        Hvac = 1
    }

    public enum NodeKind
    {
        /// <summary>The equipment the sizing starts from.</summary>
        Root = 0,

        /// <summary>A pipe or duct (or a flexible one) that can be sized.</summary>
        Pipe = 1,

        /// <summary>A fitting, inline accessory or air terminal: flow passes straight through.</summary>
        PassThrough = 2,

        /// <summary>Any other piece of equipment: the run ends there.</summary>
        Equipment = 3
    }

    public enum PortDirection
    {
        None = 0,
        In = 1,
        Out = 2,
        Bidirectional = 3
    }

    public enum TerminalKind
    {
        /// <summary>
        /// Another piece of equipment, or an air terminal, which may or may not expose a
        /// flow value.
        /// </summary>
        Equipment = 0,

        /// <summary>An unconnected end of a pipe, duct, fitting or accessory.</summary>
        DeadEnd = 1
    }

    /// <summary>One connector of an element.</summary>
    public sealed class NetworkPort
    {
        public int Index { get; internal set; }

        /// <summary>Stable identifier for this connector within the source model.</summary>
        public string Key { get; set; }

        /// <summary>Readable connector label, such as "Outlet 1".</summary>
        public string Name { get; set; }

        public PortDirection Direction { get; set; }
        public bool IsConnected { get; set; }

        /// <summary>
        /// Diameter of this round connector in metres, read from the source model.
        /// Zero when the size is unknown or the connector is not round. Reducers and
        /// transitions keep a different value on each port.
        /// </summary>
        public double SizeM { get; set; }

        /// <summary>
        /// Optional design flow assigned to this port of the root equipment, in m3/s.
        /// When absent, the network solver uses the equipment's overall flow for the port.
        /// Zero is a known no-flow value.
        /// </summary>
        public double? FlowM3s { get; set; }
    }

    /// <summary>One element of the connected pipework.</summary>
    public sealed class NetworkNode
    {
        private readonly List<NetworkPort> _ports = new List<NetworkPort>();

        public int Index { get; internal set; }

        /// <summary>Stable identifier used to map the node back to the source model.</summary>
        public string Key { get; set; }

        public string Name { get; set; }
        public NodeKind Kind { get; set; }

        /// <summary>False for pipes the add-in reports but does not resize (for example flex pipes).</summary>
        public bool IsResizable { get; set; }

        /// <summary>Pipe length in metres.</summary>
        public double LengthM { get; set; }

        public string PipeTypeName { get; set; }
        public string SystemName { get; set; }

        /// <summary>Current nominal diameter in metres (0 when unknown).</summary>
        public double NominalDiameterM { get; set; }

        /// <summary>Current inner diameter in metres (0 when unknown).</summary>
        public double InnerDiameterM { get; set; }

        /// <summary>
        /// Diameter of a pipe's physical connectors in metres (normally its outer
        /// diameter). Zero when the model did not expose it. Fittings keep their connector
        /// diameters on <see cref="NetworkPort.SizeM"/> instead.
        /// </summary>
        public double ConnectorDiameterM { get; set; }

        /// <summary>Where the candidate sizes came from, shown in the report.</summary>
        public string SizeSource { get; set; }

        /// <summary>Sizes that may be selected for this pipe; null or empty when none are known.</summary>
        public IList<PipeSize> CandidateSizes { get; set; }

        /// <summary>
        /// Current size of a duct, or of a duct fitting, damper or air terminal, read from
        /// the model. Null for pipes and for items whose connectors do not share one size.
        /// </summary>
        public DuctSize CurrentDuctSize { get; set; }

        /// <summary>Standard sizes of the shape of this duct; null for pipes.</summary>
        public DuctSizeCatalog DuctSizes { get; set; }

        /// <summary>True for an air terminal: it ends the run but is resized like a fitting.</summary>
        public bool IsAirTerminal { get; set; }

        /// <summary>Family name of a fitting, accessory or piece of equipment (empty for pipes).</summary>
        public string FamilyName { get; set; }

        /// <summary>True for inline accessories such as valves and dampers; false for fittings.</summary>
        public bool IsAccessory { get; set; }

        /// <summary>
        /// Size of a fitting or accessory in metres, read from its connectors. Zero when
        /// it is unknown or when the item connects different sizes (a reducer).
        /// </summary>
        public double SizeM { get; set; }

        /// <summary>Loss data defined in the family of a fitting or accessory, if any.</summary>
        public FittingLossData Loss { get; set; }

        public IList<NetworkPort> Ports
        {
            get { return _ports; }
        }

        public NetworkPort AddPort(PortDirection direction, bool isConnected)
        {
            var port = new NetworkPort
            {
                Index = _ports.Count,
                Direction = direction,
                IsConnected = isConnected
            };
            _ports.Add(port);
            return port;
        }
    }

    /// <summary>A physical connection between two ports.</summary>
    public sealed class NetworkEdge
    {
        public int NodeA { get; internal set; }
        public int PortA { get; internal set; }
        public int NodeB { get; internal set; }
        public int PortB { get; internal set; }
    }

    /// <summary>
    /// Something the run ends at: another piece of equipment or an open end.
    /// </summary>
    public sealed class NetworkTerminal
    {
        /// <summary>Stable identifier for an end of the connected network.</summary>
        public string Key { get; set; }

        /// <summary>The pipe, fitting or root the terminal hangs off.</summary>
        public int NodeIndex { get; set; }

        public int PortIndex { get; set; }

        /// <summary>The equipment node, or the same node for a dead end.</summary>
        public int ElementNodeIndex { get; set; }

        public TerminalKind Kind { get; set; }
        public PortDirection Direction { get; set; }

        /// <summary>Known design flow in m3/s; null when unknown. Zero is a known no-flow value.</summary>
        public double? FlowM3s { get; set; }

        /// <summary>True for a physically unconnected pipe end that can receive a stub-out flow.</summary>
        public bool IsOpenPipeEnd { get; set; }

        /// <summary>Readable end label, for example the name of a connected equipment item.</summary>
        public string Name { get; set; }
    }

    /// <summary>
    /// The connected pipework around one piece of equipment, as an undirected graph.
    /// </summary>
    public sealed class NetworkGraph
    {
        // An endpoint is packed as (node << PortBits) | port so that a connection can be
        // identified by a single 64-bit key: two endpoints of 30 bits each.
        private const int PortBits = 10; // at most 1023 connectors per element
        private const int NodeBits = 20; // at most 1,048,575 elements per network

        private readonly List<NetworkNode> _nodes = new List<NetworkNode>();
        private readonly List<NetworkEdge> _edges = new List<NetworkEdge>();
        private readonly List<NetworkTerminal> _terminals = new List<NetworkTerminal>();
        private readonly HashSet<long> _edgeKeys = new HashSet<long>();

        public NetworkGraph(string rootKey, string rootName)
        {
            RootIndex = AddNode(NodeKind.Root, rootKey, rootName);
        }

        public IList<NetworkNode> Nodes
        {
            get { return _nodes; }
        }

        public IList<NetworkEdge> Edges
        {
            get { return _edges; }
        }

        public IList<NetworkTerminal> Terminals
        {
            get { return _terminals; }
        }

        public int RootIndex { get; private set; }

        public NetworkNode Root
        {
            get { return _nodes[RootIndex]; }
        }

        public int AddNode(NodeKind kind, string key, string name)
        {
            var node = new NetworkNode
            {
                Index = _nodes.Count,
                Kind = kind,
                Key = key,
                Name = name,
                IsResizable = kind == NodeKind.Pipe
            };
            _nodes.Add(node);
            return node.Index;
        }

        /// <summary>Records a connection between two ports. Duplicate connections are ignored.</summary>
        public void Connect(int nodeA, int portA, int nodeB, int portB)
        {
            if (nodeA < 0 || nodeA >= _nodes.Count) throw new ArgumentOutOfRangeException(nameof(nodeA));
            if (nodeB < 0 || nodeB >= _nodes.Count) throw new ArgumentOutOfRangeException(nameof(nodeB));

            MarkConnected(nodeA, portA);
            MarkConnected(nodeB, portB);

            if (nodeA >= (1 << NodeBits) || nodeB >= (1 << NodeBits))
                throw new InvalidOperationException("The network is too large.");

            long a = ((long)nodeA << PortBits) | (uint)portA;
            long b = ((long)nodeB << PortBits) | (uint)portB;
            long lo = Math.Min(a, b);
            long hi = Math.Max(a, b);
            long key = (lo << (PortBits + NodeBits)) | hi;

            if (!_edgeKeys.Add(key)) return;

            _edges.Add(new NetworkEdge { NodeA = nodeA, PortA = portA, NodeB = nodeB, PortB = portB });
        }

        public void AddTerminal(NetworkTerminal terminal)
        {
            if (terminal == null) throw new ArgumentNullException(nameof(terminal));
            _terminals.Add(terminal);
        }

        private void MarkConnected(int nodeIndex, int portIndex)
        {
            NetworkNode node = _nodes[nodeIndex];
            if (portIndex < 0 || portIndex >= node.Ports.Count)
                throw new ArgumentOutOfRangeException(nameof(portIndex));
            node.Ports[portIndex].IsConnected = true;
        }
    }
}
