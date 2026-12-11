using System;
using System.Collections.Generic;
using System.Text;

namespace MepResizer.Core.Hydraulics
{
    /// <summary>How the pressure loss of a fitting or valve is defined.</summary>
    public enum FittingLossMethod
    {
        /// <summary>No loss data.</summary>
        None = 0,

        /// <summary>Loss coefficient K: dP = K rho v^2 / 2.</summary>
        Coefficient = 1,

        /// <summary>Valve flow coefficient Cv (US gpm at 1 psi): dP = SG (Q / Cv)^2.</summary>
        Cv = 2,

        /// <summary>The family refers to a K table; the add-in cannot read it.</summary>
        Table = 3,

        /// <summary>The family uses a specific loss; the add-in cannot evaluate it.</summary>
        SpecificLoss = 4
    }

    /// <summary>Where the loss used for a fitting or valve came from.</summary>
    public enum FittingLossSource
    {
        /// <summary>No loss data: the item contributes nothing and the run gets the allowance.</summary>
        None = 0,

        /// <summary>The K or Cv defined in the family.</summary>
        Family = 1,

        /// <summary>A typical value from the built-in table.</summary>
        Typical = 2
    }

    /// <summary>Loss data of one fitting or valve.</summary>
    public sealed class FittingLossData
    {
        public FittingLossMethod Method { get; set; }

        /// <summary>Loss coefficient K (used when <see cref="Method"/> is Coefficient).</summary>
        public double Coefficient { get; set; }

        /// <summary>Valve flow coefficient Cv (used when <see cref="Method"/> is Cv).</summary>
        public double Cv { get; set; }

        /// <summary>Short description, for example "gate valve, fully open".</summary>
        public string Label { get; set; }

        public static FittingLossData FromCoefficient(double coefficient, string label = null)
        {
            return new FittingLossData
            {
                Method = FittingLossMethod.Coefficient,
                Coefficient = coefficient,
                Label = label
            };
        }

        public static FittingLossData FromCv(double cv, string label = null)
        {
            return new FittingLossData
            {
                Method = FittingLossMethod.Cv,
                Cv = cv,
                Label = label
            };
        }
    }

    /// <summary>The pressure loss calculated for one fitting or valve.</summary>
    public sealed class FittingLoss
    {
        public double LossPa { get; internal set; }
        public double Velocity { get; internal set; }
        public FittingLossMethod Method { get; internal set; }
        public FittingLossSource Source { get; internal set; }
        public double Coefficient { get; internal set; }
        public double Cv { get; internal set; }
        public string Label { get; internal set; }

        /// <summary>
        /// Set when the family defines a loss the add-in cannot evaluate (a table or a
        /// specific loss) and a typical value was used instead.
        /// </summary>
        public FittingLossMethod FamilyMethodNotEvaluated { get; internal set; }
    }

    /// <summary>Pressure loss of fittings and valves.</summary>
    public static class FittingLossCalculator
    {
        private const double PsiToPa = 6894.757293168;
        private const double CubicMetersPerSecondToGpm = 15850.323141489;

        /// <summary>
        /// dP = CvFactor * SG * Q^2 / Cv^2, with Q in m3/s: the valve equation
        /// dP[psi] = SG (Q[gpm] / Cv)^2 converted to pascals.
        /// </summary>
        public static readonly double CvFactor = PsiToPa * CubicMetersPerSecondToGpm * CubicMetersPerSecondToGpm;

        /// <summary>dP = K rho v^2 / 2, in Pa.</summary>
        public static double FromCoefficient(double coefficient, double densityKgPerM3, double velocity)
        {
            return 0.5 * coefficient * densityKgPerM3 * velocity * velocity;
        }

        /// <summary>dP = SG (Q / Cv)^2 in US units, converted to Pa. Q in m3/s.</summary>
        public static double FromCv(double cv, double flowM3s, double densityKgPerM3)
        {
            if (!(cv > 0.0)) return 0.0;
            double q = Math.Abs(flowM3s);
            double specificGravity = densityKgPerM3 / 1000.0;
            return CvFactor * specificGravity * q * q / (cv * cv);
        }

        /// <summary>
        /// Calculates the loss of one fitting or valve. The family data is used when it
        /// holds a K or a Cv; otherwise the typical value is used when there is one.
        /// </summary>
        public static FittingLoss Calculate(
            FittingLossData family,
            FittingLossData typical,
            double flowM3s,
            double innerDiameterM,
            double densityKgPerM3)
        {
            return CalculateAtVelocity(family, typical, flowM3s,
                HydraulicCalculator.Velocity(flowM3s, innerDiameterM), densityKgPerM3);
        }

