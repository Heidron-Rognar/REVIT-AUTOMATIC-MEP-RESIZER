using System;

namespace MepResizer.Core.Hydraulics
{
    /// <summary>
    /// Thermophysical properties of the fluid, in SI units.
    /// </summary>
    public sealed class FluidProperties
    {
        public FluidProperties(double densityKgPerM3, double kinematicViscosityM2PerS)
        {
            if (!(densityKgPerM3 > 0.0))
                throw new ArgumentOutOfRangeException(nameof(densityKgPerM3), "Density must be positive.");
            if (!(kinematicViscosityM2PerS > 0.0))
                throw new ArgumentOutOfRangeException(nameof(kinematicViscosityM2PerS), "Kinematic viscosity must be positive.");

            DensityKgPerM3 = densityKgPerM3;
            KinematicViscosityM2PerS = kinematicViscosityM2PerS;
        }

        /// <summary>Density in kg/m3.</summary>
        public double DensityKgPerM3 { get; private set; }

        /// <summary>Kinematic viscosity in m2/s.</summary>
        public double KinematicViscosityM2PerS { get; private set; }
    }

    /// <summary>
    /// Water properties between 0 and 100 degrees Celsius, linearly interpolated.
    /// Values are standard reference data for liquid water at 1 atm.
    /// </summary>
    public static class WaterProperties
    {
        public const double MinTemperatureC = 0.0;
        public const double MaxTemperatureC = 100.0;

        // Columns: temperature [degC], density [kg/m3], dynamic viscosity [Pa.s]
        private static readonly double[,] Table =
        {
            {   0.0, 999.8, 1.792e-3 },
            {   5.0, 1000.0, 1.519e-3 },
            {  10.0, 999.7, 1.307e-3 },
            {  15.0, 999.1, 1.138e-3 },
            {  20.0, 998.2, 1.002e-3 },
            {  25.0, 997.0, 0.891e-3 },
            {  30.0, 995.6, 0.798e-3 },
            {  35.0, 994.0, 0.720e-3 },
            {  40.0, 992.2, 0.653e-3 },
            {  45.0, 990.2, 0.596e-3 },
            {  50.0, 988.0, 0.547e-3 },
            {  55.0, 985.7, 0.504e-3 },
            {  60.0, 983.2, 0.466e-3 },
            {  65.0, 980.6, 0.433e-3 },
            {  70.0, 977.8, 0.404e-3 },
            {  75.0, 974.9, 0.378e-3 },
            {  80.0, 971.8, 0.355e-3 },
            {  85.0, 968.6, 0.333e-3 },
            {  90.0, 965.3, 0.315e-3 },
            {  95.0, 961.9, 0.297e-3 },
            { 100.0, 958.4, 0.282e-3 }
        };

        /// <summary>
        /// Returns water properties at the given temperature. Temperatures outside
        /// 0..100 degC are clamped to that range.
        /// </summary>
        public static FluidProperties AtTemperature(double temperatureC)
        {
            if (double.IsNaN(temperatureC)) temperatureC = 20.0;
            if (temperatureC < MinTemperatureC) temperatureC = MinTemperatureC;
            if (temperatureC > MaxTemperatureC) temperatureC = MaxTemperatureC;

            int rows = Table.GetLength(0);
            for (int i = 0; i < rows - 1; i++)
            {
                double t0 = Table[i, 0];
                double t1 = Table[i + 1, 0];
                if (temperatureC >= t0 && temperatureC <= t1)
                {
                    double f = (t1 > t0) ? (temperatureC - t0) / (t1 - t0) : 0.0;
                    double density = Table[i, 1] + f * (Table[i + 1, 1] - Table[i, 1]);
                    double dynamicViscosity = Table[i, 2] + f * (Table[i + 1, 2] - Table[i, 2]);
                    return new FluidProperties(density, dynamicViscosity / density);
                }
            }

            // Exact upper bound (loop above returns for the last interval as well).
            double lastDensity = Table[rows - 1, 1];
            double lastViscosity = Table[rows - 1, 2];
            return new FluidProperties(lastDensity, lastViscosity / lastDensity);
        }

        /// <summary>True when the temperature lies within the tabulated range.</summary>
        public static bool IsSupported(double temperatureC)
        {
            return temperatureC >= MinTemperatureC && temperatureC <= MaxTemperatureC;
        }
    }
}
