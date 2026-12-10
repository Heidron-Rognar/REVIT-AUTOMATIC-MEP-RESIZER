using Autodesk.Revit.DB;

namespace MepResizer.Revit
{
    /// <summary>
    /// Conversions between Revit's internal units and the SI units used by the core library.
    /// </summary>
    internal static class RevitUnits
    {
        public static double ToMeters(double feet)
        {
            return UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Meters);
        }

        public static double ToFeet(double meters)
        {
            return UnitUtils.ConvertToInternalUnits(meters, UnitTypeId.Meters);
        }

        public static double FlowToSi(double internalFlow)
        {
            return UnitUtils.ConvertFromInternalUnits(internalFlow, UnitTypeId.CubicMetersPerSecond);
        }

        public static double FlowToInternal(double cubicMetersPerSecond)
        {
            return UnitUtils.ConvertToInternalUnits(cubicMetersPerSecond, UnitTypeId.CubicMetersPerSecond);
        }

        public static double VelocityToInternal(double metersPerSecond)
        {
            return UnitUtils.ConvertToInternalUnits(metersPerSecond, UnitTypeId.MetersPerSecond);
        }

        public static double PressureToInternal(double pascals)
        {
            return UnitUtils.ConvertToInternalUnits(pascals, UnitTypeId.Pascals);
        }
    }
}
