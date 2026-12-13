using System;
using System.Collections.Generic;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;

namespace MepResizer.Core.Sizing
{
    [Flags]
    public enum SizingStatus
    {
        None = 0,

        /// <summary>A size was selected that satisfies every limit.</summary>
        Ok = 1,

        /// <summary>The current size already satisfies every limit and was kept.</summary>
        Unchanged = 2,

        /// <summary>The minimum velocity could not be met without breaking a maximum limit.</summary>
        MinVelocityNotMet = 4,

        /// <summary>Even the largest available size exceeds a maximum limit.</summary>
        LimitsExceeded = 8,

        /// <summary>No size table is available for this pipe or duct.</summary>
        NoSizeTable = 16,

        /// <summary>The rule set's filters exclude this pipe.</summary>
        SkippedByFilter = 32,

        /// <summary>The pipe carries no flow.</summary>
        NoFlow = 64,

        /// <summary>The pipe is on a loop and the rule set leaves loops alone.</summary>
        LoopSkipped = 128,

        /// <summary>A size is recommended but the add-in does not change this pipe (for example a flex pipe).</summary>
        NotResizable = 256,

        /// <summary>The size was increased to meet the total head-loss limit of the run.</summary>
        UpsizedForTotalHeadLoss = 512,

        /// <summary>The inner diameter of the existing pipe was not known and was approximated by its nominal size.</summary>
        ExistingSizeApproximate = 1024,

        /// <summary>
        /// No size with the requested aspect ratio meets the target for this duct; the
        /// nearest flatter size, or the nearest size when nothing flatter exists, was used.
        /// </summary>
        AspectRatioAdjusted = 2048
    }

    /// <summary>Sizing outcome for one pipe.</summary>
    public sealed class PipeSizingResult
    {
        public int NodeIndex { get; internal set; }

        /// <summary>Identifier of the pipe in the source model.</summary>
        public string Key { get; internal set; }

        /// <summary>Name of the equipment whose flow drives this pipe.</summary>
        public string EquipmentName { get; internal set; }

        public string PipeName { get; internal set; }
        public string PipeTypeName { get; internal set; }
        public string SystemName { get; internal set; }
        public string SizeSource { get; internal set; }

        /// <summary>Pipe length in metres.</summary>
        public double LengthM { get; internal set; }

        /// <summary>Design flow in m3/s.</summary>
        public double FlowM3s { get; internal set; }

        public FlowBasis FlowBasis { get; internal set; }

        public bool HasCurrentSize { get; internal set; }
        public double CurrentNominalM { get; internal set; }
        public double CurrentInnerM { get; internal set; }

        /// <summary>Diameter of the existing pipe's physical connectors, metres (0 when unknown).</summary>
        public double CurrentConnectorM { get; internal set; }

        /// <summary>Mean velocity in the existing pipe at the design flow, m/s (0 when unknown).</summary>
        public double CurrentVelocity { get; internal set; }

        /// <summary>Pressure drop per metre in the existing pipe at the design flow, Pa/m.</summary>
        public double CurrentGradientPaPerM { get; internal set; }

        /// <summary>Pressure drop over the existing pipe at the design flow, Pa.</summary>
        public double CurrentHeadLossPa { get; internal set; }

        /// <summary>Current size of a duct; null for a pipe.</summary>
        public DuctSize CurrentDuctSize { get; internal set; }

        public bool HasNewSize { get; internal set; }
        public double NewNominalM { get; internal set; }
        public double NewInnerM { get; internal set; }

        /// <summary>Outer diameter of the selected pipe size, metres (0 when unknown).</summary>
        public double NewConnectorM { get; internal set; }

        /// <summary>Selected size of a duct; null for a pipe.</summary>
        public DuctSize NewDuctSize { get; internal set; }

        /// <summary>True when this result belongs to a duct rather than a pipe.</summary>
        public bool IsDuct
        {
            get { return CurrentDuctSize != null || NewDuctSize != null; }
        }

        /// <summary>Mean velocity at the selected size, m/s.</summary>
        public double Velocity { get; internal set; }

        /// <summary>Pressure drop per metre at the selected size, Pa/m.</summary>
        public double GradientPaPerM { get; internal set; }

