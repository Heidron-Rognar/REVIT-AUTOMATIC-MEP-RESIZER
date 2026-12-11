using System;

namespace MepResizer.Core.Hydraulics
{
    /// <summary>Properties of the air flowing in a duct, in SI units.</summary>
    public sealed class AirProperties
    {
        public AirProperties(double densityKgPerM3, double dynamicViscosityPaS)
        {
            if (!(densityKgPerM3 > 0.0))
                throw new ArgumentOutOfRangeException(nameof(densityKgPerM3), "Density must be positive.");
            if (!(dynamicViscosityPaS > 0.0))
                throw new ArgumentOutOfRangeException(nameof(dynamicViscosityPaS), "Viscosity must be positive.");

            DensityKgPerM3 = densityKgPerM3;
            DynamicViscosityPaS = dynamicViscosityPaS;
        }

        /// <summary>Density in kg/m3.</summary>
        public double DensityKgPerM3 { get; private set; }

        /// <summary>Dynamic viscosity in Pa.s.</summary>
        public double DynamicViscosityPaS { get; private set; }

        /// <summary>Kinematic viscosity in m2/s.</summary>
        public double KinematicViscosityM2PerS
        {
            get { return DynamicViscosityPaS / DensityKgPerM3; }
        }

        /// <summary>Dry air at 20 degrees Celsius and 101.325 kPa.</summary>
        public static AirProperties Standard
        {
            get { return new AirProperties(1.204, 1.81e-5); }
        }
    }

    /// <summary>
    /// Air-flow calculations for ducts of every shape. All inputs and outputs are SI:
    /// m, m3/s, kg/m3, Pa.s, Pa/m.
    ///
    /// The pressure drop per metre is the Darcy-Weisbach equation with the Colebrook-White
    /// friction factor, applied to the hydraulic diameter of the cross-section:
    /// dP/L = f rho v^2 / (2 Dh).
    /// </summary>
    public static class DuctCalculator
    {
        /// <summary>Absolute roughness of galvanised steel sheet, the usual duct material, in mm.</summary>
        public const double GalvanizedSteelRoughnessMm = 0.09;

        /// <summary>Mean flow velocity in m/s. Returns 0 for a missing size.</summary>
        public static double Velocity(double flowM3s, DuctSize size)
        {
            if (size == null) return 0.0;
            double area = size.AreaM2;
            return area > 0.0 ? Math.Abs(flowM3s) / area : 0.0;
        }

        /// <summary>Reynolds number based on the hydraulic diameter (dimensionless).</summary>
        public static double Reynolds(double velocity, DuctSize size, AirProperties air)
        {
            if (size == null || air == null) return 0.0;
            return HydraulicCalculator.Reynolds(velocity, size.HydraulicDiameterM, air.KinematicViscosityM2PerS);
        }

        /// <summary>Darcy friction factor (dimensionless).</summary>
        public static double FrictionFactor(double velocity, DuctSize size, AirProperties air, double roughnessMm)
        {
            if (size == null || air == null) return 0.0;

            double hydraulicDiameter = size.HydraulicDiameterM;
            if (!(hydraulicDiameter > 0.0)) return 0.0;

            double reynolds = Reynolds(velocity, size, air);
            double relativeRoughness = Math.Max(0.0, roughnessMm) / 1000.0 / hydraulicDiameter;
            return HydraulicCalculator.DarcyFrictionFactor(reynolds, relativeRoughness);
        }

        /// <summary>
        /// Pressure drop per metre of duct in Pa/m, always positive. Returns 0 for zero flow
        /// or a missing size.
        /// </summary>
        public static double GradientPaPerM(double flowM3s, DuctSize size, AirProperties air, double roughnessMm)
        {
            if (air == null) throw new ArgumentNullException(nameof(air));
            if (size == null) return 0.0;

            double q = Math.Abs(flowM3s);
            if (q <= 0.0) return 0.0;

            double velocity = Velocity(q, size);
            double hydraulicDiameter = size.HydraulicDiameterM;
            if (!(hydraulicDiameter > 0.0)) return 0.0;

            double f = FrictionFactor(velocity, size, air, roughnessMm);
            return f * air.DensityKgPerM3 * velocity * velocity / (2.0 * hydraulicDiameter);
        }
    }
}
