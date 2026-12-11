using System;
using System.Globalization;

namespace MepResizer.Core.Rules
{
    public enum UnitSystem
    {
        SI = 0,
        Imperial = 1
    }

    public enum FlowUnit
    {
        LitersPerSecond = 0,
        CubicMetersPerHour = 1,
        UsGallonsPerMinute = 2
    }

    public enum VelocityUnit
    {
        MetersPerSecond = 0,
        FeetPerSecond = 1
    }

    public enum GradientUnit
    {
        PascalsPerMeter = 0,
        MetersPer100M = 1,
        FeetPer100Ft = 2,
        PsiPer100Ft = 3,

        /// <summary>Inches of water gauge per 100 ft, the usual imperial unit for duct friction.</summary>
        InchesOfWaterPer100Ft = 4
    }

    public enum PressureUnit
    {
        Kilopascals = 0,
        MetersOfWater = 1,
        FeetOfWater = 2,
        Psi = 3,

        /// <summary>Pascals, the usual metric unit for duct pressure.</summary>
        Pascals = 4,

        /// <summary>Inches of water gauge, the usual imperial unit for duct pressure.</summary>
        InchesOfWater = 5
    }

    public enum LengthUnit
    {
        Millimeters = 0,
        Meters = 1,
        Feet = 2,
        Inches = 3
    }

    public enum TemperatureUnit
    {
        Celsius = 0,
        Fahrenheit = 1
    }

    public enum DensityUnit
    {
        KilogramsPerCubicMeter = 0,
        PoundsPerCubicFoot = 1
    }

    public enum ViscosityUnit
    {
        SquareMillimetersPerSecond = 0,
        SquareFeetPerSecond = 1
    }

    public enum RoughnessUnit
    {
        Millimeters = 0,
        Inches = 1
    }

    /// <summary>
    /// Conversions between the units shown in the user interface and the SI units used
    /// internally (m3/s, m/s, Pa/m, Pa, m, degC, kg/m3, m2/s, mm).
    /// "Metres of water" style units are expressed as head of the actual fluid, so they
    /// need the fluid density.
    /// </summary>
    public static class UnitConverter
    {
        public const double Foot = 0.3048;
        public const double Inch = 0.0254;
        public const double UsGallon = 0.003785411784;
        public const double Psi = 6894.757293168;
        public const double PoundsPerCubicFoot = 16.01846337396014;
        public const double Gravity = 9.80665;

        /// <summary>One inch of water gauge at 4 degrees Celsius, in pascals.</summary>
        public const double InchOfWater = 249.0889;

        // ---- flow -------------------------------------------------------------------

        public static double FlowToSi(double value, FlowUnit unit)
        {
            switch (unit)
            {
                case FlowUnit.LitersPerSecond: return value * 0.001;
                case FlowUnit.CubicMetersPerHour: return value / 3600.0;
                case FlowUnit.UsGallonsPerMinute: return value * UsGallon / 60.0;
                default: throw new ArgumentOutOfRangeException(nameof(unit));
            }
        }

        public static double FlowFromSi(double m3PerS, FlowUnit unit)
        {
            switch (unit)
            {
                case FlowUnit.LitersPerSecond: return m3PerS * 1000.0;
                case FlowUnit.CubicMetersPerHour: return m3PerS * 3600.0;
                case FlowUnit.UsGallonsPerMinute: return m3PerS * 60.0 / UsGallon;
                default: throw new ArgumentOutOfRangeException(nameof(unit));
            }
        }

        public static string Symbol(FlowUnit unit)
        {
            switch (unit)
            {
                case FlowUnit.LitersPerSecond: return "L/s";
                case FlowUnit.CubicMetersPerHour: return "m\u00B3/h";
                case FlowUnit.UsGallonsPerMinute: return "gpm";
                default: return string.Empty;
            }
        }

        // ---- velocity ---------------------------------------------------------------

        public static double VelocityToSi(double value, VelocityUnit unit)
        {
            return unit == VelocityUnit.FeetPerSecond ? value * Foot : value;
        }

        public static double VelocityFromSi(double mPerS, VelocityUnit unit)
        {
            return unit == VelocityUnit.FeetPerSecond ? mPerS / Foot : mPerS;
        }

        public static double? VelocityFromSi(double? mPerS, VelocityUnit unit)
        {
            return mPerS.HasValue ? VelocityFromSi(mPerS.Value, unit) : (double?)null;
        }

        public static string Symbol(VelocityUnit unit)
        {
            return unit == VelocityUnit.FeetPerSecond ? "ft/s" : "m/s";
        }

        // ---- head-loss gradient -----------------------------------------------------