        /// <summary>Pressure drop over the length of the pipe at the selected size, Pa.</summary>
        public double HeadLossPa { get; internal set; }

        public SizingStatus Status { get; internal set; }

        public string Notes { get; internal set; }

        /// <summary>Set by the user interface: apply this result to the model.</summary>
        public bool Apply { get; set; }

        /// <summary>True when the selected size differs from the current one.</summary>
        public bool Changed
        {
            get
            {
                if (!HasNewSize) return false;

                if (IsDuct)
                    return NewDuctSize != null && (CurrentDuctSize == null || !NewDuctSize.IsSameSize(CurrentDuctSize));

                return HasCurrentSize && Math.Abs(NewNominalM - CurrentNominalM) > 1e-6;
            }
        }

        /// <summary>True when the result can be written to the model.</summary>
        public bool CanApply
        {
            get
            {
                return Apply && HasNewSize && Changed && (Status & SizingStatus.NotResizable) == 0;
            }
        }
    }

    [Flags]
    public enum FittingStatus
    {
        None = 0,

        /// <summary>The current size matches the pipes; nothing to do.</summary>
        Ok = 1,

        /// <summary>A type of the right size was found; the item will be switched to it.</summary>
        Resize = 2,

        /// <summary>The size must change but the family has no type of that size.</summary>
        NoMatchingType = 4,

        /// <summary>The item connects pipes of different sizes (a reducer); left unchanged.</summary>
        DifferentSizes = 8,

        /// <summary>The size of the item could not be read.</summary>
        SizeUnknown = 16,

        /// <summary>No pipe was found on either side of the item.</summary>
        NoPipes = 32,

        /// <summary>No flow passes through the item.</summary>
        NoFlow = 64,

        /// <summary>Neither the family nor the built-in table has a loss value for the item.</summary>
        NoLossData = 128,

        /// <summary>The loss comes from the family (K or Cv).</summary>
        LossFromFamily = 256,

        /// <summary>The loss comes from the built-in table of typical values.</summary>
        LossFromTypical = 512,

        /// <summary>The family uses a loss method the add-in cannot evaluate; a typical value was used.</summary>
        LossMethodNotEvaluated = 1024,

        /// <summary>
        /// The item has connector-driven sizes; each round connector follows the pipe on
        /// its own side instead of switching to a different family type.
        /// </summary>
        ConnectorResize = 2048
    }

    /// <summary>Sizing outcome for one fitting or inline accessory such as a valve.</summary>
    public sealed class FittingResult
    {
        public FittingResult()
        {
            PipeKeys = new List<string>();
            ReachedPipes = new List<int>();
            CurrentConnectorSizes = new Dictionary<string, double>(StringComparer.Ordinal);
            ConnectorTargets = new Dictionary<string, double>(StringComparer.Ordinal);
        }

        public int NodeIndex { get; internal set; }

        /// <summary>Identifier of the item in the source model.</summary>
        public string Key { get; internal set; }

        /// <summary>Name of the equipment whose flow drives this item.</summary>
        public string EquipmentName { get; internal set; }

        /// <summary>Type name of the item.</summary>
        public string Name { get; internal set; }

        public string FamilyName { get; internal set; }
        public string SystemName { get; internal set; }

        /// <summary>True for inline accessories such as valves and dampers; false for fittings.</summary>
        public bool IsAccessory { get; internal set; }

        /// <summary>True for an air terminal at the end of a duct run.</summary>
        public bool IsAirTerminal { get; internal set; }

        /// <summary>Design flow through the item in m3/s (the largest flow of the pipes it connects).</summary>
        public double FlowM3s { get; internal set; }

        /// <summary>Mean velocity used for the loss calculation, m/s.</summary>
        public double Velocity { get; internal set; }

        public bool HasCurrentSize { get; internal set; }

        /// <summary>Current size in metres, read from the item's connectors.</summary>
        public double CurrentSizeM { get; internal set; }

        /// <summary>
        /// Diameter of each round connector, by stable port key. Empty for duct items and
        /// for pipe items whose connector sizes could not be read.
        /// </summary>
        public IDictionary<string, double> CurrentConnectorSizes { get; internal set; }

        public bool HasTargetSize { get; internal set; }

