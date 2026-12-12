using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit
{
    /// <summary>One piece of equipment the sizing starts from, as shown in the dialog.</summary>
    public sealed class EquipmentItem
    {
        internal EquipmentItem(Element element, string name, string typeName, FlowReading reading, int connectedPipes)
        {
            Element = element;
            Name = name;
            TypeName = typeName;
            FlowSource = reading.Source;
            ConnectedPipes = connectedPipes;
            Reading = reading;

            if (reading.FlowM3s.HasValue && reading.FlowM3s.Value > 0.0)
            {
                InitialFlowM3s = reading.FlowM3s.Value;
                FlowIsKnown = true;
            }

            FlowM3s = InitialFlowM3s;
        }

        public Element Element { get; private set; }

        public string Name { get; private set; }

        public string TypeName { get; private set; }

        /// <summary>Where the flow value came from.</summary>
        public string FlowSource { get; private set; }

        /// <summary>Number of pipes attached directly to the equipment's connectors.</summary>
        public int ConnectedPipes { get; private set; }

        /// <summary>Flow read from the model, in m3/s (0 when none was found).</summary>
        public double InitialFlowM3s { get; private set; }

        public bool FlowIsKnown { get; private set; }

        /// <summary>Flow to size for, in m3/s. The dialog replaces it with what the user typed.</summary>
        public double FlowM3s { get; set; }

        internal FlowReading Reading { get; private set; }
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

        public int FlowsStored { get; internal set; }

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

            return new EquipmentItem(
                equipment,
                ElementHelper.Describe(equipment),
                typeName,
                reading,
                ElementHelper.CountConnectedCurves(equipment, _revitDomain));
        }

        /// <summary>
        /// Sizes the pipework or ductwork of every equipment item with a flow. The reports
        /// are combined into one; a pipe or duct reached from two equipment items keeps the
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

                if (!(item.FlowM3s > 0.0))
                {
                    notes.Add(item.Name + ": no flow was entered, so its " + work + " was not sized.");
                    continue;
                }

                var builder = new NetworkBuilder(_doc, _settings, _revitDomain);
                NetworkGraph graph = builder.Build(item.Element);

                if (graph.Nodes.Count <= 1)
                {
                    notes.Add(item.Name + ": no connected " + work + " was found.");
                    continue;
                }

                if (builder.Truncated)
                    notes.Add(item.Name + ": the connected " + work + " is very large; only the first part was analysed.");

                reports.Add(IsHvac
                    ? DuctSizingEngine.Size(graph, rules, item.FlowM3s, ductTypeMatcher)
                    : SizingEngine.Size(graph, rules, item.FlowM3s, typeMatcher));
            }

            SizingReport merged = SizingReport.Merge(reports);
            foreach (string note in notes) merged.Warnings.Add(note);
            return merged;
        }

        /// <summary>
        /// Applies the ticked results: resizes the pipes or ducts, switches the fittings,
        /// valves, dampers and air terminals to their new type, writes the shared parameters
        /// and stores edited equipment flows back in their parameter.
        /// </summary>
        public ApplySummary Apply(SizingReport report, IList<EquipmentItem> items)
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
                        summary.Messages.Add("The shared parameters were not created: " + error);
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

                foreach (FittingResult result in report.Fittings)
                {
                    if (result.CanApply) ResizeFitting(result, summary);
                }

                if (items != null) StoreFlows(items, summary);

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

        private string FormatSize(double sizeM)
        {
            LengthUnit unit = UnitConverter.DefaultLengthUnit(_settings.UnitSystem);
            return UnitConverter.FormatWithUnit(UnitConverter.LengthFromSi(sizeM, unit), 1, UnitConverter.Symbol(unit));
        }

        private void StoreFlows(IList<EquipmentItem> items, ApplySummary summary)
        {
            foreach (EquipmentItem item in items)
            {
                if (item == null || !item.FlowIsKnown) continue;
                if (Math.Abs(item.FlowM3s - item.InitialFlowM3s) <= 1e-12) continue;

                Parameter parameter = item.Reading.Parameter;
                if (parameter == null) continue;

                if (FlowReader.Write(parameter, item.Reading.UsesDisplayUnit, item.FlowM3s, _settings))
                {
                    summary.FlowsStored++;
                }
                else
                {
                    summary.Messages.Add(item.Name + ": the flow could not be stored in its parameter.");
                }
            }
        }
    }
}
