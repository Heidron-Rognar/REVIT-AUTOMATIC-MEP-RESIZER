using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using CoreDuctShape = MepResizer.Core.Hydraulics.DuctShape;

namespace MepResizer.Revit
{
    /// <summary>
    /// Turns the pipework or ductwork connected to one piece of equipment into a network
    /// graph.
    ///
    /// The traversal starts at the equipment's connectors of the given discipline (piping
    /// or HVAC) and follows connections through pipes or ducts, fittings and inline
    /// accessories. It stops at other equipment, which becomes a terminal of the run; an
    /// air terminal with a single duct connection ends its run in the same way and is also
    /// kept as an item that follows the duct it is connected to. Depending on the traversal
    /// mode the builder either follows the whole connected run or looks only at the pipes
    /// or ducts attached directly to the equipment.
    /// </summary>
    internal sealed class NetworkBuilder
    {
        private const int MaxNodes = 100000;

        private readonly Document _doc;
        private readonly ResizerSettings _settings;
        private readonly Domain _domain;
        private readonly PipeSizeTable _sizeTable;
        private readonly DuctSizeTable _ductSizeTable;

        private readonly Dictionary<ElementId, int> _nodeByElement = new Dictionary<ElementId, int>();
        private readonly Dictionary<int, Element> _elementByNode = new Dictionary<int, Element>();
        private readonly Dictionary<int, List<Connector>> _connectorsByNode = new Dictionary<int, List<Connector>>();
        private readonly Dictionary<int, Dictionary<int, int>> _portByConnectorId =
            new Dictionary<int, Dictionary<int, int>>();

        private NetworkGraph _graph;

        public NetworkBuilder(Document doc, ResizerSettings settings)
            : this(doc, settings, Domain.DomainPiping)
        {
        }

        public NetworkBuilder(Document doc, ResizerSettings settings, Domain domain)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _domain = domain;
            _sizeTable = new PipeSizeTable(doc);
            _ductSizeTable = new DuctSizeTable(doc);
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
                    if (nodeIndex != _graph.RootIndex && !IsRunEnd(nodeIndex) && IsCurve(element))
                        AddDeadEnd(nodeIndex, portIndex, IsPhysicalPipeEnd(nodeIndex));
                    continue;
                }

                Connector other = FindOther(connector, element);
                if (other == null || other.Owner == null)
                {
                    // Connected to something that has no connector of its own in this discipline.
                    if (nodeIndex != _graph.RootIndex && !IsRunEnd(nodeIndex))
                        AddDeadEnd(nodeIndex, portIndex, false);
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
                else
                {
                    // An air terminal with one duct connection ends the run with its own flow.
                    if (IsRunEnd(otherNode)) AddEquipmentTerminal(nodeIndex, portIndex, otherNode, other);

                    if (created)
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
        }

        /// <summary>
        /// True for an air terminal with a single duct connection: the run ends there, so
        /// its other side is not an open end of the ductwork.
        /// </summary>
        private bool IsRunEnd(int nodeIndex)
        {
            if (_domain != Domain.DomainHvac) return false;
            if (!_graph.Nodes[nodeIndex].IsAirTerminal) return false;

            int connected = 0;
            foreach (Connector connector in _connectorsByNode[nodeIndex])
            {
                if (connector != null && connector.IsConnected) connected++;
            }

            return connected == 1;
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
                if (!IsCurve(other.Owner)) continue;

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
                        AddDeadEnd(pipeNode, i, IsPhysicalPipeEnd(pipeNode));
                        continue;
                    }

                    Connector far = FindOther(pipeConnectors[i], pipeElement);
                    if (far == null || far.Owner == null)
                    {
                        AddDeadEnd(pipeNode, i, false);
                        continue;
                    }

                    if (Classify(far.Owner) == NodeKind.Equipment || IsRunEndElement(far.Owner))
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
            node.IsResizable = kind == NodeKind.Pipe && !(element is FlexPipe) && !(element is FlexDuct);

            if (_domain == Domain.DomainHvac)
            {
                if (kind == NodeKind.Pipe) FillDuctData(element, node);
                else if (kind == NodeKind.PassThrough) FillDuctItemData(element, node);
            }
            else
            {
                if (kind == NodeKind.Pipe) FillPipeData(element, node);
                else if (kind == NodeKind.PassThrough) FillFittingData(element, node);
            }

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

            var directionOrdinals = new Dictionary<PortDirection, int>();
            ConnectorManager manager = ConnectorHelper.GetConnectorManager(element);
            if (manager != null)
            {
                foreach (Connector connector in manager.Connectors)
                {
                    if (connector == null) continue;
                    if (connector.Domain != _domain) continue;
                    if (connector.ConnectorType == ConnectorType.Logical) continue;

                    PortDirection direction = ToPortDirection(connector.Direction);
                    int ordinal;
                    directionOrdinals.TryGetValue(direction, out ordinal);
                    ordinal++;
                    directionOrdinals[direction] = ordinal;

                    NetworkPort port = node.AddPort(direction, connector.IsConnected);
                    port.Key = PortKey(element, connector);
                    port.Name = PortName(direction, ordinal);
                    port.SizeM = _domain == Domain.DomainPiping
                        ? ConnectorHelper.GetPipingConnectorSize(connector)
                        : 0.0;
                    if (node.Kind == NodeKind.Pipe && !(node.ConnectorDiameterM > 0.0) && port.SizeM > 0.0)
                        node.ConnectorDiameterM = port.SizeM;
                    if (node.Index == _graph.RootIndex && connector.IsConnected)
                        port.FlowM3s = ReadConnectorFlow(connector);

                    connectors.Add(connector);
                    ports[connector.Id] = port.Index;
                }
            }

            _connectorsByNode[node.Index] = connectors;
            _portByConnectorId[node.Index] = ports;
        }

