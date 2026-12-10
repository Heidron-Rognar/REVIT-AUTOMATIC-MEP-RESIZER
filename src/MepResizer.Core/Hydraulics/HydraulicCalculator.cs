using System;

namespace MepResizer.Core.Hydraulics
{
    /// <summary>Friction model used for head-loss calculations.</summary>
    public enum FrictionModelKind
    {
        /// <summary>Hazen-Williams empirical formula (water only).</summary>
        HazenWilliams = 0,

        /// <summary>Darcy-Weisbach with the Colebrook-White friction factor.</summary>
        DarcyWeisbach = 1
    }

    /// <summary>Parameters of the friction model.</summary>
    public sealed class FrictionModel
    {
        public FrictionModelKind Kind { get; set; }

        /// <summary>Hazen-Williams roughness coefficient C (dimensionless, typically 100..150).</summary>
        public double HazenWilliamsC { get; set; }

        /// <summary>Absolute pipe roughness for Darcy-Weisbach, in millimetres.</summary>
        public double RoughnessMm { get; set; }

        public static FrictionModel HazenWilliams(double c)
        {
            return new FrictionModel { Kind = FrictionModelKind.HazenWilliams, HazenWilliamsC = c, RoughnessMm = 0.045 };
        }

        public static FrictionModel DarcyWeisbach(double roughnessMm)
        {
            return new FrictionModel { Kind = FrictionModelKind.DarcyWeisbach, HazenWilliamsC = 120.0, RoughnessMm = roughnessMm };
        }

        public FrictionModel Clone()
        {
            return new FrictionModel { Kind = Kind, HazenWilliamsC = HazenWilliamsC, RoughnessMm = RoughnessMm };
        }
    }

    /// <summary>Hydraulic state of a pipe at a given flow and diameter.</summary>
    public sealed class HydraulicState
    {
        public double Velocity { get; internal set; }
        public double GradientPaPerM { get; internal set; }
        public double Reynolds { get; internal set; }
        public double FrictionFactor { get; internal set; }
    }

    /// <summary>
    /// Single-phase pressure-drop calculations for full circular pipes.
    /// All inputs and outputs are SI: m, m3/s, kg/m3, m2/s, Pa/m.
    /// </summary>
    public static class HydraulicCalculator
    {
        public const double Gravity = 9.80665;

        /// <summary>Internal flow area of a circular pipe, m2.</summary>
        public static double Area(double innerDiameterM)
        {
            return Math.PI * innerDiameterM * innerDiameterM / 4.0;
        }

        /// <summary>Mean flow velocity, m/s. Returns 0 for a non-positive diameter.</summary>
        public static double Velocity(double flowM3s, double innerDiameterM)
        {
            if (innerDiameterM <= 0.0) return 0.0;
            return Math.Abs(flowM3s) / Area(innerDiameterM);
        }

        /// <summary>Reynolds number (dimensionless).</summary>
        public static double Reynolds(double velocity, double innerDiameterM, double kinematicViscosityM2PerS)
        {
            if (kinematicViscosityM2PerS <= 0.0) return double.PositiveInfinity;
            return Math.Abs(velocity) * innerDiameterM / kinematicViscosityM2PerS;
        }

        /// <summary>
        /// Darcy friction factor (dimensionless). Laminar flow uses f = 64/Re; turbulent flow
        /// solves the Colebrook-White equation; the transitional range 2000..4000 is blended
        /// smoothly between the two.
        /// </summary>
        public static double DarcyFrictionFactor(double reynolds, double relativeRoughness)
        {
            if (reynolds <= 0.0) return 0.0;
            if (relativeRoughness < 0.0) relativeRoughness = 0.0;

            if (reynolds < 2000.0)
                return 64.0 / reynolds;

            if (reynolds < 4000.0)
            {
                double laminarAt2000 = 64.0 / 2000.0;
                double turbulentAt4000 = Colebrook(4000.0, relativeRoughness);
                double t = (reynolds - 2000.0) / 2000.0;
                double s = t * t * (3.0 - 2.0 * t); // smoothstep
                return laminarAt2000 + (turbulentAt4000 - laminarAt2000) * s;
            }

            return Colebrook(reynolds, relativeRoughness);
        }

