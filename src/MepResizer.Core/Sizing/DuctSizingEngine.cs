using System;
using System.Collections.Generic;
using System.Globalization;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;

namespace MepResizer.Core.Sizing
{
    /// <summary>
    /// Selects a size for every duct of a network from the design flows and the duct rules
    /// of a rule set, works out which fittings, dampers and air terminals must change with
    /// the ducts, and calculates the pressure loss of every item along each run.
    ///
    /// The flow in every duct is worked out exactly as for pipes: the run is followed from
    /// the equipment and each duct takes the flow of what lies beyond it. Only the choice
    /// of size differs:
    ///   * constant velocity picks the smallest size whose air speed is at or below the
    ///     target velocity;
    ///   * equal friction picks the smallest size whose pressure loss per metre is at or
    ///     below the target.
    /// A round duct takes one diameter from the duct size table. A rectangular (or oval)
    /// duct is built from two side lengths of the table: the smallest size with the
    /// requested aspect ratio is taken, and when the table has no such size that meets the
    /// target, the nearest flatter size is used.
    /// </summary>
    public static class DuctSizingEngine
    {
        private const double Tolerance = 1e-9;

        /// <summary>Aspect ratios closer than this fraction are taken to be the requested ratio.</summary>
        private const double RatioTolerance = 0.005;

        public static SizingReport Size(NetworkGraph graph, RuleSet rules, double rootFlowM3s)
        {
            return Size(graph, rules, rootFlowM3s, null);
        }

        /// <summary>
        /// Sizes a duct network. <paramref name="typeProvider"/> finds the type a fitting,
        /// damper or air terminal must switch to when its size changes; without one, such
        /// items are only reported.
        /// </summary>
        public static SizingReport Size(
            NetworkGraph graph,
            RuleSet rules,
            double rootFlowM3s,
            IDuctFittingTypeProvider typeProvider)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (rules == null) throw new ArgumentNullException(nameof(rules));

            DuctRules ductRules = rules.Ducts ?? new DuctRules();
            IList<string> problems = ductRules.Validate();
            if (problems.Count > 0)
                throw new ArgumentException("The duct rules are not usable: " + string.Join(" ", problems), nameof(rules));

            FlowSolution solution = NetworkFlowSolver.Solve(graph, rootFlowM3s);
            AirProperties air = ductRules.GetAir();

            var report = new SizingReport
            {
                RootName = graph.Root.Name,
                RootFlowM3s = Math.Abs(rootFlowM3s)
            };

            foreach (string warning in solution.Warnings)
                report.Warnings.Add(ForDucts(warning));

            var results = new Dictionary<int, PipeSizingResult>();

            foreach (NetworkNode node in graph.Nodes)
            {
                if (node.Kind != NodeKind.Pipe) continue;

                PipeSizingResult result = CreateResult(graph, node);
                results[node.Index] = result;
                report.Pipes.Add(result);

                PipeFlow ductFlow;
                if (solution.PipeFlows.TryGetValue(node.Index, out ductFlow) && ductFlow != null)
                {
                    result.FlowM3s = ductFlow.FlowM3s;
                    result.FlowBasis = ductFlow.Basis;
                }

                // State of the duct as it is today, for comparison and for the pressure
                // loss of ducts that are left alone.
                if (node.CurrentDuctSize != null && result.FlowM3s > 0.0)
                {
                    result.CurrentVelocity = DuctCalculator.Velocity(result.FlowM3s, node.CurrentDuctSize);
                    result.CurrentGradientPaPerM = DuctCalculator.GradientPaPerM(
                        result.FlowM3s, node.CurrentDuctSize, air, ductRules.RoughnessMm);
                    result.CurrentHeadLossPa = result.CurrentGradientPaPerM * result.LengthM;
                }

                if (!Matches(node.SystemName, rules))
                {
                    result.Status = SizingStatus.SkippedByFilter;
                    result.Notes = "Excluded by the rule set filters.";
                    continue;
                }

                if (ductFlow == null || ductFlow.FlowM3s <= 0.0)
                {
                    result.Status = SizingStatus.NoFlow;
                    result.Notes = "The duct carries no flow.";
                    continue;
                }

                if (ductFlow.Basis == FlowBasis.LoopConservative && rules.Loops == LoopPolicy.Skip)
                {
                    result.Status = SizingStatus.LoopSkipped;
                    result.Notes = "The duct is on a loop and the rule set leaves loops unchanged.";
                    continue;
                }

                if (node.DuctSizes == null || node.DuctSizes.Count == 0)
                {
                    result.Status = SizingStatus.NoSizeTable;
                    result.Notes = "No duct size table is available for this duct type.";
                    continue;
                }

                result.SizeSource = node.DuctSizes.Source;
                SelectSize(result, node, node.DuctSizes, ductRules, air);

                if (!node.IsResizable)
                    result.Status |= SizingStatus.NotResizable;
            }