        /// <summary>
        /// Calculates the loss of one fitting, valve, damper or air terminal at a known
        /// mean velocity (used for ducts, whose velocity follows from the cross-section).
        /// </summary>
        public static FittingLoss CalculateAtVelocity(
            FittingLossData family,
            FittingLossData typical,
            double flowM3s,
            double velocity,
            double densityKgPerM3)
        {
            var result = new FittingLoss { Label = string.Empty };
            result.Velocity = velocity;

            if (family != null)
            {
                if (family.Method == FittingLossMethod.Coefficient && family.Coefficient > 0.0)
                {
                    result.Method = FittingLossMethod.Coefficient;
                    result.Source = FittingLossSource.Family;
                    result.Coefficient = family.Coefficient;
                    result.Label = family.Label ?? string.Empty;
                    result.LossPa = FromCoefficient(family.Coefficient, densityKgPerM3, velocity);
                    return result;
                }

                if (family.Method == FittingLossMethod.Cv && family.Cv > 0.0)
                {
                    result.Method = FittingLossMethod.Cv;
                    result.Source = FittingLossSource.Family;
                    result.Cv = family.Cv;
                    result.Label = family.Label ?? string.Empty;
                    result.LossPa = FromCv(family.Cv, flowM3s, densityKgPerM3);
                    return result;
                }

                if (family.Method == FittingLossMethod.Table || family.Method == FittingLossMethod.SpecificLoss)
                    result.FamilyMethodNotEvaluated = family.Method;
            }

            if (typical != null && typical.Method == FittingLossMethod.Coefficient && typical.Coefficient >= 0.0)
            {
                result.Method = FittingLossMethod.Coefficient;
                result.Source = FittingLossSource.Typical;
                result.Coefficient = typical.Coefficient;
                result.Label = typical.Label ?? string.Empty;
                result.LossPa = FromCoefficient(typical.Coefficient, densityKgPerM3, velocity);
                return result;
            }

            result.Method = FittingLossMethod.None;
            result.Source = FittingLossSource.None;
            return result;
        }
    }

    /// <summary>
    /// Typical loss coefficients (K) for common fittings, valves and dampers, fully open.
    /// They are used when the family carries no loss data of its own. The names are matched
    /// in English, on the family name and the type name.
    /// </summary>
    public static class TypicalFittingLosses
    {
        private sealed class Entry
        {
            public string[] Tokens;
            public double Coefficient;
            public string Label;
        }

        private static readonly Entry[] Entries =
        {
            EntryOf(0.05, "ball valve, fully open", "ball", "valve"),
            EntryOf(0.20, "gate valve, fully open", "gate", "valve"),
            EntryOf(10.0, "globe valve, fully open", "globe", "valve"),
            EntryOf(0.80, "butterfly valve, fully open", "butterfly", "valve"),
            EntryOf(2.00, "swing check valve", "check", "valve"),
            EntryOf(0.40, "plug valve, fully open", "plug", "valve"),
            EntryOf(2.30, "diaphragm valve, fully open", "diaphragm", "valve"),
            EntryOf(2.00, "strainer", "strainer"),
            EntryOf(0.40, "45 degree elbow", "elbow", "45"),
            EntryOf(0.90, "90 degree elbow", "elbow"),
            EntryOf(1.00, "tee, branch flow", "tee"),
            EntryOf(1.00, "cross, branch flow", "cross"),
            EntryOf(0.50, "reducer", "reducer"),
            EntryOf(0.08, "union", "union"),
            EntryOf(0.08, "coupling", "coupling"),
            EntryOf(0.06, "flange pair", "flange"),

            // Duct items. They come last so that the pipe entries are matched first.
            EntryOf(0.20, "damper, fully open", "damper"),
            EntryOf(0.50, "transition", "transition"),
            EntryOf(3.00, "silencer (varies widely; set the loss in the family when known)", "silencer"),
            EntryOf(3.00, "sound attenuator (varies widely; set the loss in the family when known)", "attenuator")
        };

        /// <summary>
        /// Returns the typical loss coefficient for an item with the given family and type
        /// name, or false when the item is not recognised.
        /// </summary>
        public static bool TryGetCoefficient(string familyName, string typeName, out double coefficient, out string label)
        {
            HashSet<string> tokens = Tokenize(familyName);
            foreach (string token in Tokenize(typeName)) tokens.Add(token);

            foreach (Entry entry in Entries)
            {
                bool matches = true;
                foreach (string token in entry.Tokens)
                {
                    if (tokens.Contains(token)) continue;
                    matches = false;
                    break;
                }

                if (!matches) continue;

                coefficient = entry.Coefficient;
                label = entry.Label;
                return true;
            }

            coefficient = 0.0;
            label = null;
            return false;
        }

        /// <summary>The typical loss data for an item, or null when it is not recognised.</summary>
        public static FittingLossData Suggest(string familyName, string typeName)
        {
            double coefficient;
            string label;
            if (!TryGetCoefficient(familyName, typeName, out coefficient, out label)) return null;
            return FittingLossData.FromCoefficient(coefficient, label);
        }

        private static Entry EntryOf(double coefficient, string label, params string[] tokens)
        {
            return new Entry { Coefficient = coefficient, Label = label, Tokens = tokens };
        }

        /// <summary>
        /// Splits a name into lower-case words. Letters that start a new word in
        /// "CamelCase" and every character that is not a letter or a digit end a word, so
        /// "M_Pipe GateValve - DN50" yields m, pipe, gate, valve, dn50.
        /// </summary>
        private static HashSet<string> Tokenize(string text)
        {
            var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text)) return tokens;

            var word = new StringBuilder();
            bool previousWasLower = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (!char.IsLetterOrDigit(c))
                {
                    Flush(word, tokens);
                    previousWasLower = false;
                    continue;
                }

                if (char.IsUpper(c) && previousWasLower) Flush(word, tokens);
                word.Append(char.ToLowerInvariant(c));
                previousWasLower = char.IsLower(c) || char.IsDigit(c);
            }

            Flush(word, tokens);
            return tokens;
        }

        private static void Flush(StringBuilder word, HashSet<string> tokens)
        {
            if (word.Length == 0) return;
            tokens.Add(word.ToString());
            word.Length = 0;
        }
    }
}