        public static double GradientToSi(double value, GradientUnit unit, double densityKgPerM3)
        {
            switch (unit)
            {
                case GradientUnit.PascalsPerMeter:
                    return value;
                case GradientUnit.MetersPer100M:
                case GradientUnit.FeetPer100Ft:
                    // head per 100 length units is dimensionless: ft/100ft == m/100m
                    return value / 100.0 * densityKgPerM3 * Gravity;
                case GradientUnit.PsiPer100Ft:
                    return value * Psi / (100.0 * Foot);
                case GradientUnit.InchesOfWaterPer100Ft:
                    return value * InchOfWater / (100.0 * Foot);
                default:
                    throw new ArgumentOutOfRangeException(nameof(unit));
            }
        }

        public static double GradientFromSi(double paPerM, GradientUnit unit, double densityKgPerM3)
        {
            switch (unit)
            {
                case GradientUnit.PascalsPerMeter:
                    return paPerM;
                case GradientUnit.MetersPer100M:
                case GradientUnit.FeetPer100Ft:
                    return paPerM / (densityKgPerM3 * Gravity) * 100.0;
                case GradientUnit.PsiPer100Ft:
                    return paPerM * (100.0 * Foot) / Psi;
                case GradientUnit.InchesOfWaterPer100Ft:
                    return paPerM * (100.0 * Foot) / InchOfWater;
                default:
                    throw new ArgumentOutOfRangeException(nameof(unit));
            }
        }

        public static double? GradientFromSi(double? paPerM, GradientUnit unit, double densityKgPerM3)
        {
            return paPerM.HasValue ? GradientFromSi(paPerM.Value, unit, densityKgPerM3) : (double?)null;
        }

        public static string Symbol(GradientUnit unit)
        {
            switch (unit)
            {
                case GradientUnit.PascalsPerMeter: return "Pa/m";
                case GradientUnit.MetersPer100M: return "m/100 m";
                case GradientUnit.FeetPer100Ft: return "ft/100 ft";
                case GradientUnit.PsiPer100Ft: return "psi/100 ft";
                case GradientUnit.InchesOfWaterPer100Ft: return "in. w.g./100 ft";
                default: return string.Empty;
            }
        }

        // ---- pressure ---------------------------------------------------------------

        public static double PressureToSi(double value, PressureUnit unit, double densityKgPerM3)
        {
            switch (unit)
            {
                case PressureUnit.Kilopascals: return value * 1000.0;
                case PressureUnit.MetersOfWater: return value * densityKgPerM3 * Gravity;
                case PressureUnit.FeetOfWater: return value * Foot * densityKgPerM3 * Gravity;
                case PressureUnit.Psi: return value * Psi;
                case PressureUnit.Pascals: return value;
                case PressureUnit.InchesOfWater: return value * InchOfWater;
                default: throw new ArgumentOutOfRangeException(nameof(unit));
            }
        }

        public static double PressureFromSi(double pa, PressureUnit unit, double densityKgPerM3)
        {
            switch (unit)
            {
                case PressureUnit.Kilopascals: return pa / 1000.0;
                case PressureUnit.MetersOfWater: return pa / (densityKgPerM3 * Gravity);
                case PressureUnit.FeetOfWater: return pa / (Foot * densityKgPerM3 * Gravity);
                case PressureUnit.Psi: return pa / Psi;
                case PressureUnit.Pascals: return pa;
                case PressureUnit.InchesOfWater: return pa / InchOfWater;
                default: throw new ArgumentOutOfRangeException(nameof(unit));
            }
        }

        public static double? PressureFromSi(double? pa, PressureUnit unit, double densityKgPerM3)
        {
            return pa.HasValue ? PressureFromSi(pa.Value, unit, densityKgPerM3) : (double?)null;
        }

        public static string Symbol(PressureUnit unit)
        {
            switch (unit)
            {
                case PressureUnit.Kilopascals: return "kPa";
                case PressureUnit.MetersOfWater: return "m H\u2082O";
                case PressureUnit.FeetOfWater: return "ft H\u2082O";
                case PressureUnit.Psi: return "psi";
                case PressureUnit.Pascals: return "Pa";
                case PressureUnit.InchesOfWater: return "in. w.g.";
                default: return string.Empty;
            }
        }

        // ---- length -----------------------------------------------------------------

        public static double LengthToSi(double value, LengthUnit unit)
        {
            switch (unit)
            {
                case LengthUnit.Millimeters: return value * 0.001;
                case LengthUnit.Meters: return value;
                case LengthUnit.Feet: return value * Foot;
                case LengthUnit.Inches: return value * Inch;
                default: throw new ArgumentOutOfRangeException(nameof(unit));
            }
        }