        /// <summary>
        /// Size the item must have to match the pipes, in metres. For a connector-driven
        /// item that connects different sizes, this is the smallest target; the exact
        /// target of each connector is in <see cref="ConnectorTargets"/>.
        /// </summary>
        public double TargetSizeM { get; internal set; }

        /// <summary>Target diameter of each connector, by stable port key.</summary>
        public IDictionary<string, double> ConnectorTargets { get; internal set; }

        /// <summary>Current size of a duct fitting, damper or air terminal; null for a pipe item.</summary>
        public DuctSize CurrentDuctSize { get; internal set; }

        /// <summary>Size a duct fitting, damper or air terminal must have to match its ducts.</summary>
        public DuctSize TargetDuctSize { get; internal set; }

        /// <summary>Identifier of the type the item will be switched to.</summary>
        public string NewTypeKey { get; internal set; }

        public string NewTypeName { get; internal set; }

        public FittingLossMethod LossMethod { get; internal set; }
        public FittingLossSource LossSource { get; internal set; }

        /// <summary>Loss coefficient K used (0 when the loss is not based on K).</summary>
        public double LossCoefficient { get; internal set; }

        /// <summary>Valve flow coefficient Cv used (0 when the loss is not based on Cv).</summary>
        public double LossCv { get; internal set; }

        /// <summary>Short description of where the loss value came from.</summary>
        public string LossLabel { get; internal set; }

        /// <summary>Pressure loss through the item, Pa.</summary>
        public double LossPa { get; internal set; }

        public FittingStatus Status { get; internal set; }
        public string Notes { get; internal set; }

        /// <summary>Keys of the pipes or ducts the item sits between, through a chain of fittings when needed.</summary>
        public IList<string> PipeKeys { get; internal set; }

        /// <summary>Set by the user interface: apply this result to the model.</summary>
        public bool Apply { get; set; }

        /// <summary>True when a type change or a connector resize is proposed.</summary>
        public bool Changed
        {
            get { return (Status & (FittingStatus.Resize | FittingStatus.ConnectorResize)) != 0; }
        }

        /// <summary>True when the result has a complete proposal that can be applied.</summary>
        public bool HasProposal
        {
            get
            {
                if ((Status & FittingStatus.Resize) != 0 && !string.IsNullOrEmpty(NewTypeKey)) return true;
                return (Status & FittingStatus.ConnectorResize) != 0 &&
                       ConnectorTargets != null && ConnectorTargets.Count > 0;
            }
        }

        /// <summary>True when the result can be written to the model.</summary>
        public bool CanApply
        {
            get { return Apply && HasProposal; }
        }

        /// <summary>True when a run containing this item needs the fitting allowance.</summary>
        public bool NeedsAllowance
        {
            get { return (Status & FittingStatus.NoLossData) != 0; }
        }

        // Engine state.
        internal IList<int> ReachedPipes { get; set; }
        internal FittingLossData LossData { get; set; }
    }

    public enum PathItemKind
    {
        Pipe = 0,
        Fitting = 1,
        Allowance = 2
    }

    /// <summary>One line of the pressure loss report of a run.</summary>
    public sealed class PathItem
    {
        public PathItemKind Kind { get; internal set; }
        public string Key { get; internal set; }
        public string Name { get; internal set; }
        public double SizeM { get; internal set; }

        /// <summary>Size of a duct item; null for a pipe item.</summary>
        public DuctSize DuctSize { get; internal set; }

        public double LengthM { get; internal set; }
        public double FlowM3s { get; internal set; }
        public double Velocity { get; internal set; }
        public double LossPa { get; internal set; }

        /// <summary>Where the loss value came from, for fittings and valves.</summary>
        public string Detail { get; internal set; }
    }

    /// <summary>Head loss from the equipment to one end of the run.</summary>
    public sealed class PathResult
    {
        public string TerminalName { get; internal set; }
        public IList<int> PipeNodes { get; internal set; }
        public IList<int> FittingNodes { get; internal set; }

        /// <summary>Pipes, fittings and valves of the run, from the equipment to its end.</summary>
        public IList<PathItem> Items { get; internal set; }

        /// <summary>Pipe friction of the run, Pa.</summary>
        public double PipeLossPa { get; internal set; }

