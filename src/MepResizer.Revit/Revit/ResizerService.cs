using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.Revit.DB;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit
{
    /// <summary>An editable design flow for one connected connector on the selected equipment.</summary>
    public sealed class SourceConnectorFlowInput
    {
        internal SourceConnectorFlowInput(NetworkPort port, double? fallbackFlowM3s, string fallbackSource)
        {
            Key = port.Key;
            Name = port.Name;
            Direction = port.Direction;
            InitialFlowM3s = port.FlowM3s;
            FlowSource = port.FlowM3s.HasValue ? "Revit-calculated connector flow" : "No connector flow available";

            // A family-level flow can be used as a convenience only when there is one connected
            // connector. It is never copied to every connector, where it could be double-counted.
            if (!InitialFlowM3s.HasValue && fallbackFlowM3s.HasValue &&
                fallbackFlowM3s.Value >= 0.0 &&
                !double.IsNaN(fallbackFlowM3s.Value) && !double.IsInfinity(fallbackFlowM3s.Value))
            {
                InitialFlowM3s = fallbackFlowM3s;
                FlowSource = fallbackSource ?? "Revit equipment flow";
            }

            FlowM3s = InitialFlowM3s;
        }

        public string Key { get; private set; }
        public string Name { get; private set; }
        public PortDirection Direction { get; private set; }
        public double? InitialFlowM3s { get; private set; }
        public string FlowSource { get; private set; }
        public double? FlowM3s { get; set; }
    }

    /// <summary>A required design demand for a physically open pipe connector.</summary>
    public sealed class StubOutFlowInput
    {
        internal StubOutFlowInput(NetworkTerminal terminal, Element element, XYZ origin)
        {
            Key = terminal.Key;
            Name = terminal.Name;
            ElementId = element.Id;
            Origin = origin;
            FlowM3s = null;
        }

        public string Key { get; private set; }
        public string Name { get; private set; }
        public ElementId ElementId { get; private set; }
        public XYZ Origin { get; private set; }
        public double? FlowM3s { get; set; }
    }

    /// <summary>One piece of equipment the sizing starts from, as shown in the dialog.</summary>
    public sealed class EquipmentItem
    {
        internal EquipmentItem(
            Element element,
            string name,
            string typeName,
            FlowReading reading,
            int connectedPipes,
            NetworkGraph graph,
            bool graphTruncated,
            Document document)
        {
            Element = element;
            Name = name;
            TypeName = typeName;
            ConnectedPipes = connectedPipes;
            FlowM3s = reading.FlowM3s.HasValue && reading.FlowM3s.Value > 0.0
                ? reading.FlowM3s.Value
                : 0.0;
            PreparedGraph = graph;
            PreparedGraphTruncated = graphTruncated;

            SourceFlows = new List<SourceConnectorFlowInput>();
            StubOutFlows = new List<StubOutFlowInput>();

            var connectedRootPorts = new HashSet<int>();
            foreach (NetworkEdge edge in graph.Edges)
            {
                if (edge.NodeA == graph.RootIndex) connectedRootPorts.Add(edge.PortA);
                if (edge.NodeB == graph.RootIndex) connectedRootPorts.Add(edge.PortB);
            }

            int connectedPortCount = connectedRootPorts.Count;
            foreach (NetworkPort port in graph.Root.Ports)
            {
                if (!connectedRootPorts.Contains(port.Index)) continue;

                double? fallback = connectedPortCount == 1 ? reading.FlowM3s : (double?)null;
                SourceFlows.Add(new SourceConnectorFlowInput(port, fallback, reading.Source));
            }

            foreach (NetworkTerminal terminal in graph.Terminals)
            {
                if (!terminal.IsOpenPipeEnd) continue;
                Element terminalElement = document.GetElement(graph.Nodes[terminal.NodeIndex].Key);
                if (terminalElement != null)
                {
                    XYZ origin = FindConnectorOrigin(terminalElement, terminal.Key);
                    StubOutFlows.Add(new StubOutFlowInput(terminal, terminalElement, origin));
                }
            }
        }

        private static XYZ FindConnectorOrigin(Element element, string key)
        {
            if (element == null || string.IsNullOrEmpty(key)) return null;

            ConnectorManager manager = ConnectorHelper.GetConnectorManager(element);
            if (manager == null) return null;

            foreach (Connector connector in manager.Connectors)
            {
                if (connector == null) continue;
                if (!string.Equals(NetworkBuilder.PortKey(element, connector), key, StringComparison.Ordinal)) continue;

                try
                {
                    return connector.Origin;
                }
                catch (Exception)
                {
                    return null;
                }
            }

            return null;
        }

        public Element Element { get; private set; }
        public string Name { get; private set; }
        public string TypeName { get; private set; }
        public int ConnectedPipes { get; private set; }

        /// <summary>Overall flow used by the sizing engine, derived from the connector inputs.</summary>
        public double FlowM3s { get; set; }

        public IList<SourceConnectorFlowInput> SourceFlows { get; private set; }
        public IList<StubOutFlowInput> StubOutFlows { get; private set; }

        internal NetworkGraph PreparedGraph { get; set; }
        internal bool PreparedGraphTruncated { get; private set; }
    }

    /// <summary>What happened when the results were written to the model.</summary>
    public sealed class ApplySummary
    {
        internal ApplySummary()
        {
            Messages = new List<string>();
        }

        public int Resized { get; internal set; }

        public int ResizeFailed { get; internal set; }

        public int ParametersWritten { get; internal set; }

        public int ParametersFailed { get; internal set; }

        public int FittingsResized { get; internal set; }

        public int FittingsFailed { get; internal set; }

        public IList<string> Messages { get; private set; }
    }

    /// <summary>
    /// Connects the Revit model with the sizing engine: reads the pipework or ductwork
    /// around the selected equipment, sizes it and writes the results back.
    /// </summary>
    public sealed class ResizerService
    {
        private readonly Document _doc;
        private readonly ResizerSettings _settings;
        private readonly MepDomain _domain;
        private readonly Domain _revitDomain;

        public ResizerService(Document doc, ResizerSettings settings)
            : this(doc, settings, MepDomain.Piping)
        {
        }

        public ResizerService(Document doc, ResizerSettings settings, MepDomain domain)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _domain = domain;
            _revitDomain = domain == MepDomain.Hvac ? Domain.DomainHvac : Domain.DomainPiping;
        }

        public ResizerSettings Settings
        {
            get { return _settings; }
        }

        /// <summary>Whether this service sizes pipes or ducts.</summary>
        public MepDomain Discipline
        {
            get { return _domain; }
        }

        private bool IsHvac
        {
            get { return _domain == MepDomain.Hvac; }
        }

        public EquipmentItem Describe(Element equipment)
        {
            if (equipment == null) throw new ArgumentNullException(nameof(equipment));

            FlowReading reading = FlowReader.Read(equipment, _settings, _doc, _revitDomain);

            string typeName = string.Empty;
            Element type = _doc.GetElement(equipment.GetTypeId());
            if (type != null) typeName = type.Name;

            var builder = new NetworkBuilder(_doc, _settings, _revitDomain);
            NetworkGraph graph = builder.Build(equipment);

            return new EquipmentItem(
                equipment,
                ElementHelper.Describe(equipment),
                typeName,
                reading,
                ElementHelper.CountConnectedCurves(equipment, _revitDomain),
                graph,
                builder.Truncated,
                _doc);
        }

        /// <summary>
        /// Sizes the pipework or ductwork of every equipment item with a source flow or
        /// stub-out demand. The reports are combined into one; a pipe or duct reached from two equipment items keeps the
        /// larger design flow.
        /// </summary>
        public SizingReport Analyze(IList<EquipmentItem> items, RuleSet rules)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (rules == null) throw new ArgumentNullException(nameof(rules));

            var reports = new List<SizingReport>();
            var notes = new List<string>();
            var typeMatcher = new FittingTypeMatcher(_doc);
            var ductTypeMatcher = new DuctFittingTypeMatcher(_doc);
            string work = IsHvac ? "ductwork" : "pipework";

            foreach (EquipmentItem item in items)
            {
                if (item == null) continue;

                bool hasFlow = item.FlowM3s > 0.0;
                foreach (StubOutFlowInput stubOut in item.StubOutFlows)
                {
                    if (stubOut.FlowM3s.HasValue && stubOut.FlowM3s.Value > 0.0)
                    {
                        hasFlow = true;
                        break;
                    }
                }

                if (!hasFlow)
                {
                    foreach (StubOutFlowInput stubOut in item.StubOutFlows)
                    {
                        if (stubOut.FlowM3s.HasValue) continue;
                        notes.Add(item.Name + ": no flow was entered for open stub-out \"" + stubOut.Name +
                            "\". Enter its required demand before sizing the connected " + work + ".");
                    }

                    notes.Add(item.Name + ": no positive source flow or stub-out demand was entered, so its " + work + " was not sized.");
                    continue;
                }

                NetworkGraph graph = item.PreparedGraph;
                bool truncated = item.PreparedGraphTruncated;
                if (graph != null)
                {
                    item.PreparedGraph = null;
                }
                else
                {
                    var builder = new NetworkBuilder(_doc, _settings, _revitDomain);
                    graph = builder.Build(item.Element);
                    truncated = builder.Truncated;
                }

                if (graph.Nodes.Count <= 1)
                {
                    notes.Add(item.Name + ": no connected " + work + " was found.");
                    continue;
                }

                ApplyFlowInputs(graph, item);

                if (truncated)
                    notes.Add(item.Name + ": the connected " + work + " is very large; only the first part was analysed.");

                reports.Add(IsHvac
                    ? DuctSizingEngine.Size(graph, rules, item.FlowM3s, ductTypeMatcher)
                    : SizingEngine.Size(graph, rules, item.FlowM3s, typeMatcher, typeMatcher));
            }

            SizingReport merged = SizingReport.Merge(reports);
            foreach (string note in notes) merged.Warnings.Add(note);
            return merged;
        }

        private static void ApplyFlowInputs(NetworkGraph graph, EquipmentItem item)
        {
            var sourceByKey = new Dictionary<string, SourceConnectorFlowInput>(StringComparer.Ordinal);
            foreach (SourceConnectorFlowInput input in item.SourceFlows)
            {
                if (input == null || string.IsNullOrEmpty(input.Key)) continue;
                sourceByKey[input.Key] = input;
            }

            foreach (NetworkPort port in graph.Root.Ports)
            {
                SourceConnectorFlowInput input;
                if (string.IsNullOrEmpty(port.Key) || !sourceByKey.TryGetValue(port.Key, out input)) continue;
                if (input.FlowM3s.HasValue) port.FlowM3s = input.FlowM3s;
            }

            var stubOutByKey = new Dictionary<string, StubOutFlowInput>(StringComparer.Ordinal);
            foreach (StubOutFlowInput input in item.StubOutFlows)
            {
                if (input == null || string.IsNullOrEmpty(input.Key)) continue;
                stubOutByKey[input.Key] = input;
            }

            foreach (NetworkTerminal terminal in graph.Terminals)
            {
                if (!terminal.IsOpenPipeEnd || string.IsNullOrEmpty(terminal.Key)) continue;

                StubOutFlowInput input;
                if (!stubOutByKey.TryGetValue(terminal.Key, out input) || !input.FlowM3s.HasValue) continue;

                terminal.FlowM3s = input.FlowM3s;
                terminal.Direction = PortDirection.In;
            }
        }

        /// <summary>
        /// Applies the ticked results: resizes the pipes or ducts, switches size-coded
        /// fittings to their new type or resizes connector-driven fittings, and writes the
        /// shared parameters.
        /// Flow inputs are used for this sizing run only and are not written to family parameters.
        /// </summary>
        public ApplySummary Apply(SizingReport report)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));

            var summary = new ApplySummary();

            using (var transaction = new Transaction(_doc, IsHvac ? "MEP Resizer - size ducts" : "MEP Resizer - size pipes"))
            {
                transaction.Start();

                bool parametersBound = false;
                if (_settings.WriteSharedParameters)
                {
                    string error;
                    parametersBound = SharedParameters.EnsureBound(_doc, _doc.Application, _settings.SharedParameterGroup, _domain, out error);
                    if (!parametersBound)
                        summary.Messages.Add("The shared parameters were not created: " + error +
                            " The size changes were still applied.");
                }

                foreach (PipeSizingResult result in report.Pipes)
                {
                    Element element = _doc.GetElement(result.Key);
                    if (element == null)
                    {
                        summary.Messages.Add(result.PipeName + ": the " + (result.IsDuct ? "duct" : "pipe") + " was not found in the model.");
                        continue;
                    }

                    if (result.CanApply)
                    {
                        if (result.IsDuct) ResizeDuct(element, result, summary);
                        else Resize(element, result, summary);
                    }

                    if (parametersBound && result.FlowM3s > 0.0)
                    {
                        try
                        {
                            if (SharedParameters.Write(element, result, _domain)) summary.ParametersWritten++;
                            else
                            {
                                summary.ParametersFailed++;
                                summary.Messages.Add(result.PipeName + ": the shared parameters could not be written.");
                            }
                        }
                        catch (Exception ex)
                        {
                            summary.ParametersFailed++;
                            summary.Messages.Add(result.PipeName + ": " + ex.Message);
                        }
                    }
                }

                // Apply fitting changes before a standalone regeneration of the resized pipes.
                // Regenerating here can make Revit insert a transition on each side of a
                // size-coded fitting while its original type is still in place. Changing the
                // fitting first lets Revit resolve only the side that remains a different size.
                foreach (FittingResult result in report.Fittings)
                {
                    if (!result.CanApply) continue;
                    if ((result.Status & FittingStatus.ConnectorResize) != 0)
                        ResizeFittingConnectors(result, summary);
                    else
                        ResizeFitting(result, summary);
                }

                try
                {
                    _doc.Regenerate();
                }
                catch (Exception)
                {
                }

                transaction.Commit();
            }

            return summary;
        }

        private void Resize(Element element, PipeSizingResult result, ApplySummary summary)
        {
            string size = UnitConverter.FormatWithUnit(
                UnitConverter.LengthFromSi(result.NewNominalM, UnitConverter.DefaultLengthUnit(_settings.UnitSystem)),
                1,
                UnitConverter.Symbol(UnitConverter.DefaultLengthUnit(_settings.UnitSystem)));

            try
            {
                Parameter diameter = element.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                double target = RevitUnits.ToFeet(result.NewNominalM);

                bool set = diameter != null && !diameter.IsReadOnly && diameter.Set(target);
                if (set && Math.Abs(diameter.AsDouble() - target) > 1e-6) set = false;

                if (set)
                {
                    summary.Resized++;
                }
                else
                {
                    summary.ResizeFailed++;
                    summary.Messages.Add(result.PipeName + ": the diameter could not be set to " + size +
                        ". The size may not be in the size table of the pipe type.");
                }
            }
            catch (Exception ex)
            {
                summary.ResizeFailed++;
                summary.Messages.Add(result.PipeName + ": " + ex.Message);
            }
        }

        /// <summary>
        /// Sets the size of a duct: the diameter of a round duct, the width and the height
        /// of a rectangular or oval one. A duct that could not be set is put back the way
        /// it was.
        /// </summary>
        private void ResizeDuct(Element element, PipeSizingResult result, ApplySummary summary)
        {
            DuctSize size = result.NewDuctSize;
            if (size == null) return;

            string text = size.Format(UnitConverter.DefaultLengthUnit(_settings.UnitSystem));

            try
            {
                bool set;

                if (size.Shape == DuctShape.Round)
                {
                    set = SetLength(element, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, size.DiameterM);
                }
                else
                {
                    Parameter width = element.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                    Parameter height = element.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);

                    double originalWidth = width != null && width.HasValue ? width.AsDouble() : 0.0;
                    double originalHeight = height != null && height.HasValue ? height.AsDouble() : 0.0;

                    set = SetLength(width, size.WidthM) && SetLength(height, size.HeightM);

                    if (!set)
                    {
                        try
                        {
                            if (width != null && originalWidth > 0.0) width.Set(originalWidth);
                            if (height != null && originalHeight > 0.0) height.Set(originalHeight);
                        }
                        catch (Exception)
                        {
                            // The transaction is rolled back by the caller when this fails.
                        }
                    }
                }

                if (set)
                {
                    summary.Resized++;
                }
                else
                {
                    summary.ResizeFailed++;
                    summary.Messages.Add(result.PipeName + ": the size could not be set to " + text +
                        ". The size may not be in the duct size table, or the duct may not be resizable.");
                }
            }
            catch (Exception ex)
            {
                summary.ResizeFailed++;
                summary.Messages.Add(result.PipeName + ": " + ex.Message);
            }
        }

        private static bool SetLength(Element element, BuiltInParameter parameter, double meters)
        {
            return SetLength(element.get_Parameter(parameter), meters);
        }

        private static bool SetLength(Parameter parameter, double meters)
        {
            if (parameter == null || parameter.IsReadOnly) return false;

            double target = RevitUnits.ToFeet(meters);
            if (!parameter.Set(target)) return false;

            return Math.Abs(parameter.AsDouble() - target) <= 1e-6;
        }

        /// <summary>
        /// Switches a fitting, valve, damper or air terminal to the type proposed for it and
        /// checks that the new type really has the size of the pipes or ducts. When it does
        /// not, the original type is restored.
        /// </summary>
        private void ResizeFitting(FittingResult result, ApplySummary summary)
        {
            string name = SizingEngine.DescribeFitting(result);
            string size = result.TargetDuctSize != null
                ? result.TargetDuctSize.Format(UnitConverter.DefaultLengthUnit(_settings.UnitSystem))
                : FormatSize(result.TargetSizeM);

            var originalInstance = _doc.GetElement(result.Key) as FamilyInstance;
            if (originalInstance == null)
            {
                summary.FittingsFailed++;
                summary.Messages.Add(name + ": the item was not found in the model.");
                return;
            }

            Element type = _doc.GetElement(result.NewTypeKey);
            if (type == null)
            {
                summary.FittingsFailed++;
                summary.Messages.Add(name + ": the type \"" + result.NewTypeName + "\" was not found in the model.");
                return;
            }

            // Revit may replace a family instance when its type changes. Keep the operation
            // atomic and use the ID returned by ChangeTypeId before inspecting its connectors;
            // the original wrapper can be stale after a replacement.
            bool subTransactionStarted = false;
            using (var subTransaction = new SubTransaction(_doc))
            {
                try
                {
                    subTransaction.Start();
                    subTransactionStarted = true;

                    ElementId originalId = originalInstance.Id;
                    ElementId newId = originalInstance.ChangeTypeId(type.Id);
                    ElementId changedId = newId != null && newId != ElementId.InvalidElementId
                        ? newId
                        : originalId;
                    var changedInstance = _doc.GetElement(changedId) as FamilyInstance;

                    if (changedInstance == null)
                        throw new InvalidOperationException("Revit did not return a valid fitting after the type change.");

                    _doc.Regenerate();
                    bool fits = result.TargetDuctSize != null
                        ? DuctFittingTypeMatcher.MatchesSize(changedInstance, result.TargetDuctSize)
                        : FittingTypeMatcher.MatchesSize(changedInstance, result.TargetSizeM);

                    if (changedInstance.GetTypeId() != type.Id || !fits)
                    {
                        subTransaction.RollBack();
                        subTransactionStarted = false;
                        summary.FittingsFailed++;
                        summary.Messages.Add(name + ": the type \"" + result.NewTypeName + "\" does not fit " + size +
                            "; the item was left unchanged.");
                        return;
                    }

                    TransactionStatus status = subTransaction.Commit();
                    subTransactionStarted = false;
                    if (status == TransactionStatus.Committed)
                    {
                        summary.FittingsResized++;
                    }
                    else
                    {
                        summary.FittingsFailed++;
                        summary.Messages.Add(name + ": Revit did not commit the type change; the item was left unchanged.");
                    }
                }
                catch (Exception ex)
                {
                    if (subTransactionStarted)
                    {
                        try
                        {
                            subTransaction.RollBack();
                        }
                        catch (Exception)
                        {
                            // Keep reporting the original failure; the parent transaction will
                            // report any failure to commit the remaining changes.
                        }
                    }

                    summary.FittingsFailed++;
                    summary.Messages.Add(name + ": " + ex.Message);
                }
            }
        }

        /// <summary>
        /// Sets each round piping connector of a connector-driven fitting to the diameter
        /// of the pipe on that side. The type is not changed. Revit only permits
        /// Connector.Radius to be set when the connector is mapped to a writable instance
        /// parameter in the family; many stock fittings expose that parameter through
        /// MEPFamilyConnectorInfo instead. Try the connector directly, then the associated
        /// diameter/radius parameters, then a mixture of both. Each attempt re-reads the
        /// connectors after regeneration and rolls the whole item back unless every target
        /// matches and no other connector or connected pipe changed.
        /// </summary>
        private void ResizeFittingConnectors(FittingResult result, ApplySummary summary)
        {
            string name = SizingEngine.DescribeFitting(result);
            var instance = _doc.GetElement(result.Key) as FamilyInstance;
            if (instance == null || instance.MEPModel == null || instance.MEPModel.ConnectorManager == null ||
                result.ConnectorTargets == null || result.ConnectorTargets.Count == 0)
            {
                summary.FittingsFailed++;
                summary.Messages.Add(name + ": the item or its connectors were not found in the model.");
                return;
            }

            var connectorIds = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Connector connector in instance.MEPModel.ConnectorManager.Connectors)
            {
                if (connector == null || connector.Domain != Domain.DomainPiping) continue;
                if (connector.ConnectorType == ConnectorType.Logical) continue;

                string key = NetworkBuilder.PortKey(instance, connector);
                if (!result.ConnectorTargets.ContainsKey(key)) continue;
                if (connector.Shape != ConnectorProfileType.Round)
                {
                    summary.FittingsFailed++;
                    summary.Messages.Add(name + ": a non-round connector cannot follow the pipe size.");
                    return;
                }

                connectorIds[key] = connector.Id;
            }

            if (connectorIds.Count != result.ConnectorTargets.Count)
            {
                summary.FittingsFailed++;
                summary.Messages.Add(name + ": one or more connectors changed and could not be found again.");
                return;
            }

            string error = null;
            if (TryConnectorResize(instance, connectorIds, result.ConnectorTargets,
                    ConnectorResizeMode.Direct, out error) ||
                TryConnectorResize(instance, connectorIds, result.ConnectorTargets,
                    ConnectorResizeMode.Parameters, out error) ||
                TryConnectorResize(instance, connectorIds, result.ConnectorTargets,
                    ConnectorResizeMode.Hybrid, out error))
            {
                summary.FittingsResized++;
                return;
            }

            summary.FittingsFailed++;
            summary.Messages.Add(name + ": " +
                (string.IsNullOrWhiteSpace(error) ? "Revit did not accept the connector sizes." : error));
        }

        private enum ConnectorResizeMode
        {
            Direct,
            Parameters,
            Hybrid
        }

        private sealed class ConnectorDirectWrite
        {
            public int ConnectorId;
            public double RadiusFeet;
        }

        private sealed class ConnectorParameterWrite
        {
            public Parameter Parameter;
            public double ValueFeet;
            public string Name;
        }

        private bool TryConnectorResize(
            FamilyInstance instance,
            IDictionary<string, int> connectorIds,
            IDictionary<string, double> targetsM,
            ConnectorResizeMode mode,
            out string error)
        {
            error = null;
            using (var subTransaction = new SubTransaction(_doc))
            {
                try
                {
                    subTransaction.Start();

                    if (TryApplyConnectorWrites(instance, connectorIds, targetsM, mode, out error) &&
                        subTransaction.Commit() == TransactionStatus.Committed)
                    {
                        return true;
                    }

                    if (string.IsNullOrWhiteSpace(error))
                        error = "Revit did not commit the connector resize; the item was left unchanged.";

                    try
                    {
                        subTransaction.RollBack();
                    }
                    catch (Exception)
                    {
                    }

                    return false;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    try
                    {
                        subTransaction.RollBack();
                    }
                    catch (Exception)
                    {
                    }

                    return false;
                }
            }
        }

        private bool TryApplyConnectorWrites(
            FamilyInstance instance,
            IDictionary<string, int> connectorIds,
            IDictionary<string, double> targetsM,
            ConnectorResizeMode mode,
            out string error)
        {
            error = null;
            var direct = new List<ConnectorDirectWrite>();
            var parameters = new Dictionary<ElementId, ConnectorParameterWrite>();

            if (mode == ConnectorResizeMode.Direct)
            {
                foreach (KeyValuePair<string, double> target in targetsM)
                {
                    direct.Add(new ConnectorDirectWrite
                    {
                        ConnectorId = connectorIds[target.Key],
                        RadiusFeet = RevitUnits.ToFeet(target.Value) / 2.0
                    });
                }
            }
            else if (!BuildParameterWrites(instance, connectorIds, targetsM,
                         mode == ConnectorResizeMode.Parameters, direct, parameters, out error))
            {
                return false;
            }

            return ApplyConnectorWrites(instance, connectorIds, targetsM, direct, parameters, out error);
        }

        /// <summary>
        /// Resolves the family instance parameter associated with each connector's
        /// CONNECTOR_DIAMETER (preferred) or CONNECTOR_RADIUS. When requireAll is false,
        /// connectors without a writable association fall back to a direct radius write.
        /// A parameter shared by connectors needing different sizes cannot satisfy them.
        /// </summary>
        private bool BuildParameterWrites(
            FamilyInstance instance,
            IDictionary<string, int> connectorIds,
            IDictionary<string, double> targetsM,
            bool requireAll,
            IList<ConnectorDirectWrite> direct,
            IDictionary<ElementId, ConnectorParameterWrite> parameters,
            out string error)
        {
            error = null;
            Dictionary<int, Connector> connectors = GetConnectorsById(instance);

            foreach (KeyValuePair<string, double> target in targetsM)
            {
                int connectorId = connectorIds[target.Key];
                Connector connector;
                if (!connectors.TryGetValue(connectorId, out connector))
                {
                    error = "one or more connectors changed and could not be found again.";
                    return false;
                }

                double targetFeet = RevitUnits.ToFeet(target.Value);
                ElementId parameterId = ElementId.InvalidElementId;
                bool byRadius = false;
                string associationError = null;

                try
                {
                    var info = connector.GetMEPConnectorInfo() as MEPFamilyConnectorInfo;
                    if (info != null)
                    {
                        ElementId diameterId =
                            info.GetAssociateFamilyParameterId(new ElementId(BuiltInParameter.CONNECTOR_DIAMETER)) ??
                            ElementId.InvalidElementId;
                        ElementId radiusId =
                            info.GetAssociateFamilyParameterId(new ElementId(BuiltInParameter.CONNECTOR_RADIUS)) ??
                            ElementId.InvalidElementId;

                        byRadius = diameterId == ElementId.InvalidElementId;
                        parameterId = byRadius ? radiusId : diameterId;
                    }
                }
                catch (Exception ex)
                {
                    associationError = ex.Message;
                }

                Parameter parameter = parameterId != ElementId.InvalidElementId
                    ? FindParameterById(instance, parameterId)
                    : null;

                if (parameter == null || parameter.IsReadOnly || parameter.StorageType != StorageType.Double)
                {
                    if (requireAll)
                    {
                        error = "The connector size " + FormatSize(target.Value) +
                                " is not driven by a writable instance parameter";
                        if (parameter != null)
                            error += " ('" + ParameterName(parameter) + "' is read-only or not a length)";
                        if (!string.IsNullOrWhiteSpace(associationError))
                            error += "; " + associationError;
                        error += ".";
                        return false;
                    }

                    direct.Add(new ConnectorDirectWrite
                    {
                        ConnectorId = connectorId,
                        RadiusFeet = targetFeet / 2.0
                    });
                    continue;
                }

                double valueFeet = byRadius ? targetFeet / 2.0 : targetFeet;
                ConnectorParameterWrite existing;
                if (parameters.TryGetValue(parameterId, out existing))
                {
                    if (Math.Abs(existing.ValueFeet - valueFeet) > 1e-9)
                    {
                        error = "One family parameter ('" + existing.Name +
                                "') drives several connectors that need different sizes; " +
                                "the fitting cannot follow both pipes.";
                        return false;
                    }
                }
                else
                {
                    parameters[parameterId] = new ConnectorParameterWrite
                    {
                        Parameter = parameter,
                        ValueFeet = valueFeet,
                        Name = ParameterName(parameter)
                    };
                }
            }

            return true;
        }

        private bool ApplyConnectorWrites(
            FamilyInstance instance,
            IDictionary<string, int> connectorIds,
            IDictionary<string, double> targetsM,
            IList<ConnectorDirectWrite> direct,
            IDictionary<ElementId, ConnectorParameterWrite> parameters,
            out string error)
        {
            error = null;
            Dictionary<int, double> beforeConnectors = SnapshotConnectorSizes(instance);
            Dictionary<ElementId, double> beforePipes = SnapshotConnectedPipeDiameters(instance);
            Dictionary<int, Connector> connectors = GetConnectorsById(instance);

            CultureInfo original = CultureInfo.CurrentCulture;
            try
            {
                // Revit parses connector dimensions with the current thread culture.
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

                foreach (ConnectorDirectWrite write in direct)
                {
                    Connector connector;
                    if (!connectors.TryGetValue(write.ConnectorId, out connector))
                    {
                        error = "one or more connectors changed and could not be found again.";
                        return false;
                    }

                    connector.Radius = write.RadiusFeet;
                }

                foreach (ConnectorParameterWrite write in parameters.Values)
                {
                    if (!write.Parameter.Set(write.ValueFeet))
                    {
                        error = "Revit refused the family size parameter '" + write.Name + "'.";
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                error = "A connector size could not be set: " + ex.Message;
                return false;
            }
            finally
            {
                CultureInfo.CurrentCulture = original;
            }

            // Connector objects can be stale after regeneration; re-read every size.
            _doc.Regenerate();
            return VerifyConnectorResize(instance, connectorIds, targetsM,
                beforeConnectors, beforePipes, out error);
        }

        private bool VerifyConnectorResize(
            FamilyInstance instance,
            IDictionary<string, int> connectorIds,
            IDictionary<string, double> targetsM,
            IDictionary<int, double> beforeConnectors,
            IDictionary<ElementId, double> beforePipes,
            out string error)
        {
            error = null;
            Dictionary<int, double> afterConnectors = SnapshotConnectorSizes(instance);
            var targetIds = new HashSet<int>();

            foreach (KeyValuePair<string, double> target in targetsM)
            {
                int connectorId = connectorIds[target.Key];
                targetIds.Add(connectorId);

                double actual;
                if (!afterConnectors.TryGetValue(connectorId, out actual) || !(actual > 0.0) ||
                    Math.Abs(actual - target.Value) > Math.Max(1e-4, target.Value * 0.02))
                {
                    error = "Revit did not accept the connector size " + FormatSize(target.Value) + ".";
                    return false;
                }
            }

            foreach (KeyValuePair<int, double> before in beforeConnectors)
            {
                if (targetIds.Contains(before.Key)) continue;

                double actual;
                if (!afterConnectors.TryGetValue(before.Key, out actual) ||
                    Math.Abs(actual - before.Value) > 1e-4)
                {
                    error = "The size parameter also resized another connector of the item; " +
                            "its ports are not independent.";
                    return false;
                }
            }

            Dictionary<ElementId, double> afterPipes = SnapshotConnectedPipeDiameters(instance);
            foreach (KeyValuePair<ElementId, double> before in beforePipes)
            {
                double actual;
                if (!afterPipes.TryGetValue(before.Key, out actual) ||
                    Math.Abs(actual - before.Value) > 1e-6)
                {
                    error = "The size parameter also resized a connected pipe; the item was left unchanged.";
                    return false;
                }
            }

            return true;
        }

        private static Dictionary<int, Connector> GetConnectorsById(FamilyInstance instance)
        {
            var map = new Dictionary<int, Connector>();
            if (instance == null || instance.MEPModel == null || instance.MEPModel.ConnectorManager == null)
                return map;

            foreach (Connector connector in instance.MEPModel.ConnectorManager.Connectors)
                if (connector != null) map[connector.Id] = connector;

            return map;
        }

        private static Dictionary<int, double> SnapshotConnectorSizes(FamilyInstance instance)
        {
            var map = new Dictionary<int, double>();
            if (instance == null || instance.MEPModel == null || instance.MEPModel.ConnectorManager == null)
                return map;

            foreach (Connector connector in instance.MEPModel.ConnectorManager.Connectors)
            {
                if (connector == null) continue;
                map[connector.Id] = ConnectorHelper.GetPipingConnectorSize(connector);
            }

            return map;
        }

        private static Dictionary<ElementId, double> SnapshotConnectedPipeDiameters(FamilyInstance instance)
        {
            var map = new Dictionary<ElementId, double>();
            if (instance == null || instance.MEPModel == null || instance.MEPModel.ConnectorManager == null)
                return map;

            foreach (Connector connector in instance.MEPModel.ConnectorManager.Connectors)
            {
                if (connector == null) continue;

                try
                {
                    foreach (Connector other in connector.AllRefs)
                    {
                        if (other == null || other.Owner == null) continue;
                        Element owner = other.Owner;
                        if (owner.Id == instance.Id) continue;

                        Parameter parameter = owner.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                        if (parameter == null || parameter.StorageType != StorageType.Double) continue;
                        map[owner.Id] = parameter.AsDouble();
                    }
                }
                catch (Exception)
                {
                }
            }

            return map;
        }

        private static Parameter FindParameterById(Element element, ElementId id)
        {
            if (element == null || id == null || id == ElementId.InvalidElementId) return null;

            foreach (Parameter parameter in element.Parameters)
                if (parameter.Id == id) return parameter;

            return null;
        }

        private static string ParameterName(Parameter parameter)
        {
            try
            {
                if (parameter != null && parameter.Definition != null &&
                    !string.IsNullOrEmpty(parameter.Definition.Name))
                {
                    return parameter.Definition.Name;
                }
            }
            catch (Exception)
            {
            }

            return "family size parameter";
        }

        private string FormatSize(double sizeM)
        {
            LengthUnit unit = UnitConverter.DefaultLengthUnit(_settings.UnitSystem);
            return UnitConverter.FormatWithUnit(UnitConverter.LengthFromSi(sizeM, unit), 1, UnitConverter.Symbol(unit));
        }

    }
}
