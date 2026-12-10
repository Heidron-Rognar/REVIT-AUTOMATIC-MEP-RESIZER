using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;

namespace MepResizer.Revit
{
    /// <summary>
    /// Turns the pipework connected to one piece of equipment into a network graph.
    ///
    /// The traversal starts at the equipment's piping connectors and follows connections
    /// through pipes, fittings and inline accessories. It stops at other equipment, which
    /// becomes a terminal of the run. Depending on the traversal mode it either follows the
    /// whole connected run or looks only at the pipes attached directly to the equipment.
    /// </summary>
    internal sealed class NetworkBuilder
    {
        private const int MaxNodes = 100000;

        private readonly Document _doc;
        private readonly ResizerSettings _settings;
        private readonly PipeSizeTable _sizeTable;

        private readonly Dictionary<ElementId, int> _nodeByElement = new Dictionary<ElementId, int>();
        private readonly Dictionary<int, Element> _elementByNode = new Dictionary<int, Element>();
        private readonly Dictionary<int, List<Connector>> _connectorsByNode = new Dictionary<int, List<Connector>>();
        private readonly Dictionary<int, Dictionary<int, int>> _portByConnectorId =
            new Dictionary<int, Dictionary<int, int>>();

        private NetworkGraph _graph;

        public NetworkBuilder(Document doc, ResizerSettings settings)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _sizeTable = new PipeSizeTable(doc);
        }

        /// <summary>True when the network was too large and the traversal stopped early.</summary>
        public bool Truncated { get; private set; }

