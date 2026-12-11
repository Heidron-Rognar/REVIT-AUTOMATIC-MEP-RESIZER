using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MepResizer.Core.Hydraulics
{
    /// <summary>
    /// Reads a duct size written as text, as it appears in type names and size parameters:
    /// "600x400", "600 x 400 mm", "24x12\"", "\u00D8400", "dia. 400 mm", "400 dia", "400 mm".
    /// A pair of numbers is a rectangular (or oval) duct; a single number is a round duct.
    /// A pair may be found anywhere in the text (a type name, for example); a single
    /// number must carry a diameter marker, a unit, or the caller's scale.
    /// </summary>
    public static class DuctSizeText
    {
        private const double MinSizeM = 0.02;
        private const double MaxSizeM = 6.0;

        private const string UnitPattern =
            "mm|millimet(?:er|re)s?|cm|centimet(?:er|re)s?|m(?![a-z])|\"|''|\\bin\\b|\\binch(?:es)?\\b";

        private static readonly Regex PairPattern = new Regex(
            "(?<a>\\d+(?:[.,]\\d+)?)\\s*[x\u00D7*]\\s*(?<b>\\d+(?:[.,]\\d+)?)\\s*(?<u>" + UnitPattern + ")?",
            RegexOptions.IgnoreCase);

        private static readonly Regex RoundPattern = new Regex(
            "(?:[\u00D8\u00F8\u03A6\u03C6]|dia(?:meter)?\\.?|d\\s*=)\\s*(?<n>\\d+(?:[.,]\\d+)?)\\s*(?<u>" + UnitPattern + ")?",
            RegexOptions.IgnoreCase);

        // The whole text is one number with a unit and/or a diameter marker: "400 mm",
        // "16 in", "400 dia". A number alone is ambiguous and needs the caller's scale.
        private static readonly Regex SinglePattern = new Regex(
            "^\\s*(?<n>\\d+(?:[.,]\\d+)?)\\s*(?:(?<u>" + UnitPattern + ")\\s*)?(?:dia(?:meter)?\\.?)?\\s*$",
            RegexOptions.IgnoreCase);

        private static readonly Regex BarePattern = new Regex(
            "^\\s*(?<n>\\d+(?:[.,]\\d+)?)\\s*$");

        private static readonly Regex BarePairPattern = new Regex(
            "^\\s*(?<a>\\d+(?:[.,]\\d+)?)\\s*[x\u00D7*]\\s*(?<b>\\d+(?:[.,]\\d+)?)\\s*$");

        /// <summary>
        /// Parses a size. A number without a unit is read with
        /// <paramref name="bareScaleM"/> (metres per unit, for example 0.001 for
        /// millimetres); without that scale such a text is not a size, because it could
        /// be millimetres or inches.
        /// </summary>
        public static bool TryParse(string text, double? bareScaleM, out DuctSize size)
        {
            size = null;
            if (string.IsNullOrWhiteSpace(text)) return false;

            Match match = PairPattern.Match(text);
            if (match.Success)
            {
                double scale;
                if (!Scale(match.Groups["u"].Value, bareScaleM, out scale)) return false;

                double a = Number(match.Groups["a"].Value) * scale;
                double b = Number(match.Groups["b"].Value) * scale;
                if (!InRange(a) || !InRange(b)) return false;

                size = DuctSize.Rectangular(a, b);
                return true;
            }

            match = RoundPattern.Match(text);
            if (match.Success)
            {
                double scale;
                if (!Scale(match.Groups["u"].Value, bareScaleM, out scale)) return false;

                double diameter = Number(match.Groups["n"].Value) * scale;
                if (!InRange(diameter)) return false;

                size = DuctSize.Round(diameter);
                return true;
            }

            match = SinglePattern.Match(text);
            if (match.Success)
            {
                string unit = match.Groups["u"].Success ? match.Groups["u"].Value : string.Empty;
                double scale;
                if (!Scale(unit, bareScaleM, out scale)) return false;

                double diameter = Number(match.Groups["n"].Value) * scale;
                if (!InRange(diameter)) return false;

                size = DuctSize.Round(diameter);
                return true;
            }

            return false;
        }

        /// <summary>
        /// True when the text is one number ("400") or two numbers joined by an x
        /// ("600x400"), without any unit. The caller supplies the scale (metres per unit).
        /// </summary>
        public static bool TryParseBareNumbers(string text, out double first, out double second, out bool isPair)
        {
            first = 0.0;
            second = 0.0;
            isPair = false;
            if (string.IsNullOrWhiteSpace(text)) return false;

            Match match = BarePairPattern.Match(text);
            if (match.Success)
            {
                first = Number(match.Groups["a"].Value);
                second = Number(match.Groups["b"].Value);
                isPair = true;
                return first > 0.0 && second > 0.0;
            }

            match = BarePattern.Match(text);
            if (!match.Success) return false;

            first = Number(match.Groups["n"].Value);
            second = first;
            return first > 0.0;
        }

        private static bool Scale(string unit, double? bareScaleM, out double scale)
        {
            scale = 0.0;
            if (!string.IsNullOrEmpty(unit))
            {
                string text = unit.ToLowerInvariant();
                if (text == "m")
                    scale = 1.0;
                else if (text.StartsWith("mm", StringComparison.Ordinal) || text.StartsWith("millimet", StringComparison.Ordinal))
                    scale = 0.001;
                else if (text.StartsWith("cm", StringComparison.Ordinal) || text.StartsWith("centimet", StringComparison.Ordinal))
                    scale = 0.01;
                else
                    scale = 0.0254;

                return true;
            }

            if (!bareScaleM.HasValue || !(bareScaleM.Value > 0.0)) return false;
            scale = bareScaleM.Value;
            return true;
        }

        private static bool InRange(double meters)
        {
            return !double.IsNaN(meters) && meters >= MinSizeM && meters <= MaxSizeM;
        }

        private static double Number(string text)
        {
            double value;
            if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return double.NaN;
            return value;
        }
    }
}