        /// <summary>Loss of the fittings and valves of the run, Pa.</summary>
        public double FittingLossPa { get; internal set; }

        /// <summary>Allowance for items without loss data, Pa.</summary>
        public double AllowancePa { get; internal set; }

        public double TotalHeadLossPa { get; internal set; }

        /// <summary>Total head-loss limit in Pa; zero when the rule set has none.</summary>
        public double LimitPa { get; internal set; }

        public bool HasLimit
        {
            get { return LimitPa > 0.0; }
        }

        public bool Complies { get; internal set; }

        /// <summary>True when an item of the run has no loss data and the allowance applies.</summary>
        public bool HasUnknownFittingLoss { get; internal set; }

        // Engine state: every node from the equipment to the end of the run, in order.
        internal IList<int> NodePath { get; set; }

        // True when no size of the pipes can bring the run within its limit.
        internal bool Unresolvable { get; set; }
    }

    /// <summary>Outcome of sizing one network.</summary>
    public sealed class SizingReport
    {
        public SizingReport()
        {
            Pipes = new List<PipeSizingResult>();
            Fittings = new List<FittingResult>();
            Paths = new List<PathResult>();
            Warnings = new List<string>();
        }

        public string RootName { get; internal set; }

        /// <summary>Flow configured on the root equipment, m3/s.</summary>
        public double RootFlowM3s { get; internal set; }

        public IList<PipeSizingResult> Pipes { get; private set; }

        /// <summary>Fittings and inline accessories (valves) of the run.</summary>
        public IList<FittingResult> Fittings { get; private set; }

        public IList<PathResult> Paths { get; private set; }
        public IList<string> Warnings { get; private set; }

        /// <summary>
        /// Combines the reports of several equipment selections into one. A pipe or fitting
        /// that appears in more than one report keeps the result with the larger design flow.
        /// </summary>
        public static SizingReport Merge(IEnumerable<SizingReport> reports)
        {
            if (reports == null) throw new ArgumentNullException(nameof(reports));

            var merged = new SizingReport();
            var indexByKey = new Dictionary<string, int>(StringComparer.Ordinal);
            var fittingIndexByKey = new Dictionary<string, int>(StringComparer.Ordinal);
            var warnings = new HashSet<string>(StringComparer.Ordinal);
            int duplicates = 0;
            int fittingDuplicates = 0;

            foreach (SizingReport report in reports)
            {
                if (report == null) continue;

                foreach (PipeSizingResult pipe in report.Pipes)
                {
                    string key = pipe.Key ?? ("#" + pipe.NodeIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    int existingIndex;
                    if (indexByKey.TryGetValue(key, out existingIndex))
                    {
                        duplicates++;
                        if (pipe.FlowM3s > merged.Pipes[existingIndex].FlowM3s)
                            merged.Pipes[existingIndex] = pipe;
                    }
                    else
                    {
                        indexByKey.Add(key, merged.Pipes.Count);
                        merged.Pipes.Add(pipe);
                    }
                }

                foreach (FittingResult fitting in report.Fittings)
                {
                    string key = fitting.Key ?? ("#" + fitting.NodeIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    int existingIndex;
                    if (fittingIndexByKey.TryGetValue(key, out existingIndex))
                    {
                        fittingDuplicates++;
                        if (fitting.FlowM3s > merged.Fittings[existingIndex].FlowM3s)
                            merged.Fittings[existingIndex] = fitting;
                    }
                    else
                    {
                        fittingIndexByKey.Add(key, merged.Fittings.Count);
                        merged.Fittings.Add(fitting);
                    }
                }

                foreach (PathResult path in report.Paths)
                    merged.Paths.Add(path);

                foreach (string warning in report.Warnings)
                {
                    if (warnings.Add(warning)) merged.Warnings.Add(warning);
                }
            }

            if (duplicates > 0)
            {
                merged.Warnings.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} pipe(s) are connected to more than one of the selected equipment items; the larger design flow was used.",
                    duplicates));
            }

            if (fittingDuplicates > 0)
            {
                merged.Warnings.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} fitting(s), valve(s) or air terminal(s) are connected to more than one of the selected equipment items; the larger design flow was used.",
                    fittingDuplicates));
            }

            return merged;
        }
    }
}
