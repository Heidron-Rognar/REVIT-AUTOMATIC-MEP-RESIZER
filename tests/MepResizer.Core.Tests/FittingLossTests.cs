using MepResizer.Core.Hydraulics;

namespace MepResizer.Core.Tests
{
    public sealed class FittingLossTests
    {
        private const double WaterDensity = 998.2;

        [Test]
        public void CoefficientLossIsTheVelocityHeadTimesK()
        {
            // K = 0.2, 1 m/s: 0.5 * 0.2 * 998.2 * 1^2
            Assert.Equal(99.82, FittingLossCalculator.FromCoefficient(0.2, WaterDensity, 1.0), 1e-9);
            Assert.Equal(0.0, FittingLossCalculator.FromCoefficient(0.2, WaterDensity, 0.0), 1e-12);
            Assert.Equal(399.28, FittingLossCalculator.FromCoefficient(0.2, WaterDensity, 2.0), 1e-9);
        }

        [Test]
        public void CvLossFollowsTheValveEquation()
        {
            // dP[psi] = (Q[gpm] / Cv)^2 for water, with 1 L/s = 15.85 gpm.
            const double gpmPerCubicMeterPerSecond = 15850.323141489;
            const double paPerPsi = 6894.757293168;

            double gpm = 0.001 * gpmPerCubicMeterPerSecond;
            double expected = (gpm / 100.0) * (gpm / 100.0) * paPerPsi;

            Assert.Equal(expected, FittingLossCalculator.FromCv(100.0, 0.001, 1000.0), 1e-9);
            Assert.Equal(4.0 * expected, FittingLossCalculator.FromCv(100.0, 0.002, 1000.0), 1e-9);
            Assert.Equal(0.0, FittingLossCalculator.FromCv(0.0, 0.002, 1000.0), 1e-12);
        }

        [Test]
        public void TypicalValuesAreRecognisedByName()
        {
            double k;
            string label;

            Assert.True(TypicalFittingLosses.TryGetCoefficient("M_Pipe Gate Valve - Flanged", "DN50", out k, out label));
            Assert.Equal(0.2, k, 1e-12);
            Assert.Contains(label, "gate valve");

            Assert.True(TypicalFittingLosses.TryGetCoefficient("Ball Valve", "20 mm", out k, out label));
            Assert.Equal(0.05, k, 1e-12);

            Assert.True(TypicalFittingLosses.TryGetCoefficient("GlobeValve", "DN50", out k, out label));
            Assert.Equal(10.0, k, 1e-12);

            Assert.True(TypicalFittingLosses.TryGetCoefficient("Butterfly valve", "DN100", out k, out label));
            Assert.Equal(0.8, k, 1e-12);

            Assert.True(TypicalFittingLosses.TryGetCoefficient("Check Valve - Swing", "DN50", out k, out label));
            Assert.Equal(2.0, k, 1e-12);

            Assert.True(TypicalFittingLosses.TryGetCoefficient("M_Pipe Elbow - 45 Degree", "DN50", out k, out label));
            Assert.Equal(0.4, k, 1e-12);

            Assert.True(TypicalFittingLosses.TryGetCoefficient("M_Pipe Elbow", "DN50", out k, out label));
            Assert.Equal(0.9, k, 1e-12);

            Assert.True(TypicalFittingLosses.TryGetCoefficient("Pipe Tee", "DN50", out k, out label));
            Assert.Equal(1.0, k, 1e-12);

            Assert.True(TypicalFittingLosses.TryGetCoefficient("Concentric Reducer", "DN50xDN40", out k, out label));
            Assert.Equal(0.5, k, 1e-12);
        }

        [Test]
        public void UnknownItemsHaveNoTypicalValue()
        {
            double k;
            string label;

            Assert.False(TypicalFittingLosses.TryGetCoefficient("Custom Widget", "DN50", out k, out label));
            Assert.False(TypicalFittingLosses.TryGetCoefficient("Valve", "DN50", out k, out label), "A valve of unknown type has no typical value.");
            Assert.False(TypicalFittingLosses.TryGetCoefficient(null, null, out k, out label));
            Assert.Null(TypicalFittingLosses.Suggest("Custom Widget", "DN50"));
        }

        [Test]
        public void FamilyDataWinsOverTheTypicalValue()
        {
            FittingLoss loss = FittingLossCalculator.Calculate(
                FittingLossData.FromCoefficient(0.5),
                FittingLossData.FromCoefficient(0.2, "gate valve, fully open"),
                0.001, 0.04094, WaterDensity);

            double velocity = HydraulicCalculator.Velocity(0.001, 0.04094);
            Assert.Same(FittingLossSource.Family, loss.Source);
            Assert.Same(FittingLossMethod.Coefficient, loss.Method);
            Assert.Equal(0.5, loss.Coefficient, 1e-12);
            Assert.Equal(0.5 * WaterDensity * velocity * velocity / 2.0, loss.LossPa, 1e-9);
            Assert.Equal(velocity, loss.Velocity, 1e-12);
        }