        public NetworkGraph Build(Element root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));

            Truncated = false;
            _graph = new NetworkGraph(root.UniqueId, ElementHelper.Describe(root));
            RegisterConnectors(root, _graph.Root);

            if (_settings.Traversal == TraversalMode.DirectlyConnected)
            {
                ExpandRootOnly();
                return _graph;
            }

            var queue = new Queue<int>();
            queue.Enqueue(_graph.RootIndex);

            while (queue.Count > 0)
            {
                int nodeIndex = queue.Dequeue();
                Expand(nodeIndex, queue);
            }

            return _graph;
        }

        // ---- traversal ----------------------------------------------------------------

        private void Expand(int nodeIndex, Queue<int> queue)
        {
            Element element = _elementByNode[nodeIndex];
            List<Connector> connectors = _connectorsByNode[nodeIndex];

            for (int portIndex = 0; portIndex < connectors.Count; portIndex++)
            {
                Connector connector = connectors[portIndex];

                if (!connector.IsConnected)
                {
                    if (nodeIndex != _graph.RootIndex) AddDeadEnd(nodeIndex, portIndex);
                    continue;
                }

                Connector other = FindOther(connector, element);
                if (other == null || other.Owner == null)
                {
                    // Connected to something that has no piping connector of its own.
                    if (nodeIndex != _graph.RootIndex) AddDeadEnd(nodeIndex, portIndex);
                    continue;
                }

                bool created;
                int otherNode = GetOrCreateNode(other.Owner, out created);
                int otherPort;
                if (!_portByConnectorId[otherNode].TryGetValue(other.Id, out otherPort)) continue;

                _graph.Connect(nodeIndex, portIndex, otherNode, otherPort);

                NodeKind kind = _graph.Nodes[otherNode].Kind;
                if (kind == NodeKind.Equipment)
                {
                    AddEquipmentTerminal(nodeIndex, portIndex, otherNode, other);
                }
                else if (created)
                {
                    if (_graph.Nodes.Count >= MaxNodes)
                    {
                        Truncated = true;
                        return;
                    }

                    queue.Enqueue(otherNode);
                }
            }
        }

        /// <summary>Directly connected mode: only the pipes attached to the equipment itself.</summary>
        private void ExpandRootOnly()
        {
            int rootIndex = _graph.RootIndex;
            Element root = _elementByNode[rootIndex];
            List<Connector> connectors = _connectorsByNode[rootIndex];

            for (int portIndex = 0; portIndex < connectors.Count; portIndex++)
            {
                Connector connector = connectors[portIndex];
                if (!connector.IsConnected) continue;

                Connector other = FindOther(connector, root);
                if (other == null || other.Owner == null) continue;
                if (!(other.Owner is Pipe) && !(other.Owner is FlexPipe)) continue;

                bool created;
                int pipeNode = GetOrCreateNode(other.Owner, out created);
                int pipePort;
                if (!_portByConnectorId[pipeNode].TryGetValue(other.Id, out pipePort)) continue;

                _graph.Connect(rootIndex, portIndex, pipeNode, pipePort);

                // Record what the far ends of this pipe are, without following them.
                Element pipeElement = _elementByNode[pipeNode];
                List<Connector> pipeConnectors = _connectorsByNode[pipeNode];

                for (int i = 0; i < pipeConnectors.Count; i++)
                {
                    if (i == pipePort) continue;

                    if (!pipeConnectors[i].IsConnected)
                    {
                        AddDeadEnd(pipeNode, i);
                        continue;
                    }

                    Connector far = FindOther(pipeConnectors[i], pipeElement);
                    if (far == null || far.Owner == null)
                    {
                        AddDeadEnd(pipeNode, i);
                        continue;
                    }

                    if (Classify(far.Owner) == NodeKind.Equipment)
                        AddEquipmentTerminal(pipeNode, i, -1, far);
                }
            }
        }

        private int GetOrCreateNode(Element element, out bool created)
        {
            int existing;
            if (_nodeByElement.TryGetValue(element.Id, out existing))
            {
                created = false;
                return existing;
            }

            created = true;
            NodeKind kind = Classify(element);
            int index = _graph.AddNode(kind, element.UniqueId, ElementHelper.Describe(element));
            NetworkNode node = _graph.Nodes[index];
            node.IsResizable = kind == NodeKind.Pipe && !(element is FlexPipe);

            if (kind == NodeKind.Pipe) FillPipeData(element, node);
            else if (kind == NodeKind.PassThrough) FillFittingData(element, node);

            RegisterConnectors(element, node);
            return index;
        }

        /// <summary>Family, size and loss data of a fitting or inline accessory.</summary>
        private void FillFittingData(Element element, NetworkNode node)
        {
            var instance = element as FamilyInstance;
            if (instance == null) return;

            Element type = _doc.GetElement(element.GetTypeId());

            node.IsAccessory = ElementHelper.IsCategory(instance, BuiltInCategory.OST_PipeAccessory);
            node.FamilyName = FamilyNameOf(type);
            node.SizeM = ConnectorHelper.GetPipingSize(instance);
            node.Loss = FittingLossReader.Read(instance, type, node.IsAccessory);
        }

        private static string FamilyNameOf(Element type)
        {
            var symbol = type as FamilySymbol;
            if (symbol != null && symbol.Family != null && !string.IsNullOrEmpty(symbol.Family.Name))
                return symbol.Family.Name;

            return type != null ? type.Name : string.Empty;
        }

        private void RegisterConnectors(Element element, NetworkNode node)
        {
            _nodeByElement[element.Id] = node.Index;
            _elementByNode[node.Index] = element;

            var connectors = new List<Connector>();
            var ports = new Dictionary<int, int>();

            ConnectorManager manager = ConnectorHelper.GetConnectorManager(element);
            if (manager != null)
            {
                foreach (Connector connector in manager.Connectors)
                {
                    if (connector == null) continue;
                    if (connector.Domain != Domain.DomainPiping) continue;
                    if (connector.ConnectorType == ConnectorType.Logical) continue;

                    NetworkPort port = node.AddPort(ToPortDirection(connector.Direction), connector.IsConnected);
                    connectors.Add(connector);
                    ports[connector.Id] = port.Index;
                }
            }

            _connectorsByNode[node.Index] = connectors;
            _portByConnectorId[node.Index] = ports;
        }

        private void FillPipeData(Element element, NetworkNode node)
        {
            double lengthFeet = 0.0;
            Parameter length = element.get_Parameter(BuiltInParameter.CURVE_ELEM_LENGTH);
            if (length != null && length.HasValue && length.StorageType == StorageType.Double)
                lengthFeet = length.AsDouble();

            if (!(lengthFeet > 0.0))
            {
                var location = element.Location as LocationCurve;
                if (location != null && location.Curve != null) lengthFeet = location.Curve.Length;
            }

            node.LengthM = RevitUnits.ToMeters(lengthFeet);

            double diameterFeet = 0.0;
            Parameter diameter = element.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
            if (diameter != null && diameter.HasValue && diameter.StorageType == StorageType.Double)
                diameterFeet = diameter.AsDouble();

            node.NominalDiameterM = RevitUnits.ToMeters(diameterFeet);
            node.SystemName = GetSystemName(element);

            Element type = _doc.GetElement(element.GetTypeId());
            node.PipeTypeName = type != null ? type.Name : string.Empty;

            string source;
            IList<Core.Hydraulics.PipeSize> sizes = _sizeTable.GetSizes(type as ElementType, out source);
            node.CandidateSizes = sizes;
            node.SizeSource = source;

            if (sizes != null && node.NominalDiameterM > 0.0)
            {
                foreach (Core.Hydraulics.PipeSize size in sizes)
                {
                    if (Math.Abs(size.NominalDiameterM - node.NominalDiameterM) <= 1e-5)
                    {
                        node.InnerDiameterM = size.InnerDiameterM;
                        break;
                    }
                }
            }
        }

        private string GetSystemName(Element element)
        {
            Parameter systemType = element.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
            if (systemType != null)
            {
                Element type = _doc.GetElement(systemType.AsElementId());
                if (type != null && !string.IsNullOrEmpty(type.Name)) return type.Name;
            }

            var pipe = element as Pipe;
            if (pipe != null && pipe.MEPSystem != null) return pipe.MEPSystem.Name;

            return string.Empty;
        }

        // ---- terminals ----------------------------------------------------------------

        private void AddDeadEnd(int nodeIndex, int portIndex)
        {
            _graph.AddTerminal(new NetworkTerminal
            {
                NodeIndex = nodeIndex,
                PortIndex = portIndex,
                ElementNodeIndex = nodeIndex,
                Kind = TerminalKind.DeadEnd,
                Direction = PortDirection.None,
                Name = "Open end"
            });
        }

        private void AddEquipmentTerminal(int nodeIndex, int portIndex, int equipmentNodeIndex, Connector connector)
        {
            Element equipment = connector.Owner;
            FlowReading reading = FlowReader.Read(equipment, _settings, _doc);

            double? flow = null;
            if (reading.FlowM3s.HasValue && reading.FlowM3s.Value > 0.0) flow = reading.FlowM3s.Value;

            _graph.AddTerminal(new NetworkTerminal
            {
                NodeIndex = nodeIndex,
                PortIndex = portIndex,
                ElementNodeIndex = equipmentNodeIndex,
                Kind = TerminalKind.Equipment,
                Direction = ToPortDirection(connector.Direction),
                FlowM3s = flow,
                Name = ElementHelper.Describe(equipment)
            });
        }

        // ---- element helpers ----------------------------------------------------------

        private static Connector FindOther(Connector connector, Element owner)
        {
            ConnectorSet references;
            try
            {
                references = connector.AllRefs;
            }
            catch (Exception)
            {
                return null;
            }

            if (references == null) return null;

            foreach (Connector candidate in references)
            {
                if (candidate == null || candidate.Owner == null) continue;
                if (candidate.Owner.Id == owner.Id) continue;
                if (candidate.Domain != Domain.DomainPiping) continue;
                if (candidate.ConnectorType == ConnectorType.Logical) continue;
                return candidate;
            }

            return null;
        }

        private static NodeKind Classify(Element element)
        {
            if (element is Pipe || element is FlexPipe) return NodeKind.Pipe;

            var instance = element as FamilyInstance;
            if (instance == null) return NodeKind.Equipment;
            if (instance.MEPModel == null || instance.MEPModel.ConnectorManager == null)
                return NodeKind.Equipment;

            if (ElementHelper.IsCategory(instance, BuiltInCategory.OST_PipeFitting) ||
                ElementHelper.IsCategory(instance, BuiltInCategory.OST_PipeAccessory))
                return NodeKind.PassThrough;

            return NodeKind.Equipment;
        }

        private static PortDirection ToPortDirection(FlowDirectionType direction)
        {
            switch (direction)
            {
                case FlowDirectionType.In: return PortDirection.In;
                case FlowDirectionType.Out: return PortDirection.Out;
                default: return PortDirection.Bidirectional;
            }
        }
    }

    internal static class ElementHelper
    {
        public static string Describe(Element element)
        {
            if (element == null) return string.Empty;

            string name = null;
            try
            {
                name = element.Name;
            }
            catch (Exception)
            {
                name = null;
            }

            if (string.IsNullOrEmpty(name) && element.Category != null) name = element.Category.Name;
            return name ?? string.Empty;
        }

        public static bool IsCategory(Element element, BuiltInCategory category)
        {
            return element != null &&
                   element.Category != null &&
                   element.Category.Id == new ElementId(category);
        }

        /// <summary>True for family instances that have at least one piping connector.</summary>
        public static bool IsPipingEquipment(Element element)
        {
            var instance = element as FamilyInstance;
            if (instance == null || instance.MEPModel == null) return false;

            ConnectorManager manager = instance.MEPModel.ConnectorManager;
            if (manager == null) return false;

            foreach (Connector connector in manager.Connectors)
            {
                if (connector == null) continue;
                if (connector.Domain != Domain.DomainPiping) continue;
                if (connector.ConnectorType == ConnectorType.Logical) continue;
                return true;
            }

            return false;
        }

        /// <summary>Number of piping connectors of the element that are connected to a pipe.</summary>
        public static int CountConnectedPipes(Element element)
        {
            ConnectorManager manager = ConnectorHelper.GetConnectorManager(element);
            if (manager == null) return 0;

            int count = 0;
            foreach (Connector connector in manager.Connectors)
            {
                if (connector == null || !connector.IsConnected) continue;
                if (connector.Domain != Domain.DomainPiping) continue;
                if (connector.ConnectorType == ConnectorType.Logical) continue;

                foreach (Connector other in connector.AllRefs)
                {
                    if (other == null || other.Owner == null || other.Owner.Id == element.Id) continue;
                    if (other.Owner is Pipe || other.Owner is FlexPipe) count++;
                }
            }

            return count;
        }
    }
}