        public static double LengthFromSi(double metres, LengthUnit unit)
        {
            switch (unit)
            {
                case LengthUnit.Millimeters: return metres * 1000.0;
                case LengthUnit.Meters: return metres;
                case LengthUnit.Feet: return metres / Foot;
                case LengthUnit.Inches: return metres / Inch;
                default: throw new ArgumentOutOfRangeException(nameof(unit));
            }
        }

        public static string Symbol(LengthUnit unit)
        {
            switch (unit)
            {
                case LengthUnit.Millimeters: return "mm";
                case LengthUnit.Meters: return "m";
                case LengthUnit.Feet: return "ft";
                case LengthUnit.Inches: return "in";
                default: return string.Empty;
            }
        }

        // ---- temperature ------------------------------------------------------------

        public static double TemperatureToCelsius(double value, TemperatureUnit unit)
        {
            return unit == TemperatureUnit.Fahrenheit ? (value - 32.0) * 5.0 / 9.0 : value;
        }

        public static double TemperatureFromCelsius(double celsius, TemperatureUnit unit)
        {
            return unit == TemperatureUnit.Fahrenheit ? celsius * 9.0 / 5.0 + 32.0 : celsius;
        }

        public static string Symbol(TemperatureUnit unit)
        {
            return unit == TemperatureUnit.Fahrenheit ? "\u00B0F" : "\u00B0C";
        }

        // ---- density ----------------------------------------------------------------

        public static double DensityToSi(double value, DensityUnit unit)
        {
            return unit == DensityUnit.PoundsPerCubicFoot ? value * PoundsPerCubicFoot : value;
        }

        public static double DensityFromSi(double kgPerM3, DensityUnit unit)
        {
            return unit == DensityUnit.PoundsPerCubicFoot ? kgPerM3 / PoundsPerCubicFoot : kgPerM3;
        }

        public static string Symbol(DensityUnit unit)
        {
            return unit == DensityUnit.PoundsPerCubicFoot ? "lb/ft\u00B3" : "kg/m\u00B3";
        }

        // ---- kinematic viscosity ----------------------------------------------------

        public static double ViscosityToSi(double value, ViscosityUnit unit)
        {
            return unit == ViscosityUnit.SquareFeetPerSecond ? value * Foot * Foot : value * 1e-6;
        }

        public static double ViscosityFromSi(double m2PerS, ViscosityUnit unit)
        {
            return unit == ViscosityUnit.SquareFeetPerSecond ? m2PerS / (Foot * Foot) : m2PerS * 1e6;
        }

        public static string Symbol(ViscosityUnit unit)
        {
            return unit == ViscosityUnit.SquareFeetPerSecond ? "ft\u00B2/s" : "mm\u00B2/s";
        }

        // ---- roughness --------------------------------------------------------------

        public static double RoughnessToMm(double value, RoughnessUnit unit)
        {
            return unit == RoughnessUnit.Inches ? value * Inch * 1000.0 : value;
        }

        public static double RoughnessFromMm(double mm, RoughnessUnit unit)
        {
            return unit == RoughnessUnit.Inches ? mm / (Inch * 1000.0) : mm;
        }

        public static string Symbol(RoughnessUnit unit)
        {
            return unit == RoughnessUnit.Inches ? "in" : "mm";
        }

        // ---- defaults per unit system -----------------------------------------------

        public static FlowUnit DefaultFlowUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? FlowUnit.UsGallonsPerMinute : FlowUnit.LitersPerSecond;
        }

