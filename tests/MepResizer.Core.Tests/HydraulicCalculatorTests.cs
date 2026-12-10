using System;
using MepResizer.Core.Hydraulics;

namespace MepResizer.Core.Tests
{
    public sealed class HydraulicCalculatorTests
    {
        private static readonly FluidProperties Water20 = WaterProperties.AtTemperature(20.0);

        [Test]
        public void VelocityIsFlowOverArea()
        {
            // 1 L/s in a 26.6 mm pipe
            Assert.Equal(1.7995, HydraulicCalculator.Velocity(0.001, 0.0266), 5e-4);
            Assert.Equal(0.0, HydraulicCalculator.Velocity(0.001, 0.0));
            Assert.Equal(1.0, HydraulicCalculator.Velocity(-0.001, 0.03568), 1e-3); // sign is irrelevant
        }

        [Test]
        public void AreaOfUnitDiameter()
        {
            Assert.Equal(Math.PI / 4.0, HydraulicCalculator.Area(1.0), 1e-12);
        }

        [Test]
        public void ReynoldsNumber()
        {
            // v = 1 m/s, D = 0.1 m, nu = 1e-6 m2/s
            Assert.Equal(1.0e5, HydraulicCalculator.Reynolds(1.0, 0.1, 1.0e-6), 1e-12);
        }

        [Test]
        public void LaminarFrictionFactorIs64OverRe()
        {
            Assert.Equal(0.064, HydraulicCalculator.DarcyFrictionFactor(1000.0, 0.001), 1e-12);
            Assert.Equal(0.032, HydraulicCalculator.DarcyFrictionFactor(2000.0, 0.001), 1e-12);
        }

        [Test]
        public void ColebrookMatchesReferenceValues()
        {
            // Solutions of 1/sqrt(f) = -2 log10(eps/3.7D + 2.51/(Re sqrt(f)))
            Assert.Equal(0.022175, HydraulicCalculator.DarcyFrictionFactor(1.0e5, 1.0e-3), 1e-5);
            Assert.Equal(0.017990, HydraulicCalculator.DarcyFrictionFactor(1.0e5, 0.0), 1e-5);
            Assert.Equal(0.013441, HydraulicCalculator.DarcyFrictionFactor(1.0e6, 1.0e-4), 1e-5);
            Assert.Equal(0.022593, HydraulicCalculator.DarcyFrictionFactor(4.0e4, 2.0e-4), 1e-5);

            // Smooth-pipe result is close to Blasius (0.3164 / Re^0.25)
            Assert.Equal(0.3164 / Math.Pow(1.0e5, 0.25), HydraulicCalculator.DarcyFrictionFactor(1.0e5, 0.0), 5e-3);
        }

        [Test]
        public void FrictionFactorIsContinuousAcrossTheTransitionalRange()
        {
            // 64/Re = 0.032 at Re = 2000; the Colebrook value at Re = 4000 is about 0.041,
            // so the blend must rise smoothly from one to the other.
            double previous = HydraulicCalculator.DarcyFrictionFactor(2000.0, 1.0e-3);
            for (double re = 2000.0; re <= 4000.0; re += 50.0)
            {
                double current = HydraulicCalculator.DarcyFrictionFactor(re, 1.0e-3);
                Assert.True(current >= previous, "Friction factor must not fall through the transitional range at Re=" + re);
                Assert.True(current <= 0.045, "Friction factor must stay between the two end values at Re=" + re);
                previous = current;
            }

            Assert.Equal(HydraulicCalculator.DarcyFrictionFactor(4000.0, 1.0e-3),
                HydraulicCalculator.DarcyFrictionFactor(4000.0001, 1.0e-3), 1e-3);
        }

        [Test]
        public void HazenWilliamsGradient()
        {
            // 1 L/s, ID 26.6 mm, C = 120, water at 20 degC (998.2 kg/m3)
            double expected = 10.67 * Math.Pow(0.001, 1.852) /
                              (Math.Pow(120.0, 1.852) * Math.Pow(0.0266, 4.87)) * 998.2 * 9.80665;

            double actual = HydraulicCalculator.HeadLossGradientPaPerM(
                0.001, 0.0266, Water20, FrictionModel.HazenWilliams(120.0));

            Assert.Equal(expected, actual, 1e-9);
            Assert.Equal(1919.05, actual, 1e-5);
        }