        /// <summary>
        /// Solves 1/sqrt(f) = -2 log10(eps/(3.7 D) + 2.51/(Re sqrt(f))) by damped fixed-point
        /// iteration, started from the Swamee-Jain estimate.
        /// </summary>
        private static double Colebrook(double reynolds, double relativeRoughness)
        {
            double a = relativeRoughness / 3.7;
            double b = 5.74 / Math.Pow(reynolds, 0.9);
            double f = 0.25 / (Math.Log10(a + b) * Math.Log10(a + b));
            if (!(f > 0.0) || double.IsNaN(f)) f = 0.02;

            for (int i = 0; i < 200; i++)
            {
                double rhs = -2.0 * Math.Log10(a + 2.51 / (reynolds * Math.Sqrt(f)));
                double candidate = 1.0 / (rhs * rhs);
                if (double.IsNaN(candidate) || double.IsInfinity(candidate)) break;
                double next = 0.5 * (f + candidate); // damped to avoid oscillation
                double change = Math.Abs(next - f);
                f = next;
                if (change <= 1e-12 * f) break;
            }

            return f;
        }

        /// <summary>
        /// Pressure drop per metre of pipe (Pa/m), always positive. Returns 0 for zero flow
        /// or a non-positive diameter.
        /// </summary>
        public static double HeadLossGradientPaPerM(
            double flowM3s,
            double innerDiameterM,
            FluidProperties fluid,
            FrictionModel friction)
        {
            if (fluid == null) throw new ArgumentNullException(nameof(fluid));
            if (friction == null) throw new ArgumentNullException(nameof(friction));

            double q = Math.Abs(flowM3s);
            if (q <= 0.0 || innerDiameterM <= 0.0) return 0.0;

            double v = Velocity(q, innerDiameterM);

            if (friction.Kind == FrictionModelKind.HazenWilliams)
            {
                double c = friction.HazenWilliamsC;
                if (!(c > 0.0)) throw new ArgumentOutOfRangeException(nameof(friction), "Hazen-Williams C must be positive.");

                // h_f / L = 10.67 Q^1.852 / (C^1.852 D^4.87)   [m of fluid per m]
                double headPerMetre = 10.67 * Math.Pow(q, 1.852) /
                                      (Math.Pow(c, 1.852) * Math.Pow(innerDiameterM, 4.87));
                return headPerMetre * fluid.DensityKgPerM3 * Gravity;
            }

            double reynolds = Reynolds(v, innerDiameterM, fluid.KinematicViscosityM2PerS);
            double relativeRoughness = (friction.RoughnessMm / 1000.0) / innerDiameterM;
            double f2 = DarcyFrictionFactor(reynolds, relativeRoughness);

            // dP/L = f rho v^2 / (2 D)
            return f2 * fluid.DensityKgPerM3 * v * v / (2.0 * innerDiameterM);
        }

        /// <summary>Computes velocity, gradient, Reynolds number and friction factor together.</summary>
        public static HydraulicState Evaluate(
            double flowM3s,
            double innerDiameterM,
            FluidProperties fluid,
            FrictionModel friction)
        {
            if (fluid == null) throw new ArgumentNullException(nameof(fluid));
            if (friction == null) throw new ArgumentNullException(nameof(friction));

            double v = Velocity(flowM3s, innerDiameterM);
            double re = innerDiameterM > 0.0 ? Reynolds(v, innerDiameterM, fluid.KinematicViscosityM2PerS) : 0.0;
            double f = innerDiameterM > 0.0
                ? DarcyFrictionFactor(re, (friction.RoughnessMm / 1000.0) / innerDiameterM)
                : 0.0;

            return new HydraulicState
            {
                Velocity = v,
                GradientPaPerM = HeadLossGradientPaPerM(flowM3s, innerDiameterM, fluid, friction),
                Reynolds = re,
                FrictionFactor = f
            };
        }
    }
}