            // Fittings, dampers and air terminals.
            var fittings = new List<FittingResult>();
            var fittingByNode = new Dictionary<int, FittingResult>();
            List<int>[] adjacency = BuildAdjacency(graph);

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
                    IsAirTerminal = node.IsAirTerminal,
                    HasCurrentSize = node.CurrentDuctSize != null,
                    CurrentDuctSize = node.CurrentDuctSize,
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
                EvaluateFitting(graph, rules, air, typeProvider, adjacency, results, fitting);

            // Pressure loss from the equipment to every end of the run.
            RunPaths.Build(graph, 0.0, solution, report);

            foreach (PathResult path in report.Paths)
            {
                RunPaths.UpdateTotals(path, results, fittingByNode, rules);
                RunPaths.BuildItems(path, results, fittingByNode, rules);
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
                HasCurrentSize = node.CurrentDuctSize != null,
                CurrentDuctSize = node.CurrentDuctSize,
                FlowBasis = FlowBasis.None,
                Notes = string.Empty
            };
        }

        /// <summary>True when the rule set's system filter lets this duct through.</summary>
        private static bool Matches(string systemName, RuleSet rules)
        {
            if (string.IsNullOrWhiteSpace(rules.SystemFilter)) return true;
            return systemName != null &&
                   systemName.IndexOf(rules.SystemFilter.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ---- size selection ----------------------------------------------------------------

        private static void SelectSize(
            PipeSizingResult result,
            NetworkNode node,
            DuctSizeCatalog catalog,
            DuctRules ductRules,
            AirProperties air)
        {
            double flow = result.FlowM3s;
            DuctSize current = node.CurrentDuctSize;

            // Leave the duct alone when its current size already meets the target.
            if (ductRules.KeepCompliantSizes && current != null && Meets(flow, current, ductRules, air))
            {
                ApplySize(result, current, flow, air, ductRules.RoughnessMm);
                result.Status |= SizingStatus.Ok | SizingStatus.Unchanged;
                result.Notes = "The current size already meets the target.";
                return;
            }

            if (catalog.Shape == DuctShape.Round)
            {
                SelectRound(result, catalog, ductRules, air, flow);
                return;
            }

            SelectRectangular(result, current, catalog, ductRules, air, flow);
        }

        private static void SelectRound(
            PipeSizingResult result,
            DuctSizeCatalog catalog,
            DuctRules ductRules,
            AirProperties air,
            double flow)
        {
            IList<DuctCatalogEntry> entries = Usable(catalog);
            DuctCatalogEntry chosen = null;

            foreach (DuctCatalogEntry entry in entries)
            {
                if (!Meets(flow, DuctSize.Round(entry.SizeM), ductRules, air)) continue;
                chosen = entry;
                break;
            }

            if (chosen != null)
            {
                ApplySize(result, DuctSize.Round(chosen.SizeM), flow, air, ductRules.RoughnessMm);
                result.Status |= SizingStatus.Ok;
                result.Notes = string.Empty;
                return;
            }

            DuctCatalogEntry largest = entries[entries.Count - 1];
            ApplySize(result, DuctSize.Round(largest.SizeM), flow, air, ductRules.RoughnessMm);
            result.Status |= SizingStatus.LimitsExceeded;
            result.Notes = "Even the largest available diameter exceeds the target.";
        }

        /// <summary>
        /// Picks the size of a rectangular or oval duct built from two side lengths of the
        /// table. Among the sizes that meet the target, the smallest one with the requested
        /// aspect ratio wins; failing that, the nearest flatter one (the smallest ratio
        /// above the requested one); failing that, the nearest less flat one.
        /// </summary>
        private static void SelectRectangular(
            PipeSizingResult result,
            DuctSize current,
            DuctSizeCatalog catalog,
            DuctRules ductRules,
            AirProperties air,
            double flow)
        {
            IList<DuctCatalogEntry> sides = Usable(catalog);
            int wanted = ductRules.MaxAspectRatio;
            double exactTolerance = wanted * RatioTolerance;

            DuctSize exact = null;
            DuctSize flatter = null;
            double flatterRatio = 0.0;
            DuctSize steeper = null;
            double steeperRatio = 0.0;
            DuctSize largest = null;

            for (int i = 0; i < sides.Count; i++)
            {
                double longer = sides[i].SizeM;

                for (int j = 0; j <= i; j++)
                {
                    double shorter = sides[j].SizeM;
                    DuctSize size = catalog.Shape == DuctShape.Oval
                        ? DuctSize.Oval(longer, shorter)
                        : DuctSize.Rectangular(longer, shorter);

                    double area = size.AreaM2;
                    if (largest == null || area > largest.AreaM2 * (1.0 + Tolerance)) largest = size;

                    if (!Meets(flow, size, ductRules, air)) continue;

                    double ratio = longer / shorter;

                    if (Math.Abs(ratio - wanted) <= exactTolerance)
                    {
                        if (exact == null || area < exact.AreaM2 * (1.0 - Tolerance)) exact = size;
                    }
                    else if (ratio > wanted)
                    {
                        if (flatter == null ||
                            ratio < flatterRatio * (1.0 - Tolerance) ||
                            (Math.Abs(ratio - flatterRatio) <= flatterRatio * Tolerance && area < flatter.AreaM2 * (1.0 - Tolerance)))
                        {
                            flatter = size;
                            flatterRatio = ratio;
                        }
                    }
                    else
                    {
                        if (steeper == null ||
                            ratio > steeperRatio * (1.0 + Tolerance) ||
                            (Math.Abs(ratio - steeperRatio) <= steeperRatio * Tolerance && area < steeper.AreaM2 * (1.0 - Tolerance)))
                        {
                            steeper = size;
                            steeperRatio = ratio;
                        }
                    }
                }
            }

            DuctSize chosen;
            SizingStatus status;
            string note;

            if (exact != null)
            {
                chosen = exact;
                status = SizingStatus.Ok;
                note = string.Empty;
            }
            else if (flatter != null)
            {
                chosen = flatter;
                status = SizingStatus.Ok | SizingStatus.AspectRatioAdjusted;
                note = string.Format(CultureInfo.InvariantCulture,
                    "The duct size table has no {0}:1 size that meets the target for this duct; " +
                    "the nearest flatter size {1} ({2:0.##}:1) was used.", wanted, flatter, flatterRatio);
            }
            else if (steeper != null)
            {
                chosen = steeper;
                status = SizingStatus.Ok | SizingStatus.AspectRatioAdjusted;
                note = string.Format(CultureInfo.InvariantCulture,
                    "The duct size table has no {0}:1 size that meets the target for this duct and no flatter one; " +
                    "the nearest size {1} ({2:0.##}:1) was used.", wanted, steeper, steeperRatio);
            }
            else
            {
                chosen = largest;
                status = SizingStatus.LimitsExceeded;
                note = "Even the largest available size exceeds the target.";
            }

            // Keep the duct the way round it is now: width is the horizontal side.
            bool widthIsLongSide = current == null || current.WidthM >= current.HeightM;
            ApplySize(result, chosen.Oriented(widthIsLongSide), flow, air, ductRules.RoughnessMm);
            result.Status |= status;
            result.Notes = note;
        }

        /// <summary>True when the size brings the air speed or the friction to the target.</summary>
        private static bool Meets(double flow, DuctSize size, DuctRules ductRules, AirProperties air)
        {
            if (ductRules.Method == DuctSizingMethod.ConstantVelocity)
                return DuctCalculator.Velocity(flow, size) <= ductRules.TargetVelocityMps * (1.0 + Tolerance);

            return DuctCalculator.GradientPaPerM(flow, size, air, ductRules.RoughnessMm) <=
                   ductRules.TargetFrictionPaPerM * (1.0 + Tolerance);
        }

        private static void ApplySize(PipeSizingResult result, DuctSize size, double flow, AirProperties air, double roughnessMm)
        {
            result.HasNewSize = true;
            result.NewDuctSize = size;
            result.Velocity = DuctCalculator.Velocity(flow, size);
            result.GradientPaPerM = DuctCalculator.GradientPaPerM(flow, size, air, roughnessMm);
            result.HeadLossPa = result.GradientPaPerM * result.LengthM;
        }

        /// <summary>
        /// The entries of the table that may be used for sizing. When none is marked for
        /// sizing, all of them are offered.
        /// </summary>
        private static IList<DuctCatalogEntry> Usable(DuctSizeCatalog catalog)
        {
            var usable = new List<DuctCatalogEntry>();
            foreach (DuctCatalogEntry entry in catalog.Entries)
            {
                if (entry.UsedInSizing) usable.Add(entry);
            }

            if (usable.Count > 0) return usable;
            return catalog.Entries;
        }

        // ---- fittings, dampers and air terminals ---------------------------------------------

        private static List<int>[] BuildAdjacency(NetworkGraph graph)
        {
            int count = graph.Nodes.Count;
            var adjacency = new List<int>[count];
            for (int i = 0; i < count; i++) adjacency[i] = new List<int>();

            foreach (NetworkEdge edge in graph.Edges)
            {
                adjacency[edge.NodeA].Add(edge.NodeB);
                adjacency[edge.NodeB].Add(edge.NodeA);
            }

            return adjacency;
        }

        /// <summary>
        /// Works out which ducts an item sits between, the size it must have to match them,
        /// the type it switches to and its pressure loss.
        /// </summary>
        private static void EvaluateFitting(
            NetworkGraph graph,
            RuleSet rules,
            AirProperties air,
            IDuctFittingTypeProvider typeProvider,
            List<int>[] adjacency,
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
            fitting.TargetDuctSize = null;
            fitting.LossData = node.Loss;
            fitting.ReachedPipes.Clear();
            fitting.PipeKeys.Clear();

            // Ducts reached through a chain of fittings (damper - transition - duct).
            var seen = new HashSet<int>();
            seen.Add(node.Index);
            var queue = new Queue<int>();
            queue.Enqueue(node.Index);

            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                foreach (int neighbour in adjacency[current])
                {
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

            // The duct with the largest flow sets the flow of the item.
            PipeSizingResult reference = null;
            foreach (int index in fitting.ReachedPipes)
            {
                PipeSizingResult result = results[index];
                if (result.FlowM3s > 0.0 && (reference == null || result.FlowM3s > reference.FlowM3s))
                    reference = result;
            }

            fitting.FlowM3s = reference != null ? reference.FlowM3s : 0.0;
            if (reference != null) fitting.SystemName = reference.SystemName;

            // The size the item must have: the common size of the ducts it connects.
            DuctSize target = null;
            bool mixed = false;
            bool unknown = false;

            foreach (int index in fitting.ReachedPipes)
            {
                PipeSizingResult result = results[index];
                DuctSize size = result.HasNewSize && result.NewDuctSize != null ? result.NewDuctSize : result.CurrentDuctSize;
                if (size == null)
                {
                    unknown = true;
                    continue;
                }

                if (target == null) target = size;
                else if (!target.IsSameSize(size)) mixed = true;
            }

            if (fitting.ReachedPipes.Count == 0)
            {
                fitting.Status |= FittingStatus.NoPipes;
                fitting.Notes = "No duct is connected to this item.";
            }
            else if (unknown)
            {
                fitting.Status |= FittingStatus.SizeUnknown;
                fitting.Notes = "The size of a connected duct is not known.";
            }
            else if (mixed)
            {
                fitting.Status |= FittingStatus.DifferentSizes;
                fitting.Notes = "The ducts on either side have different sizes; the item is left unchanged. " +
                                "Check that it is a transition or reducing fitting for these sizes.";
            }
            else if (fitting.CurrentDuctSize != null && fitting.CurrentDuctSize.IsSameSize(target))
            {
                fitting.Status |= FittingStatus.Ok;
            }
            else
            {
                FittingTypeProposal proposal = typeProvider != null ? typeProvider.ProposeDuct(node, target) : null;
                if (proposal != null && !string.IsNullOrEmpty(proposal.TypeKey))
                {
                    fitting.HasTargetSize = true;
                    fitting.TargetDuctSize = target;
                    fitting.Status |= FittingStatus.Resize;
                    fitting.NewTypeKey = proposal.TypeKey;
                    fitting.NewTypeName = proposal.TypeName;
                    if (proposal.Loss != null) fitting.LossData = proposal.Loss;
                    if (!proposal.SizeVerified)
                        fitting.Notes = "The size of the type could not be read from the model; " +
                                        "it is checked when the change is applied.";
                }
                else if (fitting.CurrentDuctSize == null)
                {
                    fitting.Status |= FittingStatus.SizeUnknown;
                    fitting.Notes = typeProvider == null
                        ? "The size of the item could not be read from its connectors; it needs a type of the new size."
                        : "The size of the item could not be read from its connectors and the family has no type for the new size.";
                }
                else
                {
                    fitting.Status |= FittingStatus.NoMatchingType;
                    fitting.Notes = typeProvider == null
                        ? "The item needs a type of the new size."
                        : "The family has no type for the new size.";
                }
            }

            // The loss is calculated for the air speed in the size the item will have.
            DuctSize lossSize = target;
            if (lossSize == null && reference != null)
                lossSize = reference.HasNewSize && reference.NewDuctSize != null ? reference.NewDuctSize : reference.CurrentDuctSize;

            UpdateFittingLoss(node, rules, air, fitting, lossSize);
        }

        private static void UpdateFittingLoss(
            NetworkNode node,
            RuleSet rules,
            AirProperties air,
            FittingResult fitting,
            DuctSize size)
        {
            fitting.Status &= ~(FittingStatus.NoFlow | FittingStatus.NoLossData | FittingStatus.LossFromFamily |
                                FittingStatus.LossFromTypical | FittingStatus.LossMethodNotEvaluated);

            FittingLossData typical = rules.UseTypicalFittingLosses
                ? TypicalFittingLosses.Suggest(node.FamilyName, node.Name)
                : null;

            double velocity = DuctCalculator.Velocity(fitting.FlowM3s, size);
            FittingLoss loss = FittingLossCalculator.CalculateAtVelocity(
                fitting.LossData, typical, fitting.FlowM3s, velocity, air.DensityKgPerM3);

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

        /// <summary>The flow solver speaks of pipes; the duct report speaks of ducts.</summary>
        private static string ForDucts(string warning)
        {
            if (string.IsNullOrEmpty(warning)) return warning;
            return warning.Replace("pipe(s)", "duct(s)").Replace("no pipe carries", "no duct carries");
        }
    }
}