        public static VelocityUnit DefaultVelocityUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? VelocityUnit.FeetPerSecond : VelocityUnit.MetersPerSecond;
        }

        public static GradientUnit DefaultGradientUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? GradientUnit.FeetPer100Ft : GradientUnit.PascalsPerMeter;
        }

        public static PressureUnit DefaultPressureUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? PressureUnit.Psi : PressureUnit.Kilopascals;
        }

        /// <summary>
        /// Pressure unit for air: pascals or inches of water gauge. They do not depend on
        /// the density of the fluid.
        /// </summary>
        public static PressureUnit DefaultDuctPressureUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? PressureUnit.InchesOfWater : PressureUnit.Pascals;
        }

        /// <summary>Friction unit for air: pascals per metre or inches of water gauge per 100 ft.</summary>
        public static GradientUnit DefaultDuctGradientUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? GradientUnit.InchesOfWaterPer100Ft : GradientUnit.PascalsPerMeter;
        }

        public static LengthUnit DefaultLengthUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? LengthUnit.Inches : LengthUnit.Millimeters;
        }

        public static TemperatureUnit DefaultTemperatureUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? TemperatureUnit.Fahrenheit : TemperatureUnit.Celsius;
        }

        public static DensityUnit DefaultDensityUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? DensityUnit.PoundsPerCubicFoot : DensityUnit.KilogramsPerCubicMeter;
        }

        public static ViscosityUnit DefaultViscosityUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? ViscosityUnit.SquareFeetPerSecond : ViscosityUnit.SquareMillimetersPerSecond;
        }

        public static RoughnessUnit DefaultRoughnessUnit(UnitSystem system)
        {
            return system == UnitSystem.Imperial ? RoughnessUnit.Inches : RoughnessUnit.Millimeters;
        }

        // ---- text helpers -----------------------------------------------------------

        /// <summary>
        /// Parses a number typed by the user. The text may carry a unit after a space
        /// (for example "12.5 L/s").
        ///
        /// Decimal separators are accepted in either style: "1.5" and "1,5" both mean one and
        /// a half. Digits grouped in threes in the user's own culture are read as thousands
        /// ("1,000" is one thousand where "." is the decimal separator), but only when the
        /// grouping is well formed, so "1,5" is never mistaken for fifteen.
        ///
        /// Returns false for empty or non-numeric input.
        /// </summary>
        public static bool TryParseNumber(string text, out double value)
        {
            value = 0.0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string trimmed = text.Trim();

            if (TryParseCore(trimmed, out value)) return true;

            int space = trimmed.IndexOf(' ');
            if (space > 0)
                return TryParseCore(trimmed.Substring(0, space).Trim(), out value);

            return false;
        }

        private static bool TryParseCore(string text, out double value)
        {
            value = 0.0;
            if (text.Length == 0) return false;

            NumberFormatInfo format = CultureInfo.CurrentCulture.NumberFormat;
            char decimalSeparator = Single(format.NumberDecimalSeparator, '.');
            char groupSeparator = Single(format.NumberGroupSeparator, ',');

            // 1. The user's own culture, when the digits are grouped correctly.
            if (LooksGrouped(text, groupSeparator, decimalSeparator) &&
                double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
                return true;

            // 2. A plain number with a decimal point.
            const NumberStyles plain = NumberStyles.Float & ~NumberStyles.AllowThousands;
            if (double.TryParse(text, plain, CultureInfo.InvariantCulture, out value)) return true;

            // 3. A plain number with a decimal comma.
            if (text.IndexOf(',') >= 0 && text.IndexOf('.') < 0)
            {
                string normalized = text.Replace(',', '.');
                if (double.TryParse(normalized, plain, CultureInfo.InvariantCulture, out value)) return true;
            }

            value = 0.0;
            return false;
        }

        private static char Single(string separator, char fallback)
        {
            return separator != null && separator.Length == 1 ? separator[0] : fallback;
        }

        /// <summary>
        /// True when every group separator in the text sits between well-formed groups of
        /// digits (1..3 digits, then groups of exactly 3), or when there is none.
        /// </summary>
        private static bool LooksGrouped(string text, char groupSeparator, char decimalSeparator)
        {
            if (groupSeparator == decimalSeparator) return true;

            int decimalIndex = text.IndexOf(decimalSeparator);
            string integerPart = decimalIndex >= 0 ? text.Substring(0, decimalIndex) : text;
            if (integerPart.IndexOf(groupSeparator) < 0) return true;
            if (decimalIndex >= 0 && text.IndexOf(groupSeparator, decimalIndex) >= 0) return false;

            string[] groups = integerPart.Split(groupSeparator);
            if (groups.Length < 2) return true;

            string first = groups[0];
            if (first.Length > 0 && (first[0] == '-' || first[0] == '+')) first = first.Substring(1);
            if (first.Length == 0 || first.Length > 3 || first == "0") return false;
            if (!IsDigits(first)) return false;

            for (int i = 1; i < groups.Length; i++)
            {
                if (groups[i].Length != 3 || !IsDigits(groups[i])) return false;
            }

            return true;
        }

        private static bool IsDigits(string text)
        {
            foreach (char c in text)
            {
                if (!char.IsDigit(c)) return false;
            }

            return true;
        }

        /// <summary>Formats a number for display with at most the given number of decimals.</summary>
        public static string FormatNumber(double value, int decimals)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return "-";
            if (decimals < 0) decimals = 0;
            if (decimals > 15) decimals = 15;
            string format = decimals == 0 ? "0" : "0." + new string('#', decimals);
            return value.ToString(format, CultureInfo.CurrentCulture);
        }

        /// <summary>Formats a number together with its unit, for example "1.25 L/s".</summary>
        public static string FormatWithUnit(double value, int decimals, string symbol)
        {
            string number = FormatNumber(value, decimals);
            return string.IsNullOrEmpty(symbol) ? number : number + " " + symbol;
        }
    }
}
