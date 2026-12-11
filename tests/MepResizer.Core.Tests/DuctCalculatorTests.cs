using System;
using System.Collections.Generic;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Rules;

namespace MepResizer.Core.Tests
{
    public sealed class DuctCalculatorTests
    {
        private static readonly AirProperties Air = AirProperties.Standard;

        [Test]
        public void StandardAirIsDryAirAt20Degrees()
        {
            Assert.Equal(1.204, Air.DensityKgPerM3, 1e-12);
            Assert.Equal(1.81e-5, Air.DynamicViscosityPaS, 1e-12);
            Assert.Equal(1.81e-5 / 1.204, Air.KinematicViscosityM2PerS, 1e-12);
        }

        [Test]
        public void AirRejectsNonPositiveProperties()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new AirProperties(0.0, 1.81e-5));
            Assert.Throws<ArgumentOutOfRangeException>(() => new AirProperties(1.2, -1.0));
        }

        [Test]
        public void RoundDuctAreaAndHydraulicDiameter()
        {
            DuctSize size = DuctSize.Round(0.4);

            Assert.Equal(Math.PI * 0.16 / 4.0, size.AreaM2, 1e-12);
            Assert.Equal(Math.PI * 0.4, size.PerimeterM, 1e-12);
            Assert.Equal(0.4, size.HydraulicDiameterM, 1e-12);
            Assert.Equal(0.4, size.DiameterM, 1e-12);
            Assert.Equal(1.0, size.AspectRatio, 1e-12);
            Assert.Equal(0.0, DuctSize.Rectangular(0.6, 0.4).DiameterM, 1e-12);
        }

        [Test]
        public void RectangularDuctAreaAndHydraulicDiameter()
        {
            DuctSize size = DuctSize.Rectangular(0.6, 0.4);

            Assert.Equal(0.24, size.AreaM2, 1e-12);
            Assert.Equal(2.0, size.PerimeterM, 1e-12);
            Assert.Equal(0.48, size.HydraulicDiameterM, 1e-12);
            Assert.Equal(1.5, size.AspectRatio, 1e-12);
            Assert.Equal(0.6, size.LongSideM, 1e-12);
            Assert.Equal(0.4, size.ShortSideM, 1e-12);
        }

        [Test]
        public void OvalDuctIsAStadiumShape()
        {
            // 600 x 300: a 300 mm straight part between two semicircles of 300 mm diameter.
            DuctSize size = DuctSize.Oval(0.6, 0.3);
            double expectedArea = 0.3 * 0.3 + Math.PI * 0.09 / 4.0;
            double expectedPerimeter = 0.6 + Math.PI * 0.3;

            Assert.Equal(expectedArea, size.AreaM2, 1e-12);
            Assert.Equal(expectedPerimeter, size.PerimeterM, 1e-12);
            Assert.Equal(4.0 * expectedArea / expectedPerimeter, size.HydraulicDiameterM, 1e-12);
            Assert.Equal(2.0, size.AspectRatio, 1e-12);
        }

        [Test]
        public void SizesAreComparedRegardlessOfOrientation()
        {
            DuctSize wide = DuctSize.Rectangular(0.6, 0.3);
            DuctSize tall = DuctSize.Rectangular(0.3, 0.6);

            Assert.True(wide.IsSameSize(tall), "600x300 and 300x600 are the same size.");
            Assert.False(wide.IsSameSize(DuctSize.Rectangular(0.6, 0.4)), "The heights differ.");
            Assert.False(wide.IsSameSize(DuctSize.Oval(0.6, 0.3)), "The shapes differ.");
            Assert.False(wide.IsSameSize(DuctSize.Round(0.3)), "A round duct is not rectangular.");
            Assert.False(wide.IsSameSize(null), "Nothing is not a size.");

            // Rounding of a model's dimensions is absorbed, a real step is not.
            Assert.True(wide.IsSameSize(DuctSize.Rectangular(0.6005, 0.3)), "0.5 mm is rounding.");
            Assert.False(wide.IsSameSize(DuctSize.Rectangular(0.61, 0.3)), "10 mm is a different size.");
        }

        [Test]
        public void OrientedTurnsTheSides()
        {
            DuctSize size = DuctSize.Rectangular(0.6, 0.3);

            DuctSize tall = size.Oriented(false);
            Assert.Equal(0.3, tall.WidthM, 1e-12);
            Assert.Equal(0.6, tall.HeightM, 1e-12);
            Assert.True(tall.IsSameSize(size), "Turning a duct does not change its size.");

            Assert.True(ReferenceEquals(size, size.Oriented(true)), "It is already the right way round.");

            DuctSize round = DuctSize.Round(0.3);
            Assert.True(ReferenceEquals(round, round.Oriented(false)), "A round duct has no sides to turn.");
            Assert.True(ReferenceEquals(round, round.Oriented(true)), "A round duct has no sides to turn.");
        }

        [Test]
        public void SizesRejectNonPositiveSides()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new DuctSize(DuctShape.Rectangular, 0.0, 0.3));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DuctSize(DuctShape.Rectangular, 0.6, -0.3));
        }

        [Test]
        public void VelocityIsFlowOverArea()
        {
            Assert.Equal(0.5 / (Math.PI * 0.355 * 0.355 / 4.0), DuctCalculator.Velocity(0.5, DuctSize.Round(0.355)), 1e-12);
            Assert.Equal(4.0, DuctCalculator.Velocity(0.5, DuctSize.Rectangular(0.5, 0.25)), 1e-12);
            Assert.Equal(4.0, DuctCalculator.Velocity(-0.5, DuctSize.Rectangular(0.5, 0.25)), 1e-12);
            Assert.Equal(0.0, DuctCalculator.Velocity(0.5, null), 1e-12);
        }

        [Test]
        public void FrictionOfARoundDuctMatchesTheDarcyEquation()
        {
            // 500 L/s in a 355 mm duct: about 5.05 m/s and 0.81 Pa/m.
            DuctSize size = DuctSize.Round(0.355);
            double velocity = DuctCalculator.Velocity(0.5, size);
            double reynolds = DuctCalculator.Reynolds(velocity, size, Air);
            double f = DuctCalculator.FrictionFactor(velocity, size, Air, DuctCalculator.GalvanizedSteelRoughnessMm);

            Assert.Equal(5.0515, velocity, 1e-4);
            Assert.Equal(119289.0, reynolds, 1.0);
            Assert.Equal(0.01873, f, 1e-5);

            double expected = f * 1.204 * velocity * velocity / (2.0 * 0.355);
            Assert.Equal(expected, DuctCalculator.GradientPaPerM(0.5, size, Air, 0.09), 1e-12);
            Assert.Equal(0.8106, expected, 1e-3);
        }

        [Test]
        public void FrictionFallsAsTheDuctGrows()
        {
            double previous = double.MaxValue;
            foreach (double diameter in new[] { 0.25, 0.3, 0.355, 0.4 })
            {
                double gradient = DuctCalculator.GradientPaPerM(0.5, DuctSize.Round(diameter), Air, 0.09);
                Assert.True(gradient < previous, "A larger duct must lose less pressure per metre.");
                previous = gradient;
            }
        }

        [Test]
        public void ARectangularDuctLosesMoreThanTheRoundDuctOfTheSameArea()
        {
            // 500 x 250 has the area of a 399 mm round duct, but more wall.
            double rectangular = DuctCalculator.GradientPaPerM(0.5, DuctSize.Rectangular(0.5, 0.25), Air, 0.09);
            double round = DuctCalculator.GradientPaPerM(0.5, DuctSize.Round(Math.Sqrt(4.0 * 0.125 / Math.PI)), Air, 0.09);

            Assert.Equal(0.5696, rectangular, 1e-3);
            Assert.True(rectangular > round, "The rectangular duct has the larger hydraulic diameter penalty.");
        }

        [Test]
        public void NoFlowOrNoSizeMeansNoLoss()
        {
            Assert.Equal(0.0, DuctCalculator.GradientPaPerM(0.0, DuctSize.Round(0.3), Air, 0.09), 1e-12);
            Assert.Equal(0.0, DuctCalculator.GradientPaPerM(0.5, null, Air, 0.09), 1e-12);
            Assert.Throws<ArgumentNullException>(() => DuctCalculator.GradientPaPerM(0.5, DuctSize.Round(0.3), null, 0.09));
        }

        [Test]
        public void CatalogKeepsSizesSortedAndUnique()
        {
            var catalog = new DuctSizeCatalog(DuctShape.Round, "table");
            catalog.Add(0.4, true);
            catalog.Add(0.25, true);
            catalog.Add(0.4, false);
            catalog.Add(0.0, true);
            catalog.Add(-0.3, true);
            catalog.Add(double.NaN, true);

            Assert.Equal(2, catalog.Count);
            Assert.Equal(0.25, catalog.Entries[0].SizeM, 1e-12);
            Assert.Equal(0.4, catalog.Entries[1].SizeM, 1e-12);
            Assert.Equal("table", catalog.Source);
        }

        [Test]
        public void CatalogKnowsWhichSizesCanBeBuilt()
        {
            DuctSizeCatalog round = GraphBuilder.RoundSizes(250.0, 300.0, 355.0);
            DuctSizeCatalog rectangular = GraphBuilder.RectangularSizes(200.0, 300.0, 500.0);

            Assert.True(round.Contains(DuctSize.Round(0.3)), "300 mm is in the table.");
            Assert.False(round.Contains(DuctSize.Round(0.315)), "315 mm is not.");
            Assert.False(round.Contains(DuctSize.Rectangular(0.3, 0.3)), "A round table has no rectangular sizes.");

            Assert.True(rectangular.Contains(DuctSize.Rectangular(0.5, 0.3)), "Both sides are in the table.");
            Assert.True(rectangular.Contains(DuctSize.Rectangular(0.3, 0.5)), "Whichever way round.");
            Assert.False(rectangular.Contains(DuctSize.Rectangular(0.5, 0.4)), "400 mm is not in the table.");
            Assert.False(rectangular.Contains(null), "Nothing is not a size.");
        }

        [Test]
        public void SizeTextReadsPairsAndDiameters()
        {
            DuctSize size;

            Assert.True(DuctSizeText.TryParse("600x400", 0.001, out size));
            Assert.Equal(0.6, size.WidthM, 1e-12);
            Assert.Equal(0.4, size.HeightM, 1e-12);
            Assert.Same(DuctShape.Rectangular, size.Shape);

            Assert.True(DuctSizeText.TryParse("600 x 400 mm", null, out size));
            Assert.Equal(0.6, size.WidthM, 1e-12);

            Assert.True(DuctSizeText.TryParse("24x12\"", null, out size));
            Assert.Equal(24.0 * 0.0254, size.WidthM, 1e-12);
            Assert.Equal(12.0 * 0.0254, size.HeightM, 1e-12);

            Assert.True(DuctSizeText.TryParse("1,2 x 0,8 m", null, out size));
            Assert.Equal(1.2, size.WidthM, 1e-12);
            Assert.Equal(0.8, size.HeightM, 1e-12);

            Assert.True(DuctSizeText.TryParse("\u00D8400", 0.001, out size));
            Assert.Same(DuctShape.Round, size.Shape);
            Assert.Equal(0.4, size.DiameterM, 1e-12);

            Assert.True(DuctSizeText.TryParse("dia. 400 mm", null, out size));
            Assert.Same(DuctShape.Round, size.Shape);
            Assert.Equal(0.4, size.DiameterM, 1e-12);

            Assert.True(DuctSizeText.TryParse("16 in", null, out size));
            Assert.Same(DuctShape.Round, size.Shape);
            Assert.Equal(16.0 * 0.0254, size.DiameterM, 1e-12);

            Assert.True(DuctSizeText.TryParse("400 mm", null, out size), "A single number with a unit is a diameter.");
            Assert.Same(DuctShape.Round, size.Shape);
            Assert.Equal(0.4, size.DiameterM, 1e-12);

            Assert.True(DuctSizeText.TryParse("400 dia", 0.001, out size), "A marker makes it a diameter.");
            Assert.Same(DuctShape.Round, size.Shape);
            Assert.Equal(0.4, size.DiameterM, 1e-12);

            Assert.True(DuctSizeText.TryParse("M_Rectangular Elbow 600x400", 0.001, out size), "A size may sit in a type name.");
            Assert.Equal(0.6, size.WidthM, 1e-12);
            Assert.Equal(0.4, size.HeightM, 1e-12);
        }

        [Test]
        public void SizeTextNeedsAUnitOrAKnownScale()
        {
            DuctSize size;

            Assert.False(DuctSizeText.TryParse("600x400", null, out size), "Millimetres or inches?");
            Assert.False(DuctSizeText.TryParse("400", null, out size), "Millimetres or inches?");
            Assert.True(DuctSizeText.TryParse("400", 0.001, out size), "With a scale it is a round duct.");
            Assert.Equal(0.4, size.DiameterM, 1e-12);

            Assert.False(DuctSizeText.TryParse("", 0.001, out size));
            Assert.False(DuctSizeText.TryParse(null, 0.001, out size));
            Assert.False(DuctSizeText.TryParse("M_Duct Elbow", 0.001, out size));
            Assert.False(DuctSizeText.TryParse("Elbow 400 mm", null, out size), "A number in a type name needs a marker.");
            Assert.True(DuctSizeText.TryParse("Elbow \u00D8400 mm", null, out size));
            Assert.Equal(0.4, size.DiameterM, 1e-12);
            Assert.False(DuctSizeText.TryParse("5x3", 0.001, out size), "5 mm is below the smallest duct.");
        }

        [Test]
        public void BareNumbersAreReadForCalibration()
        {
            double first;
            double second;
            bool pair;

            Assert.True(DuctSizeText.TryParseBareNumbers("600x400", out first, out second, out pair));
            Assert.True(pair);
            Assert.Equal(600.0, first, 1e-12);
            Assert.Equal(400.0, second, 1e-12);

            Assert.True(DuctSizeText.TryParseBareNumbers(" 400 ", out first, out second, out pair));
            Assert.False(pair);
            Assert.Equal(400.0, first, 1e-12);

            Assert.False(DuctSizeText.TryParseBareNumbers("400 mm", out first, out second, out pair));
            Assert.False(DuctSizeText.TryParseBareNumbers("Elbow 400", out first, out second, out pair));
            Assert.False(DuctSizeText.TryParseBareNumbers("", out first, out second, out pair));
        }

        [Test]
        public void SizesAreFormattedInTheChosenUnit()
        {
            Assert.Equal("600 x 400 mm", DuctSize.Rectangular(0.6, 0.4).Format(LengthUnit.Millimeters));
            Assert.Equal("\u00D8 400 mm", DuctSize.Round(0.4).Format(LengthUnit.Millimeters));
            Assert.Equal("600x400", DuctSize.Rectangular(0.6, 0.4).ToString());
            Assert.Equal("\u00D8400", DuctSize.Round(0.4).ToString());
            Assert.Equal("600x400 (oval)", DuctSize.Oval(0.6, 0.4).ToString());
        }

        [Test]
        public void DuctRulesHaveUsableDefaults()
        {
            var rules = new DuctRules();

            Assert.Same(DuctSizingMethod.EqualFriction, rules.Method);
            Assert.Equal(1.0, rules.TargetFrictionPaPerM, 1e-12);
            Assert.Equal(6.0, rules.TargetVelocityMps, 1e-12);
            Assert.Equal(2, rules.MaxAspectRatio);
            Assert.False(rules.KeepCompliantSizes, "Both methods bring every duct to the target.");
            Assert.Equal(0, rules.Validate().Count);
            Assert.Equal(1.204, rules.GetAir().DensityKgPerM3, 1e-12);
        }

        [Test]
        public void DuctRulesReportProblems()
        {
            var rules = new DuctRules { TargetVelocityMps = 0.0, TargetFrictionPaPerM = -1.0, MaxAspectRatio = 5 };
            IList<string> problems = rules.Validate();
            Assert.Equal(3, problems.Count);

            rules = new DuctRules { AirDensityKgPerM3 = 0.0, AirDynamicViscosityPaS = 0.0, RoughnessMm = -0.1 };
            problems = rules.Validate();
            Assert.Equal(3, problems.Count);

            foreach (int ratio in new[] { 1, 2, 3, 4 })
            {
                rules = new DuctRules { MaxAspectRatio = ratio };
                Assert.Equal(0, rules.Validate().Count, ratio + ":1 must be allowed.");
            }
        }

        [Test]
        public void DuctRulesCloneIsIndependent()
        {
            var original = new DuctRules { Method = DuctSizingMethod.ConstantVelocity, MaxAspectRatio = 3 };
            DuctRules copy = original.Clone();
            copy.MaxAspectRatio = 4;
            copy.Method = DuctSizingMethod.EqualFriction;

            Assert.Equal(3, original.MaxAspectRatio);
            Assert.Same(DuctSizingMethod.ConstantVelocity, original.Method);
        }

        [Test]
        public void RuleSetCarriesItsDuctRules()
        {
            var set = new RuleSet { Name = "A" };
            set.Ducts.MaxAspectRatio = 4;

            RuleSet copy = set.Clone();
            copy.Ducts.MaxAspectRatio = 1;

            Assert.Equal(4, set.Ducts.MaxAspectRatio, "The clone must not share the duct rules.");
            Assert.Equal(0, set.ValidateDucts().Count);
        }
    }
}
