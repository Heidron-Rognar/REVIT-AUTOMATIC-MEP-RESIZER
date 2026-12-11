using System;
using System.Collections.Generic;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Core.Tests
{
    public sealed class DuctSizingTests
    {
        private static readonly AirProperties Air = AirProperties.Standard;

        private static RuleSet Rules(
            DuctSizingMethod method = DuctSizingMethod.EqualFriction,
            double velocity = 5.0,
            double friction = 1.0,
            int ratio = 2)
        {
            return new RuleSet
            {
                Name = "Test",
                FittingAllowancePercent = 20.0,
                Ducts = new DuctRules
                {
                    Method = method,
                    TargetVelocityMps = velocity,
                    TargetFrictionPaPerM = friction,
                    MaxAspectRatio = ratio
                }
            };
        }

        /// <summary>Proposes a type for every requested size.</summary>
        private sealed class FakeDuctTypes : IDuctFittingTypeProvider
        {
            private readonly FittingLossData _loss;

            public FakeDuctTypes(FittingLossData loss = null)
            {
                _loss = loss;
            }

            public List<DuctSize> Requests { get; } = new List<DuctSize>();

            public FittingTypeProposal ProposeDuct(NetworkNode node, DuctSize targetSize)
            {
                Requests.Add(targetSize);
                return new FittingTypeProposal
                {
                    TypeKey = "T" + targetSize,
                    TypeName = targetSize.ToString(),
                    Loss = _loss
                };
            }
        }

        /// <summary>Air handling unit with one supply connector and a single duct to an open end.</summary>
        private static GraphBuilder SingleDuct(
            string key,
            double lengthM,
            DuctSize current,
            DuctSizeCatalog catalog,
            bool resizable = true)
        {
            var b = new GraphBuilder("AHU");
            b.AddRootPort(PortDirection.Out);
            NetworkNode duct = b.Duct(key, lengthM, current, catalog, resizable: resizable);
            b.Connect(b.Root, 0, duct, 0);
            b.DeadEnd(duct, 1);
            return b;
        }

        private static bool Has(PipeSizingResult result, SizingStatus flag)
        {
            return (result.Status & flag) == flag;
        }

        private static bool Has(FittingResult result, FittingStatus flag)
        {
            return (result.Status & flag) == flag;
        }

        private static double Gradient(double flowM3s, DuctSize size)
        {
            return DuctCalculator.GradientPaPerM(flowM3s, size, Air, DuctCalculator.GalvanizedSteelRoughnessMm);
        }

        // ---- round ducts ---------------------------------------------------------------------

        [Test]
        public void RoundDuctAtConstantVelocityTakesTheSmallestDiameterUnderTheTarget()
        {
            // 500 L/s at 5 m/s needs 0.1 m2: a 356.8 mm duct. 355 mm is 5.05 m/s, 400 mm is 3.98 m/s.
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Round(0.3), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            Assert.Equal(1, report.Pipes.Count);
            PipeSizingResult result = report.Pipes[0];
            Assert.NotNull(result.NewDuctSize);
            Assert.Same(DuctShape.Round, result.NewDuctSize.Shape);
            Assert.Equal(0.4, result.NewDuctSize.DiameterM, 1e-12);
            Assert.True(result.IsDuct);
            Assert.True(result.HasNewSize);
            Assert.True(result.Changed, "300 mm must be replaced by 400 mm.");
            Assert.True(Has(result, SizingStatus.Ok));
            Assert.False(Has(result, SizingStatus.AspectRatioAdjusted), "A round duct has no aspect ratio to adjust.");
            Assert.Equal(0.5 / (Math.PI * 0.16 / 4.0), result.Velocity, 1e-12);
            Assert.True(result.Velocity <= 5.0, "The target velocity must not be exceeded.");
            Assert.Equal(result.GradientPaPerM * 10.0, result.HeadLossPa, 1e-12);
            Assert.Equal("Duct size table", result.SizeSource);

            // Every smaller diameter must be too fast.
            foreach (double diameter in new[] { 0.25, 0.3, 0.355 })
                Assert.True(DuctCalculator.Velocity(0.5, DuctSize.Round(diameter)) > 5.0, diameter + " m/s is too fast.");

            // The duct as it is today, for comparison.
            Assert.Equal(0.3, result.CurrentDuctSize.DiameterM, 1e-12);
            Assert.Equal(0.5 / (Math.PI * 0.09 / 4.0), result.CurrentVelocity, 1e-12);
            Assert.Equal(Gradient(0.5, DuctSize.Round(0.3)), result.CurrentGradientPaPerM, 1e-12);
            Assert.Equal(0, report.Warnings.Count);
        }

        [Test]
        public void RoundDuctAtEqualFrictionTakesTheSmallestDiameterUnderTheTarget()
        {
            // 500 L/s: 300 mm loses 1.86 Pa/m, 355 mm loses 0.81 Pa/m.
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Round(0.3), catalog).Graph, Rules(), 0.5);

            PipeSizingResult result = report.Pipes[0];
            Assert.Equal(0.355, result.NewDuctSize.DiameterM, 1e-12);
            Assert.True(Has(result, SizingStatus.Ok));
            Assert.True(result.GradientPaPerM <= 1.0, "The target friction must not be exceeded.");
            Assert.Equal(0.8106, result.GradientPaPerM, 1e-3);

            foreach (double diameter in new[] { 0.25, 0.3 })
                Assert.True(Gradient(0.5, DuctSize.Round(diameter)) > 1.0, diameter + " m loses too much.");
        }

        [Test]
        public void TheLargestSizeIsUsedWhenNothingMeetsTheTarget()
        {
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(100.0, 150.0, 200.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Round(0.1), catalog).Graph, Rules(), 0.5);

            PipeSizingResult result = report.Pipes[0];
            Assert.Equal(0.2, result.NewDuctSize.DiameterM, 1e-12);
            Assert.True(Has(result, SizingStatus.LimitsExceeded));
            Assert.Contains(result.Notes, "largest");
        }

        [Test]
        public void ADuctAlreadyAtTheSelectedSizeIsUnchanged()
        {
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Round(0.4), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            PipeSizingResult result = report.Pipes[0];
            Assert.True(Has(result, SizingStatus.Ok));
            Assert.False(Has(result, SizingStatus.Unchanged), "Nothing was kept: the size simply came out the same.");
            Assert.False(result.Changed, "The duct already has the size.");
            Assert.Equal(0.4, result.NewDuctSize.DiameterM, 1e-12);

            result.Apply = true;
            Assert.False(result.CanApply, "An unchanged duct must not be written back.");
        }

        [Test]
        public void KeepCompliantSizesLeavesADuctThatMeetsTheTargetAlone()
        {
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0, 500.0);
            GraphBuilder b = SingleDuct("D1", 10.0, DuctSize.Round(0.5), catalog);

            RuleSet keep = Rules(DuctSizingMethod.ConstantVelocity);
            keep.Ducts.KeepCompliantSizes = true;
            PipeSizingResult kept = DuctSizingEngine.Size(b.Graph, keep, 0.5).Pipes[0];

            Assert.True(Has(kept, SizingStatus.Ok));
            Assert.True(Has(kept, SizingStatus.Unchanged));
            Assert.False(kept.Changed);
            Assert.Equal(0.5, kept.NewDuctSize.DiameterM, 1e-12);
            Assert.Contains(kept.Notes, "already meets");

            // By default both methods bring every duct to the target.
            PipeSizingResult sized = DuctSizingEngine.Size(b.Graph, Rules(DuctSizingMethod.ConstantVelocity), 0.5).Pipes[0];
            Assert.False(Has(sized, SizingStatus.Unchanged));
            Assert.True(sized.Changed);
            Assert.Equal(0.4, sized.NewDuctSize.DiameterM, 1e-12);
        }

        [Test]
        public void SizesExcludedFromSizingAreNotUsed()
        {
            var catalog = new DuctSizeCatalog(DuctShape.Round, "Duct size table");
            catalog.Add(0.25, true);
            catalog.Add(0.3, false);
            catalog.Add(0.355, true);

            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Round(0.25), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            Assert.Equal(0.355, report.Pipes[0].NewDuctSize.DiameterM, 1e-12);
        }

        [Test]
        public void WithoutASizeTableTheDuctIsReported()
        {
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Round(0.3), null).Graph, Rules(), 0.5);

            PipeSizingResult result = report.Pipes[0];
            Assert.True(Has(result, SizingStatus.NoSizeTable));
            Assert.False(result.HasNewSize);
            Assert.False(result.Changed);
            Assert.Contains(result.Notes, "size table");
        }

        [Test]
        public void FiltersNoFlowAndFlexDuctsAreReported()
        {
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0);

            RuleSet filtered = Rules();
            filtered.SystemFilter = "Return";
            PipeSizingResult skipped = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Round(0.3), catalog).Graph, filtered, 0.5).Pipes[0];
            Assert.True(Has(skipped, SizingStatus.SkippedByFilter));
            Assert.False(skipped.HasNewSize);

            PipeSizingResult noFlow = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Round(0.3), catalog).Graph, Rules(), 0.0).Pipes[0];
            Assert.True(Has(noFlow, SizingStatus.NoFlow));
            Assert.False(noFlow.HasNewSize);

            PipeSizingResult flex = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Round(0.3), catalog, resizable: false).Graph, Rules(), 0.5).Pipes[0];
            Assert.True(Has(flex, SizingStatus.Ok));
            Assert.True(Has(flex, SizingStatus.NotResizable), "A flex duct is sized but not changed.");
            Assert.True(flex.Changed);
            flex.Apply = true;
            Assert.False(flex.CanApply, "A flex duct must not be written back.");
        }

        [Test]
        public void InvalidDuctRulesAreRejected()
        {
            GraphBuilder b = SingleDuct("D1", 10.0, DuctSize.Round(0.3), GraphBuilder.RoundSizes(300.0));
            RuleSet rules = Rules();
            rules.Ducts.MaxAspectRatio = 5;

            Assert.Throws<ArgumentException>(() => DuctSizingEngine.Size(b.Graph, rules, 0.5));
            Assert.Throws<ArgumentNullException>(() => DuctSizingEngine.Size(null, Rules(), 0.5));
            Assert.Throws<ArgumentNullException>(() => DuctSizingEngine.Size(b.Graph, null, 0.5));
        }

        // ---- rectangular ducts ----------------------------------------------------------------

        [Test]
        public void RectangularDuctTakesTheSmallestSizeWithTheRequestedRatio()
        {
            // 500 L/s at 5 m/s needs 0.1 m2. The 2:1 sizes are 200x100, 300x150, 400x200 (0.08 m2),
            // 500x250 (0.125 m2) and 600x300.
            DuctSizeCatalog catalog = GraphBuilder.RectangularSizes(100.0, 150.0, 200.0, 250.0, 300.0, 400.0, 500.0, 600.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Rectangular(0.3, 0.2), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            PipeSizingResult result = report.Pipes[0];
            Assert.Same(DuctShape.Rectangular, result.NewDuctSize.Shape);
            Assert.Equal(0.5, result.NewDuctSize.WidthM, 1e-12);
            Assert.Equal(0.25, result.NewDuctSize.HeightM, 1e-12);
            Assert.Equal(2.0, result.NewDuctSize.AspectRatio, 1e-12);
            Assert.Equal(4.0, result.Velocity, 1e-12);
            Assert.True(Has(result, SizingStatus.Ok));
            Assert.False(Has(result, SizingStatus.AspectRatioAdjusted));
            Assert.Equal(string.Empty, result.Notes);
            Assert.True(result.Changed);
        }

        [Test]
        public void EveryAspectRatioIsHonoured()
        {
            DuctSizeCatalog catalog = GraphBuilder.RectangularSizes(100.0, 150.0, 200.0, 250.0, 300.0, 400.0, 500.0, 600.0, 800.0, 1000.0, 1200.0);

            foreach (int ratio in new[] { 1, 2, 3, 4 })
            {
                SizingReport report = DuctSizingEngine.Size(
                    SingleDuct("D1", 10.0, DuctSize.Rectangular(0.3, 0.2), catalog).Graph,
                    Rules(DuctSizingMethod.ConstantVelocity, ratio: ratio), 0.5);

                DuctSize size = report.Pipes[0].NewDuctSize;
                Assert.Equal(ratio, size.AspectRatio, 1e-9, "The size must have the requested ratio.");
                Assert.True(DuctCalculator.Velocity(0.5, size) <= 5.0, "The target velocity must not be exceeded.");
                Assert.False(Has(report.Pipes[0], SizingStatus.AspectRatioAdjusted));
            }
        }

        [Test]
        public void RectangularDuctFallsBackToTheNearestFlatterSize()
        {
            // The table has 200, 300 and 500 mm sides: no 2:1 size at all. For 0.1 m2 the
            // candidates are 500x200 (2.5:1), 500x300 (1.67:1) and 500x500.
            DuctSizeCatalog catalog = GraphBuilder.RectangularSizes(200.0, 300.0, 500.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Rectangular(0.3, 0.2), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            PipeSizingResult result = report.Pipes[0];
            Assert.Equal(0.5, result.NewDuctSize.WidthM, 1e-12);
            Assert.Equal(0.2, result.NewDuctSize.HeightM, 1e-12);
            Assert.True(Has(result, SizingStatus.Ok));
            Assert.True(Has(result, SizingStatus.AspectRatioAdjusted), "The fallback must be flagged.");
            Assert.Contains(result.Notes, "no 2:1 size");
            Assert.Contains(result.Notes, "nearest flatter size 500x200 (2.5:1)");
        }

        [Test]
        public void RectangularDuctFallsBackToTheNearestSizeWhenNothingIsFlatter()
        {
            // 600 L/s at 5 m/s needs 0.12 m2: 500x200 (2.5:1) is too small, so the nearest
            // size below 2:1 is taken.
            DuctSizeCatalog catalog = GraphBuilder.RectangularSizes(200.0, 300.0, 500.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Rectangular(0.3, 0.2), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.6);

            PipeSizingResult result = report.Pipes[0];
            Assert.Equal(0.5, result.NewDuctSize.WidthM, 1e-12);
            Assert.Equal(0.3, result.NewDuctSize.HeightM, 1e-12);
            Assert.True(Has(result, SizingStatus.AspectRatioAdjusted));
            Assert.Contains(result.Notes, "no flatter one");
            Assert.Contains(result.Notes, "500x300");
        }

        [Test]
        public void AmongFlatterSizesTheNearestRatioWins()
        {
            // 2:1 is not available; 2.5:1 (500x200) and 4:1 (800x200) are. The nearest one,
            // 2.5:1, is taken.
            DuctSizeCatalog catalog = GraphBuilder.RectangularSizes(200.0, 500.0, 800.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Rectangular(0.2, 0.2), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            Assert.Equal(2.5, report.Pipes[0].NewDuctSize.AspectRatio, 1e-9);
        }

        [Test]
        public void RectangularDuctAtEqualFrictionUsesTheHydraulicDiameter()
        {
            // 500 L/s at 1 Pa/m: 400x200 loses 1.71 Pa/m, 500x250 loses 0.57 Pa/m.
            DuctSizeCatalog catalog = GraphBuilder.RectangularSizes(100.0, 150.0, 200.0, 250.0, 300.0, 400.0, 500.0, 600.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Rectangular(0.3, 0.2), catalog).Graph, Rules(), 0.5);

            PipeSizingResult result = report.Pipes[0];
            Assert.Equal(0.5, result.NewDuctSize.WidthM, 1e-12);
            Assert.Equal(0.25, result.NewDuctSize.HeightM, 1e-12);
            Assert.Equal(0.5696, result.GradientPaPerM, 1e-3);
            Assert.True(Gradient(0.5, DuctSize.Rectangular(0.4, 0.2)) > 1.0, "400x200 loses too much.");
        }

        [Test]
        public void RectangularDuctKeepsItsOrientation()
        {
            // A duct 200 wide and 400 high stays that way round.
            DuctSizeCatalog catalog = GraphBuilder.RectangularSizes(200.0, 250.0, 400.0, 500.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Rectangular(0.2, 0.4), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            DuctSize size = report.Pipes[0].NewDuctSize;
            Assert.Equal(0.25, size.WidthM, 1e-12);
            Assert.Equal(0.5, size.HeightM, 1e-12);
            Assert.Equal(2.0, size.AspectRatio, 1e-12);
            Assert.True(report.Pipes[0].Changed);
        }

        [Test]
        public void ADuctTurnedTheOtherWayRoundIsTheSameSize()
        {
            DuctSizeCatalog catalog = GraphBuilder.RectangularSizes(100.0, 150.0, 200.0, 250.0, 300.0, 400.0, 500.0, 600.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Rectangular(0.25, 0.5), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            Assert.False(report.Pipes[0].Changed, "500x250 is already the selected size.");
        }

        [Test]
        public void OvalDuctsUseTheOvalTable()
        {
            var catalog = new DuctSizeCatalog(DuctShape.Oval, "Duct size table");
            foreach (double side in new[] { 200.0, 300.0, 500.0 }) catalog.Add(side / 1000.0, true);

            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Oval(0.3, 0.2), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            // 500x200 has 0.0914 m2 and is too fast; 500x300 (0.1307 m2) is the only size
            // that meets the target, and it is flatter than the requested 2:1.
            DuctSize size = report.Pipes[0].NewDuctSize;
            Assert.Same(DuctShape.Oval, size.Shape);
            Assert.Equal(0.5, size.WidthM, 1e-12);
            Assert.Equal(0.3, size.HeightM, 1e-12);
            Assert.True(DuctCalculator.Velocity(0.5, size) <= 5.0);
            Assert.True(Has(report.Pipes[0], SizingStatus.AspectRatioAdjusted));
        }

        // ---- fittings, dampers and air terminals -----------------------------------------------

        /// <summary>AHU - duct - item - duct - open end.</summary>
        private static GraphBuilder RunWithItem(string family, DuctSize size, FittingLossData loss = null, bool accessory = false)
        {
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0);
            var b = new GraphBuilder("AHU");
            b.AddRootPort(PortDirection.Out);
            NetworkNode d1 = b.Duct("D1", 10.0, DuctSize.Round(0.3), catalog);
            NetworkNode item = b.DuctItem("F1", family: family, size: size, loss: loss, accessory: accessory);
            NetworkNode d2 = b.Duct("D2", 10.0, DuctSize.Round(0.3), catalog);
            b.Connect(b.Root, 0, d1, 0);
            b.Connect(d1, 1, item, 0);
            b.Connect(item, 1, d2, 0);
            b.DeadEnd(d2, 1);
            return b;
        }

        [Test]
        public void ItemFollowsTheDuctsItConnects()
        {
            GraphBuilder b = RunWithItem("M_Duct Elbow - Round", DuctSize.Round(0.3));
            var types = new FakeDuctTypes();

            SizingReport report = DuctSizingEngine.Size(b.Graph, Rules(), 0.5, types);
            FittingResult item = report.Fittings[0];

            Assert.Equal(0.355, report.Pipes[0].NewDuctSize.DiameterM, 1e-12);
            Assert.Equal(0.355, report.Pipes[1].NewDuctSize.DiameterM, 1e-12);
            Assert.Equal(1, report.Fittings.Count);
            Assert.Equal(0.3, item.CurrentDuctSize.DiameterM, 1e-12);
            Assert.True(item.HasTargetSize, "The item must get a target size.");
            Assert.Equal(0.355, item.TargetDuctSize.DiameterM, 1e-12);
            Assert.True(item.Changed, "A type change is proposed.");
            Assert.True(Has(item, FittingStatus.Resize));
            Assert.Equal("T\u00D8355", item.NewTypeKey);
            Assert.Equal(1, types.Requests.Count);
            Assert.Equal(0.355, types.Requests[0].DiameterM, 1e-12);
            Assert.Equal(2, item.PipeKeys.Count);
            Assert.True(item.PipeKeys.Contains("D1") && item.PipeKeys.Contains("D2"), "Both ducts are listed.");
            Assert.Equal("AHU", item.EquipmentName);
            Assert.Equal("Supply Air", item.SystemName);

            Assert.False(item.CanApply, "Nothing is applied until the user ticks the row.");
            item.Apply = true;
            Assert.True(item.CanApply, "A proposed type change can be applied.");
        }

        [Test]
        public void ItemLossUsesTheTypicalCoefficientAndTheNewVelocity()
        {
            GraphBuilder b = RunWithItem("M_Duct Elbow - Round", DuctSize.Round(0.3));
            SizingReport report = DuctSizingEngine.Size(b.Graph, Rules(), 0.5, new FakeDuctTypes());
            FittingResult item = report.Fittings[0];

            double velocity = DuctCalculator.Velocity(0.5, DuctSize.Round(0.355));
            Assert.Equal(velocity, item.Velocity, 1e-12);
            Assert.Equal(0.5 * 0.9 * Air.DensityKgPerM3 * velocity * velocity, item.LossPa, 1e-9);
            Assert.True(Has(item, FittingStatus.LossFromTypical));
            Assert.Equal(0.9, item.LossCoefficient, 1e-12);
            Assert.Equal("90 degree elbow", item.LossLabel);
        }

        [Test]
        public void FamilyLossWinsOverTheTypicalValue()
        {
            GraphBuilder b = RunWithItem("M_Duct Elbow - Round", DuctSize.Round(0.3), FittingLossData.FromCoefficient(0.35, "family"));
            SizingReport report = DuctSizingEngine.Size(b.Graph, Rules(), 0.5, new FakeDuctTypes());
            FittingResult item = report.Fittings[0];

            double velocity = DuctCalculator.Velocity(0.5, DuctSize.Round(0.355));
            Assert.Equal(0.5 * 0.35 * Air.DensityKgPerM3 * velocity * velocity, item.LossPa, 1e-9);
            Assert.True(Has(item, FittingStatus.LossFromFamily));
            Assert.Equal(0.35, item.LossCoefficient, 1e-12);
        }

        [Test]
        public void ADamperIsAnAccessoryWithATypicalLoss()
        {
            GraphBuilder b = RunWithItem("M_Duct Volume Damper", DuctSize.Round(0.3), accessory: true);
            SizingReport report = DuctSizingEngine.Size(b.Graph, Rules(), 0.5, new FakeDuctTypes());
            FittingResult item = report.Fittings[0];

            Assert.True(item.IsAccessory);
            Assert.False(item.IsAirTerminal);
            Assert.Equal(0.2, item.LossCoefficient, 1e-12);
            Assert.Equal("Damper", CsvExporter.DescribeFittingKind(item));
        }

        [Test]
        public void WithoutATypeProviderTheItemIsOnlyReported()
        {
            GraphBuilder b = RunWithItem("M_Duct Elbow - Round", DuctSize.Round(0.3));

            FittingResult item = DuctSizingEngine.Size(b.Graph, Rules(), 0.5).Fittings[0];

            Assert.True(Has(item, FittingStatus.NoMatchingType));
            Assert.False(item.Changed);
            Assert.Null(item.NewTypeKey);
            Assert.False(item.CanApply);
            Assert.Contains(item.Notes, "needs a type");
        }

        [Test]
        public void ItemOfTheRightSizeIsLeftAlone()
        {
            GraphBuilder b = RunWithItem("M_Duct Elbow - Round", DuctSize.Round(0.355));
            var types = new FakeDuctTypes();

            FittingResult item = DuctSizingEngine.Size(b.Graph, Rules(), 0.5, types).Fittings[0];

            Assert.True(Has(item, FittingStatus.Ok));
            Assert.False(item.Changed);
            Assert.False(item.HasTargetSize);
            Assert.Equal(0, types.Requests.Count, "No type is looked up for an item that fits.");
        }

        [Test]
        public void AnItemWhoseSizeCannotBeReadStillGetsATypeWhenTheFamilyHasOne()
        {
            // A reducer between two ducts that both end up at 355 mm: its own size cannot be
            // read (the connectors differ), but the family has a type for the new size.
            GraphBuilder b = RunWithItem("M_Duct Transition - Round", null);
            var types = new FakeDuctTypes();

            FittingResult item = DuctSizingEngine.Size(b.Graph, Rules(), 0.5, types).Fittings[0];

            Assert.False(item.HasCurrentSize);
            Assert.True(Has(item, FittingStatus.Resize));
            Assert.Equal(0.355, item.TargetDuctSize.DiameterM, 1e-12);
        }

        [Test]
        public void ItemBetweenDuctsOfDifferentSizesIsLeftAlone()
        {
            // AHU (500 L/s) - main - tee - branch (200 L/s) to an air terminal, and a second
            // branch (300 L/s) to another one.
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0);
            var b = new GraphBuilder("AHU");
            b.AddRootPort(PortDirection.Out);
            NetworkNode main = b.Duct("D1", 10.0, DuctSize.Round(0.3), catalog);
            NetworkNode tee = b.DuctItem("T1", ports: 3, family: "M_Duct Tee - Round", size: DuctSize.Round(0.3));
            NetworkNode branchA = b.Duct("D2", 10.0, DuctSize.Round(0.3), catalog);
            NetworkNode branchB = b.Duct("D3", 10.0, DuctSize.Round(0.3), catalog);

            b.Connect(b.Root, 0, main, 0);
            b.Connect(main, 1, tee, 0);
            b.Connect(tee, 1, branchA, 0);
            b.Connect(tee, 2, branchB, 0);
            b.EquipmentTerminal(branchA, 1, b.Equipment("Terminal A"), PortDirection.In, 200.0, "Terminal A");
            b.EquipmentTerminal(branchB, 1, b.Equipment("Terminal B"), PortDirection.In, 300.0, "Terminal B");

            var types = new FakeDuctTypes();
            SizingReport report = DuctSizingEngine.Size(b.Graph, Rules(), 0.5, types);
            FittingResult item = report.Fittings[0];

            Assert.Equal(0.5, report.Pipes[0].FlowM3s, 1e-12);
            Assert.Equal(0.2, report.Pipes[1].FlowM3s, 1e-12);
            Assert.Equal(0.3, report.Pipes[2].FlowM3s, 1e-12);
            Assert.True(Has(item, FittingStatus.DifferentSizes));
            Assert.False(item.Changed);
            Assert.Equal(0, types.Requests.Count);
            Assert.Contains(item.Notes, "different sizes");
            Assert.Equal(3, item.PipeKeys.Count);
        }

        [Test]
        public void AirTerminalEndsTheRunAndFollowsItsDuct()
        {
            // AHU (300 L/s) - duct - diffuser (300 L/s).
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0);
            var b = new GraphBuilder("AHU");
            b.AddRootPort(PortDirection.Out);
            NetworkNode duct = b.Duct("D1", 10.0, DuctSize.Round(0.25), catalog);
            NetworkNode diffuser = b.DuctItem("AT1", ports: 1, family: "M_Diffuser", size: DuctSize.Round(0.25), airTerminal: true);
            b.Connect(b.Root, 0, duct, 0);
            b.Connect(duct, 1, diffuser, 0);
            b.EquipmentTerminal(duct, 1, diffuser, PortDirection.In, 300.0, "Diffuser 1");

            var types = new FakeDuctTypes();
            SizingReport report = DuctSizingEngine.Size(
                b.Graph, Rules(DuctSizingMethod.ConstantVelocity), 0.3, types);

            PipeSizingResult ductResult = report.Pipes[0];
            Assert.Equal(0.3, ductResult.FlowM3s, 1e-12);
            Assert.Equal(0.3, ductResult.NewDuctSize.DiameterM, 1e-12);

            FittingResult terminal = report.Fittings[0];
            Assert.True(terminal.IsAirTerminal);
            Assert.Equal("Air terminal", CsvExporter.DescribeFittingKind(terminal));
            Assert.True(Has(terminal, FittingStatus.Resize));
            Assert.Equal(0.3, terminal.TargetDuctSize.DiameterM, 1e-12);
            Assert.Equal("Diffuser 1", report.Paths[0].TerminalName, "The run is named after the terminal.");

            // The run ends at the air terminal, which is listed after its duct. The family
            // has no loss data and no typical value, so the run also gets the allowance.
            PathResult path = report.Paths[0];
            Assert.Equal(3, path.Items.Count);
            Assert.Same(PathItemKind.Pipe, path.Items[0].Kind);
            Assert.Same(PathItemKind.Fitting, path.Items[1].Kind);
            Assert.Same(PathItemKind.Allowance, path.Items[2].Kind);
            Assert.Contains(path.Items[1].Name, "M_Diffuser");
            Assert.True(Has(terminal, FittingStatus.NoLossData));
            Assert.Equal(terminal.LossPa, path.FittingLossPa, 1e-12);
            Assert.Equal(ductResult.HeadLossPa * 0.2, path.AllowancePa, 1e-9);
            Assert.Equal(ductResult.HeadLossPa + terminal.LossPa + path.AllowancePa, path.TotalHeadLossPa, 1e-9);
        }

        [Test]
        public void AnOpenEndIsSizedForTheFullEquipmentFlow()
        {
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Round(0.25), catalog).Graph, Rules(), 0.5);

            Assert.Equal(0.5, report.Pipes[0].FlowM3s, 1e-12);
            Assert.Same(FlowBasis.UpstreamBalance, report.Pipes[0].FlowBasis);
            Assert.Equal("Open end", report.Paths[0].TerminalName);
            Assert.Equal(0, report.Warnings.Count, "Nothing is assumed for a single run to an open end.");
        }

        [Test]
        public void DuctWarningsSpeakOfDucts()
        {
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0);

            // A duct that is not connected to the equipment.
            GraphBuilder b = SingleDuct("D1", 10.0, DuctSize.Round(0.25), catalog);
            NetworkNode stray = b.Duct("D2", 10.0, DuctSize.Round(0.25), catalog);
            b.DeadEnd(stray, 1);

            SizingReport report = DuctSizingEngine.Size(b.Graph, Rules(), 0.5);
            Assert.Equal(1, report.Warnings.Count);
            Assert.Contains(report.Warnings[0], "1 duct(s) are not connected to the equipment");
            Assert.False(report.Warnings[0].Contains("pipe"), "The duct report must not speak of pipes.");
            Assert.True(Has(report.Pipes[1], SizingStatus.NoFlow), "The stray duct carries no flow.");

            // No flow at all.
            report = DuctSizingEngine.Size(SingleDuct("D1", 10.0, DuctSize.Round(0.25), catalog).Graph, Rules(), 0.0);
            Assert.Equal(1, report.Warnings.Count);
            Assert.Contains(report.Warnings[0], "no duct carries any flow");
        }

        // ---- pressure loss along the run -------------------------------------------------------

        [Test]
        public void RunPressureLossAddsDuctsAndItems()
        {
            GraphBuilder b = RunWithItem("M_Duct Elbow - Round", DuctSize.Round(0.3));
            SizingReport report = DuctSizingEngine.Size(b.Graph, Rules(), 0.5, new FakeDuctTypes());

            PathResult path = report.Paths[0];
            double ductLoss = 2.0 * Gradient(0.5, DuctSize.Round(0.355)) * 10.0;
            double elbowLoss = 0.5 * 0.9 * Air.DensityKgPerM3 *
                               Math.Pow(DuctCalculator.Velocity(0.5, DuctSize.Round(0.355)), 2.0);

            Assert.Equal(ductLoss, path.PipeLossPa, 1e-9);
            Assert.Equal(elbowLoss, path.FittingLossPa, 1e-9);
            Assert.Equal(0.0, path.AllowancePa, 1e-12, "The elbow has a typical loss, so no allowance is added.");
            Assert.Equal(ductLoss + elbowLoss, path.TotalHeadLossPa, 1e-9);
            Assert.False(path.HasLimit, "The duct rules set no total limit.");
            Assert.True(path.Complies);

            Assert.Equal(3, path.Items.Count);
            Assert.Same(PathItemKind.Pipe, path.Items[0].Kind);
            Assert.Equal(0.355, path.Items[0].DuctSize.DiameterM, 1e-12);
            Assert.Equal(0.0, path.Items[0].SizeM, 1e-12, "A duct has no pipe diameter.");
            Assert.Same(PathItemKind.Fitting, path.Items[1].Kind);
            Assert.Equal(0.355, path.Items[1].DuctSize.DiameterM, 1e-12);
            Assert.Contains(path.Items[1].Detail, "typical K");
            Assert.Same(PathItemKind.Pipe, path.Items[2].Kind);
        }

        [Test]
        public void AnItemWithoutLossDataBringsTheAllowance()
        {
            GraphBuilder b = RunWithItem("M_Duct Custom Fitting", DuctSize.Round(0.3));
            SizingReport report = DuctSizingEngine.Size(b.Graph, Rules(), 0.5, new FakeDuctTypes());

            PathResult path = report.Paths[0];
            FittingResult item = report.Fittings[0];

            Assert.True(Has(item, FittingStatus.NoLossData));
            Assert.True(path.HasUnknownFittingLoss);
            Assert.Equal(path.PipeLossPa * 0.2, path.AllowancePa, 1e-9);
            Assert.Equal(4, path.Items.Count);
            Assert.Same(PathItemKind.Allowance, path.Items[3].Kind);
        }

        [Test]
        public void SeveralEquipmentReportsAreMerged()
        {
            DuctSizeCatalog catalog = GraphBuilder.RoundSizes(250.0, 300.0, 355.0, 400.0);
            var b = new GraphBuilder("AHU");
            b.AddRootPort(PortDirection.Out);
            NetworkNode duct = b.Duct("D1", 10.0, DuctSize.Round(0.3), catalog);
            b.Connect(b.Root, 0, duct, 0);
            b.DeadEnd(duct, 1);

            SizingReport first = DuctSizingEngine.Size(b.Graph, Rules(), 0.3);
            SizingReport second = DuctSizingEngine.Size(b.Graph, Rules(), 0.5);
            SizingReport merged = SizingReport.Merge(new[] { first, second });

            Assert.Equal(1, merged.Pipes.Count);
            Assert.Equal(0.5, merged.Pipes[0].FlowM3s, 1e-12, "The larger design flow is kept.");
        }

        // ---- CSV ---------------------------------------------------------------------------------

        [Test]
        public void CsvWritesDuctSizes()
        {
            DuctSizeCatalog catalog = GraphBuilder.RectangularSizes(100.0, 150.0, 200.0, 250.0, 300.0, 400.0, 500.0, 600.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Rectangular(0.3, 0.2), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            string csv = CsvExporter.ToCsv(report);
            Assert.Contains(csv, "Shape,Current duct size,New duct size");
            Assert.Contains(csv, "Rectangular,300x200,500x250");
            Assert.Contains(csv, "Open end,D1,Pipe,,10,500,4,");
            Assert.Contains(csv, "500x250");
        }

        [Test]
        public void CsvNamesTheAspectRatioFallback()
        {
            DuctSizeCatalog catalog = GraphBuilder.RectangularSizes(200.0, 300.0, 500.0);
            SizingReport report = DuctSizingEngine.Size(
                SingleDuct("D1", 10.0, DuctSize.Rectangular(0.3, 0.2), catalog).Graph,
                Rules(DuctSizingMethod.ConstantVelocity), 0.5);

            Assert.Contains(CsvExporter.ToCsv(report), "OK; Aspect ratio adjusted");
            Assert.Equal("OK; Aspect ratio adjusted",
                CsvExporter.DescribeStatus(SizingStatus.Ok | SizingStatus.AspectRatioAdjusted));
        }
    }
}
