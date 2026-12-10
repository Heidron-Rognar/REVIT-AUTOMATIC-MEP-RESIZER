using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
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
    /// Connects the Revit model with the sizing engine: reads the pipework around the
    /// selected equipment, sizes it and writes the results back.
    /// </summary>
    public sealed class ResizerService
    {
        private readonly Document _doc;
        private readonly ResizerSettings _settings;

        public ResizerService(Document doc, ResizerSettings settings)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public ResizerSettings Settings
        {
            get { return _settings; }
        }

        public EquipmentItem Describe(Element equipment)
        {
            if (equipment == null) throw new ArgumentNullException(nameof(equipment));

            FlowReading reading = FlowReader.Read(equipment, _settings, _doc);

            string typeName = string.Empty;
            Element type = _doc.GetElement(equipment.GetTypeId());
            if (type != null) typeName = type.Name;

            return new EquipmentItem(
                equipment,
                ElementHelper.Describe(equipment),
                typeName,
                reading,
                ElementHelper.CountConnectedPipes(equipment));
        }

        /// <summary>
        /// Sizes the pipework of every equipment item with a flow. The reports are combined
        /// into one; a pipe reached from two equipment items keeps the larger design flow.
        /// </summary>
        public SizingReport Analyze(IList<EquipmentItem> items, RuleSet rules)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (rules == null) throw new ArgumentNullException(nameof(rules));

            var reports = new List<SizingReport>();
            var notes = new List<string>();
            var typeMatcher = new FittingTypeMatcher(_doc);

            foreach (EquipmentItem item in items)
            {
                if (item == null) continue;

                if (!(item.FlowM3s > 0.0))
                {
                    notes.Add(item.Name + ": no flow was entered, so its pipework was not sized.");
                    continue;
                }

                var builder = new NetworkBuilder(_doc, _settings);
                NetworkGraph graph = builder.Build(item.Element);

                if (graph.Nodes.Count <= 1)
                {
                    notes.Add(item.Name + ": no connected pipework was found.");
                    continue;
                }

                if (builder.Truncated)
                    notes.Add(item.Name + ": the connected pipework is very large; only the first part was analysed.");

                reports.Add(SizingEngine.Size(graph, rules, item.FlowM3s, typeMatcher));
            }

            SizingReport merged = SizingReport.Merge(reports);
            foreach (string note in notes) merged.Warnings.Add(note);
            return merged;
        }

        /// <summary>
        /// Applies the ticked results: resizes the pipes, switches the fittings and valves
        /// to their new type, writes the shared parameters and stores edited equipment
        /// flows back in their parameter.
        /// </summary>
        public ApplySummary Apply(SizingReport report, IList<EquipmentItem> items)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));

            var summary = new ApplySummary();

            using (var transaction = new Transaction(_doc, "MEP Resizer - size pipes"))
            {
                transaction.Start();

                bool parametersBound = false;
                if (_settings.WriteSharedParameters)
                {
                    string error;
                    parametersBound = SharedParameters.EnsureBound(_doc, _doc.Application, _settings.SharedParameterGroup, out error);
                    if (!parametersBound)
                        summary.Messages.Add("The shared parameters were not created: " + error);
                }

                foreach (PipeSizingResult result in report.Pipes)
                {
                    Element element = _doc.GetElement(result.Key);
                    if (element == null)
                    {
                        summary.Messages.Add(result.PipeName + ": the pipe was not found in the model.");
                        continue;
                    }

                    if (result.CanApply) Resize(element, result, summary);

                    if (parametersBound && result.FlowM3s > 0.0)
                    {
                        try
                        {
                            if (SharedParameters.Write(element, result)) summary.ParametersWritten++;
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
        /// Switches a fitting or valve to the type proposed for it and checks that the new
        /// type really has the size of the pipes. When it does not, the original type is
        /// restored.
        /// </summary>
        private void ResizeFitting(FittingResult result, ApplySummary summary)
        {
            string name = SizingEngine.DescribeFitting(result);
            string size = FormatSize(result.TargetSizeM);

            try
            {
                var instance = _doc.GetElement(result.Key) as FamilyInstance;
                if (instance == null)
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

                ElementId original = instance.GetTypeId();
                instance.ChangeTypeId(type.Id);

                if (instance.GetTypeId() == type.Id && FittingTypeMatcher.MatchesSize(instance, result.TargetSizeM))
                {
                    summary.FittingsResized++;
                    return;
                }

                instance.ChangeTypeId(original);
                summary.FittingsFailed++;
                summary.Messages.Add(name + ": the type \"" + result.NewTypeName + "\" does not fit " + size +
                    "; the item was left unchanged.");
            }
            catch (Exception ex)
            {
                summary.FittingsFailed++;
                summary.Messages.Add(name + ": " + ex.Message);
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