        [Test]
        public void TheTypicalValueIsUsedWithoutFamilyData()
        {
            FittingLoss loss = FittingLossCalculator.Calculate(
                null, FittingLossData.FromCoefficient(0.2, "gate valve, fully open"),
                0.001, 0.04094, WaterDensity);

            Assert.Same(FittingLossSource.Typical, loss.Source);
            Assert.Equal(0.2, loss.Coefficient, 1e-12);
            Assert.Contains(loss.Label, "gate valve");
            Assert.Same(FittingLossMethod.None, loss.FamilyMethodNotEvaluated);
        }

        [Test]
        public void CvDataIsUsedForValves()
        {
            FittingLoss loss = FittingLossCalculator.Calculate(
                FittingLossData.FromCv(120.0), null, 0.001, 0.04094, WaterDensity);

            Assert.Same(FittingLossSource.Family, loss.Source);
            Assert.Same(FittingLossMethod.Cv, loss.Method);
            Assert.Equal(120.0, loss.Cv, 1e-12);
            Assert.Equal(FittingLossCalculator.FromCv(120.0, 0.001, WaterDensity), loss.LossPa, 1e-9);
        }

        [Test]
        public void LossMethodsThatCannotBeEvaluatedFallBackToTheTypicalValue()
        {
            FittingLoss loss = FittingLossCalculator.Calculate(
                new FittingLossData { Method = FittingLossMethod.Table },
                FittingLossData.FromCoefficient(0.9, "90 degree elbow"),
                0.001, 0.04094, WaterDensity);

            Assert.Same(FittingLossSource.Typical, loss.Source);
            Assert.Same(FittingLossMethod.Table, loss.FamilyMethodNotEvaluated);

            FittingLoss none = FittingLossCalculator.Calculate(
                new FittingLossData { Method = FittingLossMethod.SpecificLoss }, null, 0.001, 0.04094, WaterDensity);

            Assert.Same(FittingLossSource.None, none.Source);
            Assert.Equal(0.0, none.LossPa, 1e-12);
            Assert.Same(FittingLossMethod.SpecificLoss, none.FamilyMethodNotEvaluated);
        }

        [Test]
        public void SizesWithUnitsAreParsed()
        {
            double m;

            Assert.True(PipeSizeText.TryParse("DN50", out m));
            Assert.Equal(0.050, m, 1e-9);

            Assert.True(PipeSizeText.TryParse("Gate Valve DN 80 - PN16", out m));
            Assert.Equal(0.080, m, 1e-9);

            Assert.True(PipeSizeText.TryParse("50 mm", out m));
            Assert.Equal(0.050, m, 1e-9);

            Assert.True(PipeSizeText.TryParse("150mm", out m));
            Assert.Equal(0.150, m, 1e-9);

            Assert.True(PipeSizeText.TryParse("2\"", out m));
            Assert.Equal(0.0508, m, 1e-9);

            Assert.True(PipeSizeText.TryParse("1-1/2\"", out m));
            Assert.Equal(0.0381, m, 1e-9);

            Assert.True(PipeSizeText.TryParse("1 1/2 inch", out m));
            Assert.Equal(0.0381, m, 1e-9);

            Assert.True(PipeSizeText.TryParse("3/4 in", out m));
            Assert.Equal(0.01905, m, 1e-9);

            Assert.True(PipeSizeText.TryParse("50A", out m));
            Assert.Equal(0.050, m, 1e-9);
        }

        [Test]
        public void TextWithoutASizeIsRejected()
        {
            double m;

            Assert.False(PipeSizeText.TryParse("Gate Valve", out m));
            Assert.False(PipeSizeText.TryParse("50", out m), "A bare number could be millimetres or inches.");
            Assert.False(PipeSizeText.TryParse("5000 mm", out m));
            Assert.False(PipeSizeText.TryParse(string.Empty, out m));
            Assert.False(PipeSizeText.TryParse(null, out m));
        }

        [Test]
        public void BareNumbersNeedAScale()
        {
            double number;

            Assert.True(PipeSizeText.TryParseBareNumber("50", out number));
            Assert.Equal(50.0, number, 1e-12);

            Assert.True(PipeSizeText.TryParseBareNumber(" 2 ", out number));
            Assert.Equal(2.0, number, 1e-12);

            Assert.False(PipeSizeText.TryParseBareNumber("80 - PN16", out number), "Two numbers: the size is not clear.");
            Assert.False(PipeSizeText.TryParseBareNumber("DN50", out number));
            Assert.False(PipeSizeText.TryParseBareNumber("50 mm", out number));
            Assert.False(PipeSizeText.TryParseBareNumber(null, out number));
        }
    }
}