        [Test]
        public void HazenWilliamsGradientScalesWithRoughnessCoefficient()
        {
            double c120 = HydraulicCalculator.HeadLossGradientPaPerM(0.005, 0.0779, Water20, FrictionModel.HazenWilliams(120.0));
            double c140 = HydraulicCalculator.HeadLossGradientPaPerM(0.005, 0.0779, Water20, FrictionModel.HazenWilliams(140.0));
            Assert.True(c140 < c120, "A smoother pipe (higher C) must lose less pressure.");
            Assert.Equal(Math.Pow(120.0 / 140.0, 1.852), c140 / c120, 1e-9);
        }

        [Test]
        public void DarcyWeisbachGradient()
        {
            // 1 L/s, ID 26.6 mm, roughness 0.045 mm, water at 20 degC
            double actual = HydraulicCalculator.HeadLossGradientPaPerM(
                0.001, 0.0266, Water20, FrictionModel.DarcyWeisbach(0.045));

            Assert.Equal(1574.89, actual, 1e-5);

            // dP/L = f rho v^2 / (2 D) with f from the friction-factor routine
            double v = HydraulicCalculator.Velocity(0.001, 0.0266);
            double re = HydraulicCalculator.Reynolds(v, 0.0266, Water20.KinematicViscosityM2PerS);
            double f = HydraulicCalculator.DarcyFrictionFactor(re, 0.000045 / 0.0266);
            Assert.Equal(f * Water20.DensityKgPerM3 * v * v / (2.0 * 0.0266), actual, 1e-9);
        }

        [Test]
        public void ZeroFlowAndInvalidDiameterGiveZeroGradient()
        {
            FrictionModel model = FrictionModel.HazenWilliams(120.0);
            Assert.Equal(0.0, HydraulicCalculator.HeadLossGradientPaPerM(0.0, 0.05, Water20, model));
            Assert.Equal(0.0, HydraulicCalculator.HeadLossGradientPaPerM(0.001, 0.0, Water20, model));
            Assert.Equal(0.0, HydraulicCalculator.HeadLossGradientPaPerM(-0.0, 0.05, Water20, model));
        }

        [Test]
        public void GradientIsAlwaysPositive()
        {
            double gradient = HydraulicCalculator.HeadLossGradientPaPerM(
                -0.002, 0.05, Water20, FrictionModel.DarcyWeisbach(0.045));
            Assert.True(gradient > 0.0, "The gradient must not depend on the sign of the flow.");
        }

        [Test]
        public void EvaluateReturnsConsistentState()
        {
            HydraulicState state = HydraulicCalculator.Evaluate(0.005, 0.0779, Water20, FrictionModel.DarcyWeisbach(0.045));
            Assert.Equal(HydraulicCalculator.Velocity(0.005, 0.0779), state.Velocity, 1e-12);
            Assert.True(state.Reynolds > 1.0e4, "The flow must be turbulent.");
            Assert.True(state.FrictionFactor > 0.01 && state.FrictionFactor < 0.05, "Friction factor out of range.");
            Assert.True(state.GradientPaPerM > 0.0, "Gradient must be positive.");
        }

        [Test]
        public void NullArgumentsAreRejected()
        {
            Assert.Throws<System.ArgumentNullException>(() =>
                HydraulicCalculator.HeadLossGradientPaPerM(0.001, 0.05, null, FrictionModel.HazenWilliams(120.0)));
            Assert.Throws<System.ArgumentNullException>(() =>
                HydraulicCalculator.HeadLossGradientPaPerM(0.001, 0.05, Water20, null));
            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                HydraulicCalculator.HeadLossGradientPaPerM(0.001, 0.05, Water20, FrictionModel.HazenWilliams(0.0)));
        }
    }
}