        internal static string PortKey(Element element, Connector connector)
        {
            return element.UniqueId + "|connector:" + connector.Id.ToString(CultureInfo.InvariantCulture);
        }

        private static string PortName(PortDirection direction, int ordinal)
        {
            string name = direction == PortDirection.Out
                ? "Outlet"
                : direction == PortDirection.In ? "Inlet" : "Bidirectional connector";
            return name + " " + ordinal.ToString(CultureInfo.CurrentCulture);
        }

        private static double? ReadConnectorFlow(Connector connector)
        {
            try
            {
                double flow = Math.Abs(connector.Flow);
                if (double.IsNaN(flow) || double.IsInfinity(flow)) return null;

                double flowM3s = RevitUnits.FlowToSi(flow);
                return !double.IsNaN(flowM3s) && !double.IsInfinity(flowM3s)
                    ? (double?)flowM3s
                    : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Length, current size, system and size table of a duct.</summary>
        private void FillDuctData(Element element, NetworkNode node)
        {
            node.LengthM = RevitUnits.ToMeters(LengthFeet(element));
            node.SystemName = GetDuctSystemName(element);

            Element type = _doc.GetElement(element.GetTypeId());
            node.PipeTypeName = type != null ? type.Name : string.Empty;

            CoreDuctShape shape;
            node.CurrentDuctSize = ReadDuctSize(element, type, out shape);
            node.DuctSizes = _ductSizeTable.GetSizes(shape);
            node.SizeSource = node.DuctSizes != null ? node.DuctSizes.Source : null;
        }

        /// <summary>Family, size and loss data of a duct fitting, damper or air terminal.</summary>
        private void FillDuctItemData(Element element, NetworkNode node)
        {
            var instance = element as FamilyInstance;
            if (instance == null) return;

            Element type = _doc.GetElement(element.GetTypeId());

            node.IsAccessory = ElementHelper.IsCategory(instance, BuiltInCategory.OST_DuctAccessory);
            node.IsAirTerminal = ElementHelper.IsCategory(instance, BuiltInCategory.OST_DuctTerminal);
            node.FamilyName = FamilyNameOf(type);
            node.CurrentDuctSize = ConnectorHelper.GetDuctSize(instance);
            node.Loss = DuctLossReader.Read(instance);
        }

        private static double LengthFeet(Element element)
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

            return lengthFeet;
        }

        /// <summary>Reads a length parameter in metres; zero when it has no value.</summary>
        private static double ReadLength(Element element, BuiltInParameter parameter)
        {
            Parameter value = element.get_Parameter(parameter);
            if (value == null || !value.HasValue || value.StorageType != StorageType.Double) return 0.0;

            double feet = value.AsDouble();
            return double.IsNaN(feet) || double.IsInfinity(feet) || !(feet > 0.0) ? 0.0 : RevitUnits.ToMeters(feet);
        }

        /// <summary>
        /// Current size of a duct, from its size parameters. The shape comes from the duct
        /// type; without it, a diameter means round and a width and height mean rectangular.
        /// </summary>
        private static DuctSize ReadDuctSize(Element element, Element type, out CoreDuctShape shape)
        {
            shape = CoreDuctShape.Round;

            ConnectorProfileType profile = ConnectorProfileType.Invalid;
            var curveType = type as MEPCurveType;
            if (curveType != null)
            {
                try
                {
                    profile = curveType.Shape;
                }
                catch (Exception)
                {
                    profile = ConnectorProfileType.Invalid;
                }
            }

            double diameter = ReadLength(element, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
            double width = ReadLength(element, BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
            double height = ReadLength(element, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);

            if (profile == ConnectorProfileType.Invalid)
            {
                if (diameter > 0.0) profile = ConnectorProfileType.Round;
                else if (width > 0.0 && height > 0.0) profile = ConnectorProfileType.Rectangular;
            }

            switch (profile)
            {
                case ConnectorProfileType.Round:
                    if (!(diameter > 0.0)) return null;
                    shape = CoreDuctShape.Round;
                    return DuctSize.Round(diameter);

                case ConnectorProfileType.Rectangular:
                    if (!(width > 0.0) || !(height > 0.0)) return null;
                    shape = CoreDuctShape.Rectangular;
                    return DuctSize.Rectangular(width, height);

                case ConnectorProfileType.Oval:
                    if (!(width > 0.0) || !(height > 0.0)) return null;
                    shape = CoreDuctShape.Oval;
                    return DuctSize.Oval(width, height);

                default:
                    return null;
            }
        }

        private void FillPipeData(Element element, NetworkNode node)
        {
            node.LengthM = RevitUnits.ToMeters(LengthFeet(element));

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

        private string GetDuctSystemName(Element element)
        {
            Parameter systemType = element.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM);
            if (systemType != null)
            {
                Element type = _doc.GetElement(systemType.AsElementId());
                if (type != null && !string.IsNullOrEmpty(type.Name)) return type.Name;
            }

            var duct = element as Duct;
            if (duct != null && duct.MEPSystem != null) return duct.MEPSystem.Name;

            return string.Empty;
        }

        // ---- terminals ----------------------------------------------------------------

        private bool IsPhysicalPipeEnd(int nodeIndex)
        {
            if (_domain != Domain.DomainPiping) return false;

            Element element = _elementByNode[nodeIndex];
            return element is Pipe || element is FlexPipe;
        }

        private void AddDeadEnd(int nodeIndex, int portIndex, bool isOpenPipeEnd)
        {
            NetworkPort port = _graph.Nodes[nodeIndex].Ports[portIndex];
            NetworkNode node = _graph.Nodes[nodeIndex];
            isOpenPipeEnd = isOpenPipeEnd && IsPhysicalPipeEnd(nodeIndex);

            string name = isOpenPipeEnd
                ? node.Name + " - open pipe end (" + port.Name + ")"
                : port.IsConnected ? "Unresolved connection" : node.Name + " - open duct end (" + port.Name + ")";

            _graph.AddTerminal(new NetworkTerminal
            {
                Key = port.Key,
                NodeIndex = nodeIndex,
                PortIndex = portIndex,
                ElementNodeIndex = nodeIndex,
                Kind = TerminalKind.DeadEnd,
                Direction = PortDirection.None,
                IsOpenPipeEnd = isOpenPipeEnd,
                Name = name
            });
        }

        private void AddEquipmentTerminal(int nodeIndex, int portIndex, int equipmentNodeIndex, Connector connector)
        {
            Element equipment = connector.Owner;
            FlowReading reading = FlowReader.Read(equipment, _settings, _doc, _domain);

            double? flow = null;
            if (reading.FlowM3s.HasValue && reading.FlowM3s.Value >= 0.0) flow = reading.FlowM3s.Value;

            _graph.AddTerminal(new NetworkTerminal
            {
                Key = _graph.Nodes[nodeIndex].Ports[portIndex].Key,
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

        private Connector FindOther(Connector connector, Element owner)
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
                if (candidate.Domain != _domain) continue;
                if (candidate.ConnectorType == ConnectorType.Logical) continue;
                return candidate;
            }

            return null;
        }

        private NodeKind Classify(Element element)
        {
            if (IsCurve(element)) return NodeKind.Pipe;

            var instance = element as FamilyInstance;
            if (instance == null) return NodeKind.Equipment;
            if (instance.MEPModel == null || instance.MEPModel.ConnectorManager == null)
                return NodeKind.Equipment;

            if (_domain == Domain.DomainHvac)
            {
                if (ElementHelper.IsCategory(instance, BuiltInCategory.OST_DuctFitting) ||
                    ElementHelper.IsCategory(instance, BuiltInCategory.OST_DuctAccessory) ||
                    ElementHelper.IsCategory(instance, BuiltInCategory.OST_DuctTerminal))
                    return NodeKind.PassThrough;
            }
            else if (ElementHelper.IsCategory(instance, BuiltInCategory.OST_PipeFitting) ||
                     ElementHelper.IsCategory(instance, BuiltInCategory.OST_PipeAccessory))
            {
                return NodeKind.PassThrough;
            }

            return NodeKind.Equipment;
        }

        private static bool IsCurve(Element element)
        {
            return element is Pipe || element is FlexPipe || element is Duct || element is FlexDuct;
        }

        /// <summary>
        /// True for an air terminal family instance that has exactly one connected HVAC
        /// connector, without adding it to the graph.
        /// </summary>
        private bool IsRunEndElement(Element element)
        {
            if (_domain != Domain.DomainHvac) return false;
            if (!ElementHelper.IsCategory(element, BuiltInCategory.OST_DuctTerminal)) return false;

            var instance = element as FamilyInstance;
            if (instance == null || instance.MEPModel == null) return false;

            ConnectorManager manager = instance.MEPModel.ConnectorManager;
            if (manager == null) return false;

            int connected = 0;
            foreach (Connector connector in manager.Connectors)
            {
                if (connector == null || connector.Domain != Domain.DomainHvac) continue;
                if (connector.ConnectorType == ConnectorType.Logical) continue;
                if (connector.IsConnected) connected++;
            }

            return connected == 1;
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

        /// <summary>
        /// True for family instances that have at least one connector of the discipline
        /// (piping or HVAC).
        /// </summary>
        public static bool IsEquipment(Element element, Domain domain)
        {
            var instance = element as FamilyInstance;
            if (instance == null || instance.MEPModel == null) return false;

            ConnectorManager manager = instance.MEPModel.ConnectorManager;
            if (manager == null) return false;

            foreach (Connector connector in manager.Connectors)
            {
                if (connector == null) continue;
                if (connector.Domain != domain) continue;
                if (connector.ConnectorType == ConnectorType.Logical) continue;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Number of connectors of the element, in the discipline, that are connected to a
        /// pipe or duct.
        /// </summary>
        public static int CountConnectedCurves(Element element, Domain domain)
        {
            ConnectorManager manager = ConnectorHelper.GetConnectorManager(element);
            if (manager == null) return 0;

            int count = 0;
            foreach (Connector connector in manager.Connectors)
            {
                if (connector == null || !connector.IsConnected) continue;
                if (connector.Domain != domain) continue;
                if (connector.ConnectorType == ConnectorType.Logical) continue;

                foreach (Connector other in connector.AllRefs)
                {
                    if (other == null || other.Owner == null || other.Owner.Id == element.Id) continue;
                    if (other.Owner is Pipe || other.Owner is FlexPipe ||
                        other.Owner is Autodesk.Revit.DB.Mechanical.Duct ||
                        other.Owner is Autodesk.Revit.DB.Mechanical.FlexDuct)
                    {
                        count++;
                    }
                }
            }

            return count;
        }
    }
}
