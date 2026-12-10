using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MepResizer.Core.Hydraulics
{
    /// <summary>
    /// Reads a pipe size written as text, as it appears in type names and size parameters:
    /// "DN50", "50 mm", "2\"", "1-1/2\"", "3/4 in", "50A".
    /// </summary>
    public static class PipeSizeText
    {
        private const double MinSizeM = 0.003;
        private const double MaxSizeM = 3.0;

        private static readonly Regex DnPattern =
            new Regex(@"DN\s*(\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase);

        private static readonly Regex MetricPattern =
            new Regex(@"(?<n>\d+\s+\d+/\d+|\d+-\d+/\d+|\d+/\d+|\d+(?:[.,]\d+)?)\s*(?<u>mm|millimet(?:er|re)s?|cm|centimet(?:er|re)s?|m(?![a-z]))",
                RegexOptions.IgnoreCase);

        private static readonly Regex InchPattern =
            new Regex(@"(?<n>\d+\s+\d+/\d+|\d+-\d+/\d+|\d+/\d+|\d+(?:[.,]\d+)?)\s*(?:""|''|\bin\b|\binch(?:es)?\b)",
                RegexOptions.IgnoreCase);

        private static readonly Regex JisPattern =
            new Regex(@"(?<n>\d+(?:[.,]\d+)?)\s*A\b");

        private static readonly Regex NumberPattern =
            new Regex(@"\d+(?:[.,]\d+)?");

        /// <summary>
        /// Parses a size with an explicit unit or DN prefix. A bare number is not a size,
        /// because it could be millimetres or inches; use <see cref="TryParseBareNumber"/>
        /// and a known scale for those.
        /// </summary>
        public static bool TryParse(string text, out double meters)
        {
            meters = 0.0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            Match match = DnPattern.Match(text);
            if (match.Success && InRange(TryNumber(match.Groups[1].Value) / 1000.0, out meters)) return true;

            match = MetricPattern.Match(text);
            if (match.Success)
            {
                double value = TryNumber(match.Groups["n"].Value);
                string unit = match.Groups["u"].Value.ToLowerInvariant();
                double scale = unit.StartsWith("c", StringComparison.Ordinal) ? 0.01 : 0.001;
                if (InRange(value * scale, out meters)) return true;
            }

            match = InchPattern.Match(text);
            if (match.Success && InRange(TryNumber(match.Groups["n"].Value) * 0.0254, out meters)) return true;

            match = JisPattern.Match(text);
            if (match.Success && InRange(TryNumber(match.Groups[1].Value) / 1000.0, out meters)) return true;

            meters = 0.0;
            return false;
        }

        /// <summary>
        /// True when the text is a single number without any unit, for example "50" or
        /// "2". The caller supplies the scale (metres per unit).
        /// </summary>
        public static bool TryParseBareNumber(string text, out double number)
        {
            number = 0.0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string trimmed = text.Trim();
            if (DnPattern.IsMatch(trimmed) || MetricPattern.IsMatch(trimmed) ||
                InchPattern.IsMatch(trimmed) || JisPattern.IsMatch(trimmed))
                return false;

            MatchCollection numbers = NumberPattern.Matches(trimmed);
            if (numbers.Count != 1) return false;

            double value = TryNumber(numbers[0].Value);
            if (double.IsNaN(value) || value <= 0.0) return false;

            number = value;
            return true;
        }

        private static bool InRange(double candidate, out double meters)
        {
            if (double.IsNaN(candidate) || candidate < MinSizeM || candidate > MaxSizeM)
            {
                meters = 0.0;
                return false;
            }

            meters = candidate;
            return true;
        }

        /// <summary>
        /// Reads "2", "2.5", "2,5", "3/4", "1-1/2" and "1 1/2". Returns NaN when the text
        /// is not a number.
        /// </summary>
        private static double TryNumber(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return double.NaN;

            string value = text.Trim().Replace(',', '.');
            double total = 0.0;
            bool any = false;

            foreach (string part in value.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int slash = part.IndexOf('/');
                if (slash > 0)
                {
                    double numerator;
                    double denominator;
                    if (!double.TryParse(part.Substring(0, slash), NumberStyles.Float, CultureInfo.InvariantCulture, out numerator) ||
                        !double.TryParse(part.Substring(slash + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out denominator) ||
                        !(denominator > 0.0))
                        return double.NaN;

                    total += numerator / denominator;
                    any = true;
                    continue;
                }

                double number;
                if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return double.NaN;
                total += number;
                any = true;
            }

            return any ? total : double.NaN;
        }
    }
}
