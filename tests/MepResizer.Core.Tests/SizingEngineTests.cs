using System.Collections.Generic;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Core.Tests
{
    public sealed class SizingEngineTests
    {
        private static RuleSet Rules(double maxVelocity = 2.0, double? maxGradient = 300.0, bool keepCompliant = false)
        {
            return new RuleSet
            {
                Name = "Test",
                MaxVelocity = maxVelocity,
                MaxGradientPaPerM = maxGradient,
                KeepCompliantSizes = keepCompliant,
                FittingAllowancePercent = 20.0
            };
        }

        /// <summary>Root equipment with one supply connector and a single pipe to an open end.</summary>
        private static GraphBuilder SinglePipe(
            string key,
            double lengthM,
            double nominalMm,
            IList<PipeSize> sizes = null,
            bool resizable = true)
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode pipe = b.Pipe(key, lengthM, nominalMm, resizable: resizable, sizes: sizes);
            b.Connect(b.Root, 0, pipe, 0);
            b.DeadEnd(pipe, 1);
            return b;
        }

        private static double VelocityAt(double flowM3s, double innerM)
        {
            return HydraulicCalculator.Velocity(flowM3s, innerM);
        }

        private static bool Has(PipeSizingResult result, SizingStatus flag)
        {
            return (result.Status & flag) == flag;
        }

        [Test]
        public void PicksTheSmallestSizeThatMeetsVelocityAndGradient()
        {
            // 1 L/s: DN32 (ID 35.1 mm) loses about 499 Pa/m, DN40 (ID 40.9 mm) about 235 Pa/m.
            SizingReport report = SizingEngine.Size(SinglePipe("P1", 10.0, 20.0).Graph, Rules(), 0.001);

            Assert.Equal(1, report.Pipes.Count);
            PipeSizingResult result = report.Pipes[0];
            Assert.Equal(0.040, result.NewNominalM, 1e-9);
            Assert.Equal(0.04094, result.NewInnerM, 1e-9);
            Assert.True(result.HasNewSize, "A size must be selected.");
            Assert.True(result.Changed, "DN20 must be replaced.");
            Assert.True(Has(result, SizingStatus.Ok), "The result must be OK.");
            Assert.False(Has(result, SizingStatus.Unchanged), "The pipe must not be marked unchanged.");
            Assert.False(Has(result, SizingStatus.ExistingSizeApproximate), "DN20 was found in the size table.");
            Assert.Equal(VelocityAt(0.001, result.NewInnerM), result.Velocity, 1e-12);
            Assert.True(result.Velocity <= 2.0, "Velocity limit exceeded.");
            Assert.True(result.GradientPaPerM <= 300.0, "Gradient limit exceeded.");
            Assert.Equal(result.GradientPaPerM * 10.0, result.HeadLossPa, 1e-12);
            Assert.Contains(result.SizeSource, "Built-in");
            Assert.Equal("Pump", report.RootName);
            Assert.Equal(0.001, report.RootFlowM3s, 1e-12);
            Assert.Equal(0.001, result.FlowM3s, 1e-12);
            Assert.Equal(0.020, result.CurrentNominalM, 1e-9);
            Assert.Equal(0.02096, result.CurrentInnerM, 1e-9); // looked up in the built-in table
            Assert.True(result.CurrentVelocity > 2.0, "The existing pipe is too small.");
            Assert.Equal(0, report.Warnings.Count);

            // Every smaller size must break a limit.
            foreach (PipeSize size in StandardPipeSizes.MetricSteelSchedule40())
            {
                if (size.NominalDiameterM >= result.NewNominalM) break;
                bool violates = VelocityAt(0.001, size.InnerDiameterM) > 2.0 ||
                                HydraulicCalculator.HeadLossGradientPaPerM(0.001, size.InnerDiameterM,
                                    WaterProperties.AtTemperature(20.0), FrictionModel.HazenWilliams(120.0)) > 300.0;
                Assert.True(violates, size + " should have been rejected.");
            }
        }

        [Test]
        public void ApplyIsHonouredOnlyForChangedPipes()
        {
            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 20.0).Graph, Rules(), 0.001).Pipes[0];

            Assert.False(result.CanApply, "Nothing is applied until the user ticks the row.");
            result.Apply = true;
            Assert.True(result.CanApply, "A changed, resizable pipe can be applied.");
        }

        [Test]
        public void KeepsACompliantSizeWhenAsked()
        {
            SizingReport report = SizingEngine.Size(SinglePipe("P1", 10.0, 50.0).Graph, Rules(keepCompliant: true), 0.001);
            PipeSizingResult result = report.Pipes[0];

            Assert.True(Has(result, SizingStatus.Ok), "A compliant pipe is OK.");
            Assert.True(Has(result, SizingStatus.Unchanged), "The size must be kept.");
            Assert.False(result.Changed, "Nothing changed.");
            Assert.Equal(0.050, result.NewNominalM, 1e-9);
            Assert.Equal(0.05248, result.NewInnerM, 1e-9);
            Assert.False(result.CanApply, "An unchanged pipe must not be written back.");
            Assert.Contains(result.Notes, "already satisfies");
        }

        [Test]
        public void ResizesACompliantPipeWhenKeepingIsOff()
        {
            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 50.0).Graph, Rules(keepCompliant: false), 0.001).Pipes[0];

            Assert.Equal(0.040, result.NewNominalM, 1e-9);
            Assert.True(result.Changed, "The pipe is reduced to the smallest compliant size.");
            Assert.False(Has(result, SizingStatus.Unchanged), "The pipe must not be marked unchanged.");
        }

        [Test]
        public void KeepsAnOversizedCompliantPipe()
        {
            // 5 L/s in DN100 (ID 102.3 mm): 0.61 m/s, about 54 Pa/m.
            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 100.0).Graph, Rules(2.4, 300.0, true), 0.005).Pipes[0];

            Assert.True(Has(result, SizingStatus.Unchanged), "The size must be kept.");
            Assert.Equal(0.100, result.NewNominalM, 1e-9);
        }

        [Test]
        public void UsesThePipeTypeSizeTable()
        {
            var sizes = new List<PipeSize>
            {
                new PipeSize(0.025, 0.025, 0.033),
                new PipeSize(0.050, 0.050, 0.060),
                new PipeSize(0.080, 0.080, 0.089)
            };

            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 25.0, sizes).Graph, Rules(2.0, null), 0.0009).Pipes[0];

            Assert.Equal(0.025, result.NewNominalM, 1e-9); // 1.83 m/s in a 25 mm bore
            Assert.Equal("Pipe type size table", result.SizeSource);
        }

        [Test]
        public void HonoursSizesExcludedFromSizing()
        {
            var sizes = new List<PipeSize>
            {
                new PipeSize(0.025, 0.025, 0.033) { UsedInSizing = false },
                new PipeSize(0.050, 0.050, 0.060),
                new PipeSize(0.080, 0.080, 0.089)
            };

            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 25.0, sizes).Graph, Rules(2.0, null), 0.0009).Pipes[0];

            Assert.Equal(0.050, result.NewNominalM, 1e-9);
        }

        [Test]
        public void FallsBackToAllSizesWhenEverySizeIsExcluded()
        {
            var sizes = new List<PipeSize>
            {
                new PipeSize(0.025, 0.025, 0.033) { UsedInSizing = false },
                new PipeSize(0.050, 0.050, 0.060) { UsedInSizing = false }
            };

            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 25.0, sizes).Graph, Rules(2.0, null), 0.0009).Pipes[0];

            Assert.Equal(0.025, result.NewNominalM, 1e-9);
        }

        [Test]
        public void UnsortedSizeTablesAreOrdered()
        {
            var sizes = new List<PipeSize>
            {
                new PipeSize(0.080, 0.080, 0.089),
                new PipeSize(0.025, 0.025, 0.033),
                new PipeSize(0.050, 0.050, 0.060)
            };

            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 80.0, sizes).Graph, Rules(2.0, null), 0.0009).Pipes[0];

            Assert.Equal(0.025, result.NewNominalM, 1e-9);
        }

        [Test]
        public void ReportsPipesWithoutASizeTable()
        {
            RuleSet rules = Rules();
            rules.UseFallbackSizeTable = false;

            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 20.0).Graph, rules, 0.001).Pipes[0];

            Assert.True(Has(result, SizingStatus.NoSizeTable), "The pipe has no size table.");
            Assert.False(result.HasNewSize, "No size can be selected.");
            Assert.False(result.CanApply, "Nothing to apply.");
            Assert.Contains(result.Notes, "No size table");
        }

        [Test]
        public void HonoursTheSystemAndPipeTypeFilters()
        {
            RuleSet rules = Rules();
            rules.SystemFilter = "chilled";
            rules.PipeTypeFilter = "steel";

            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode matching = b.Pipe("Matching", 10.0, 20.0, pipeType: "Steel Schedule 40", system: "Chilled Water");
            NetworkNode otherSystem = b.Pipe("OtherSystem", 10.0, 20.0, pipeType: "Steel Schedule 40", system: "Domestic Water");
            NetworkNode otherType = b.Pipe("OtherType", 10.0, 20.0, pipeType: "Copper Type L", system: "Chilled Water");
            b.Connect(b.Root, 0, matching, 0);
            b.Connect(matching, 1, otherSystem, 0);
            b.Connect(otherSystem, 1, otherType, 0);
            b.DeadEnd(otherType, 1);

            SizingReport report = SizingEngine.Size(b.Graph, rules, 0.001);

            Assert.Equal(3, report.Pipes.Count);
            Assert.True(Has(report.Pipes[0], SizingStatus.Ok), "The matching pipe must be sized.");
            Assert.True(Has(report.Pipes[1], SizingStatus.SkippedByFilter), "The system filter must exclude this pipe.");
            Assert.True(Has(report.Pipes[2], SizingStatus.SkippedByFilter), "The pipe type filter must exclude this pipe.");
            Assert.False(report.Pipes[1].HasNewSize, "A filtered pipe must not get a size.");
        }

        [Test]
        public void MinimumVelocityIsMetWhenPossible()
        {
            // 1 L/s: DN20 is too fast (2.9 m/s), DN25 gives 1.79 m/s.
            RuleSet rules = Rules(2.0, null);
            rules.MinVelocity = 1.2;

            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 20.0).Graph, rules, 0.001).Pipes[0];

            Assert.Equal(0.025, result.NewNominalM, 1e-9);
            Assert.True(Has(result, SizingStatus.Ok), "Both limits are met.");
        }

        [Test]
        public void MinimumVelocityYieldsToTheMaximumLimits()
        {
            RuleSet rules = Rules(2.0, null);
            rules.MinVelocity = 2.5; // cannot be met without exceeding the maximum

            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 20.0).Graph, rules, 0.001).Pipes[0];

            Assert.Equal(0.025, result.NewNominalM, 1e-9);
            Assert.True(Has(result, SizingStatus.MinVelocityNotMet), "The minimum velocity cannot be met.");
            Assert.False(Has(result, SizingStatus.Ok), "The result is not fully compliant.");
            Assert.Contains(result.Notes, "minimum velocity");
        }

        [Test]
        public void ReportsWhenNoSizeIsLargeEnough()
        {
            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 100.0).Graph, Rules(2.0, null), 1.0).Pipes[0];

            Assert.True(Has(result, SizingStatus.LimitsExceeded), "Even DN600 is too small for 1 m3/s.");
            Assert.Equal(0.600, result.NewNominalM, 1e-9);
            Assert.True(result.Velocity > 2.0, "The velocity limit is exceeded.");
        }

        [Test]
        public void TotalHeadLossUpsizesTheRun()
        {
            // 5 L/s: DN80 (ID 77.9 mm) is the smallest pipe within 2.4 m/s and 300 Pa/m,
            // but 50 m of it lose about 10.1 kPa.
            RuleSet rules = Rules(2.4, 300.0);
            rules.MaxTotalHeadLossPa = 10000.0;

            SizingReport report = SizingEngine.Size(SinglePipe("P1", 50.0, 50.0).Graph, rules, 0.005);
            PipeSizingResult result = report.Pipes[0];

            Assert.Equal(0.100, result.NewNominalM, 1e-9);
            Assert.True(Has(result, SizingStatus.UpsizedForTotalHeadLoss), "The pipe was increased for the run.");
            Assert.Equal(1, report.Paths.Count);
            Assert.True(report.Paths[0].Complies, "The run must comply.");
            Assert.Equal(10000.0, report.Paths[0].LimitPa, 1e-12);

            // The run has no fitting, so there is nothing to allow for.
            double expected = HydraulicCalculator.HeadLossGradientPaPerM(0.005, result.NewInnerM,
                WaterProperties.AtTemperature(20.0), FrictionModel.HazenWilliams(120.0)) * 50.0;
            Assert.Equal(expected, report.Paths[0].TotalHeadLossPa, 1e-9);
            Assert.Equal(0.0, report.Paths[0].AllowancePa, 1e-12);
            Assert.True(expected < 10000.0, "The expected loss must be within the limit.");
            Assert.Equal(0, report.Warnings.Count);
        }

        [Test]
        public void PathsAreReportedWithoutALimit()
        {
            SizingReport report = SizingEngine.Size(SinglePipe("P1", 10.0, 20.0).Graph, Rules(), 0.001);

            Assert.Equal(1, report.Paths.Count);
            PathResult path = report.Paths[0];
            Assert.False(path.HasLimit, "The rule set has no total head-loss limit.");
            Assert.True(path.Complies, "Without a limit there is nothing to break.");
            Assert.Equal(report.Pipes[0].HeadLossPa, path.PipeLossPa, 1e-9);
            Assert.Equal(1, path.Items.Count);
            Assert.Same(PathItemKind.Pipe, path.Items[0].Kind);
        }

        [Test]
        public void TotalHeadLossUpsizesThePipeThatLosesTheMost()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 30.0, 25.0);
            NetworkNode p2 = b.Pipe("P2", 20.0, 25.0);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, p2, 0);
            b.DeadEnd(p2, 1);

            // Both pipes would be DN40 (about 235 Pa/m): 11.75 kPa in total.
            RuleSet rules = Rules(2.0, 300.0);
            rules.MaxTotalHeadLossPa = 10000.0;

            SizingReport report = SizingEngine.Size(b.Graph, rules, 0.001);

            Assert.Equal(0.050, report.Pipes[0].NewNominalM, 1e-9); // the longer pipe is increased
            Assert.Equal(0.040, report.Pipes[1].NewNominalM, 1e-9);
            Assert.True(report.Paths[0].Complies, "The run must comply.");
            Assert.True(report.Paths[0].TotalHeadLossPa <= 10000.0, "The limit must be respected.");
        }

        [Test]
        public void TotalHeadLossThatCannotBeMetIsReported()
        {
            RuleSet rules = Rules(2.4, 300.0);
            rules.MaxTotalHeadLossPa = 0.1;

            SizingReport report = SizingEngine.Size(SinglePipe("P1", 50.0, 50.0).Graph, rules, 0.005);

            // No size can meet the limit, so the pipe keeps the size the other limits ask for.
            Assert.Equal(0.080, report.Pipes[0].NewNominalM, 1e-9);
            Assert.False(Has(report.Pipes[0], SizingStatus.UpsizedForTotalHeadLoss), "Nothing was increased in vain.");
            Assert.Equal(1, report.Paths.Count);
            Assert.False(report.Paths[0].Complies, "The run cannot comply.");
            bool warned = false;
            foreach (string warning in report.Warnings)
            {
                if (warning.IndexOf("cannot be met", System.StringComparison.OrdinalIgnoreCase) >= 0) warned = true;
            }

            Assert.True(warned, "An unresolvable run must be reported.");
        }

        [Test]
        public void FittingAllowanceCoversItemsWithoutLossData()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 5.0, 50.0);
            NetworkNode item = b.Fitting("V1", family: "Custom Widget", sizeMm: 50.0);
            NetworkNode p2 = b.Pipe("P2", 5.0, 50.0);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, item, 0);
            b.Connect(item, 1, p2, 0);
            b.DeadEnd(p2, 1);

            RuleSet rules = Rules(keepCompliant: true);
            rules.MaxTotalHeadLossPa = 1.0e9;
            rules.FittingAllowancePercent = 35.0;

            SizingReport report = SizingEngine.Size(b.Graph, rules, 0.001);
            PathResult path = report.Paths[0];

            double pipes = report.Pipes[0].HeadLossPa + report.Pipes[1].HeadLossPa;
            Assert.Equal(1, report.Fittings.Count);
            Assert.True((report.Fittings[0].Status & FittingStatus.NoLossData) != 0, "The item has no loss data.");
            Assert.Equal(0.0, path.FittingLossPa, 1e-12);
            Assert.True(path.HasUnknownFittingLoss, "The allowance applies to this run.");
            Assert.Equal(pipes * 0.35, path.AllowancePa, 1e-9);
            Assert.Equal(pipes * 1.35, path.TotalHeadLossPa, 1e-9);
            Assert.Equal(4, path.Items.Count);
            Assert.Same(PathItemKind.Pipe, path.Items[0].Kind);
            Assert.Same(PathItemKind.Fitting, path.Items[1].Kind);
            Assert.Same(PathItemKind.Allowance, path.Items[3].Kind);
        }

        [Test]
        public void LoopPipesCanBeLeftAlone()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            b.AddRootPort(PortDirection.In);
            NetworkNode p1 = b.Pipe("P1", 10.0, 20.0);
            NetworkNode teeA = b.Fitting("Tee A", 3);
            NetworkNode p2 = b.Pipe("P2", 10.0, 20.0);
            NetworkNode teeB = b.Fitting("Tee B", 3);
            NetworkNode p3 = b.Pipe("P3", 10.0, 20.0);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, teeA, 0);
            b.Connect(teeA, 1, p2, 0);
            b.Connect(p2, 1, teeB, 0);
            b.Connect(teeB, 1, p3, 0);
            b.Connect(p3, 1, b.Root, 1);

            RuleSet rules = Rules();
            rules.Loops = LoopPolicy.Skip;
            SizingReport skipped = SizingEngine.Size(b.Graph, rules, 0.001);

            foreach (PipeSizingResult result in skipped.Pipes)
            {
                Assert.True(Has(result, SizingStatus.LoopSkipped), result.PipeName + " must be left alone.");
                Assert.False(result.HasNewSize, result.PipeName + " must not get a size.");
            }

            rules.Loops = LoopPolicy.SizeForFullFlow;
            SizingReport sized = SizingEngine.Size(b.Graph, rules, 0.001);

            foreach (PipeSizingResult result in sized.Pipes)
            {
                Assert.True(Has(result, SizingStatus.Ok), result.PipeName + " must be sized.");
                Assert.Same(FlowBasis.LoopConservative, result.FlowBasis);
                Assert.Equal(0.040, result.NewNominalM, 1e-9);
            }
        }

        [Test]
        public void NonResizablePipesAreReportedOnly()
        {
            GraphBuilder b = SinglePipe("Flex", 2.0, 20.0, resizable: false);
            PipeSizingResult result = SizingEngine.Size(b.Graph, Rules(), 0.001).Pipes[0];
            result.Apply = true;

            Assert.True(result.HasNewSize, "A recommendation is still made.");
            Assert.True(Has(result, SizingStatus.NotResizable), "The pipe cannot be resized.");
            Assert.False(result.CanApply, "The recommendation must not be applied.");
        }

        [Test]
        public void PipesWithoutFlowAreLeftAlone()
        {
            SizingReport report = SizingEngine.Size(SinglePipe("P1", 10.0, 20.0).Graph, Rules(), 0.0);
            PipeSizingResult result = report.Pipes[0];

            Assert.True(Has(result, SizingStatus.NoFlow), "The pipe carries no flow.");
            Assert.False(result.HasNewSize, "No size is selected.");
        }

        [Test]
        public void ExistingInnerDiameterIsApproximatedWhenUnknown()
        {
            // A pipe type table that does not contain the existing size: the nominal is used.
            var sizes = new List<PipeSize>
            {
                new PipeSize(0.050, 0.050, 0.060),
                new PipeSize(0.080, 0.080, 0.089)
            };

            PipeSizingResult result = SizingEngine.Size(SinglePipe("P1", 10.0, 40.0, sizes).Graph, Rules(2.0, null, true), 0.001).Pipes[0];

            Assert.True(Has(result, SizingStatus.ExistingSizeApproximate), "The inner diameter was approximated.");
            Assert.Equal(0.040, result.CurrentInnerM, 1e-9);
            Assert.Equal(0.040, result.NewNominalM, 1e-9); // kept, because it appears to comply
            Assert.True(Has(result, SizingStatus.Unchanged), "The size must be kept.");
            Assert.False(result.Changed, "Nothing changed.");
        }

        [Test]
        public void PipesAreMatchedBackToTheModelByKey()
        {
            GraphBuilder b = SinglePipe("123456", 10.0, 20.0);
            b.Graph.Nodes[1].Name = "Pipe 1";
            PipeSizingResult result = SizingEngine.Size(b.Graph, Rules(), 0.001).Pipes[0];

            Assert.Equal("123456", result.Key);
            Assert.Equal("Pipe 1", result.PipeName);
            Assert.Equal(1, result.NodeIndex);
        }

        [Test]
        public void MergeKeepsTheLargerFlowOfSharedPipes()
        {
            SizingReport first = SizingEngine.Size(SinglePipe("Shared", 10.0, 20.0).Graph, Rules(), 0.001);
            SizingReport second = SizingEngine.Size(SinglePipe("Shared", 10.0, 20.0).Graph, Rules(), 0.005);
            second.Pipes.Add(SizingEngine.Size(SinglePipe("Other", 10.0, 20.0).Graph, Rules(), 0.0005).Pipes[0]);

            SizingReport merged = SizingReport.Merge(new[] { first, second });

            Assert.Equal(2, merged.Pipes.Count);
            Assert.Equal(0.005, merged.Pipes[0].FlowM3s, 1e-12);
            Assert.Equal(0.080, merged.Pipes[0].NewNominalM, 1e-9); // 5 L/s needs DN80
            Assert.Equal("Other", merged.Pipes[1].Key);
            Assert.True(merged.Warnings.Count >= 1, "A duplicate pipe must be reported.");
        }

        [Test]
        public void SizeRejectsMissingArguments()
        {
            Assert.Throws<System.ArgumentNullException>(() => SizingEngine.Size(null, Rules(), 0.001));
            Assert.Throws<System.ArgumentNullException>(() => SizingEngine.Size(SinglePipe("P1", 10.0, 20.0).Graph, null, 0.001));
        }
    }
}
