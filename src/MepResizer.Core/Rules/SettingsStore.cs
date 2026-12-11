using System;
using System.Globalization;
using System.IO;
using System.Xml.Linq;
using MepResizer.Core.Hydraulics;

namespace MepResizer.Core.Rules
{
    /// <summary>
    /// Reads and writes the settings file. The file is plain XML so it can be copied between
    /// team members or kept under version control.
    /// </summary>
    public static class SettingsStore
    {
        public const string FileName = "settings.xml";

        /// <summary>Per-user settings file: %APPDATA%\MepResizer\settings.xml.</summary>
        public static string DefaultFilePath
        {
            get
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MepResizer");
                return Path.Combine(folder, FileName);
            }
        }

        /// <summary>
        /// Loads settings from the given file. A missing file yields the defaults. A damaged
        /// file yields the defaults as well, with a description of the problem in
        /// <paramref name="warning"/>.
        /// </summary>
        public static ResizerSettings Load(string path, out string warning)
        {
            warning = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return ResizerSettings.CreateDefault();

            try
            {
                XDocument document = XDocument.Load(path);
                XElement root = document.Root;
                if (root == null || root.Name != "MepResizerSettings")
                {
                    warning = "The settings file is not a MEP Resizer settings file. Default settings were loaded.";
                    return ResizerSettings.CreateDefault();
                }

                return Read(root);
            }
            catch (Exception ex)
            {
                warning = "The settings file could not be read (" + ex.Message + "). Default settings were loaded.";
                return ResizerSettings.CreateDefault();
            }
        }

        public static void Save(string path, ResizerSettings settings)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            string folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                Directory.CreateDirectory(folder);

            var document = new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                Write(settings));

            document.Save(path);
        }

        // ---- writing ----------------------------------------------------------------

        private static XElement Write(ResizerSettings settings)
        {
            var general = new XElement("General",
                new XAttribute("unitSystem", settings.UnitSystem.ToString()),
                new XAttribute("flowUnit", settings.FlowUnit.ToString()),
                new XAttribute("flowParameter", settings.FlowParameterName ?? string.Empty),
                new XAttribute("traversal", settings.Traversal.ToString()),
                new XAttribute("writeSharedParameters", settings.WriteSharedParameters ? "true" : "false"),
                new XAttribute("sharedParameterGroup", settings.SharedParameterGroup ?? string.Empty),
                new XAttribute("lastRuleSet", settings.LastRuleSetName ?? string.Empty));

            var ruleSets = new XElement("RuleSets");
            foreach (RuleSet set in settings.RuleSets)
                ruleSets.Add(WriteRuleSet(set));

            return new XElement("MepResizerSettings",
                new XAttribute("version", settings.Version),
                general,
                ruleSets);
        }

        private static XElement WriteRuleSet(RuleSet set)
        {
            var element = new XElement("RuleSet",
                new XAttribute("name", set.Name ?? string.Empty),
                new XAttribute("maxVelocity", Number(set.MaxVelocity)),
                new XAttribute("minVelocity", Number(set.MinVelocity)),
                new XAttribute("maxGradientPaPerM", Number(set.MaxGradientPaPerM)),
                new XAttribute("maxTotalHeadLossPa", Number(set.MaxTotalHeadLossPa)),
                new XAttribute("fittingAllowancePercent", Number(set.FittingAllowancePercent)),
                new XAttribute("useTypicalFittingLosses", set.UseTypicalFittingLosses ? "true" : "false"),
                new XAttribute("keepCompliantSizes", set.KeepCompliantSizes ? "true" : "false"),
                new XAttribute("loops", set.Loops.ToString()),
                new XAttribute("fluid", set.UseWater ? "Water" : "Custom"),
                new XAttribute("waterTemperatureC", Number(set.WaterTemperatureC)),
                new XAttribute("customDensityKgPerM3", Number(set.CustomDensityKgPerM3)),
                new XAttribute("customKinematicViscosityM2PerS", Number(set.CustomKinematicViscosityM2PerS)),
                new XAttribute("friction", set.FrictionModel.ToString()),
                new XAttribute("hazenWilliamsC", Number(set.HazenWilliamsC)),
                new XAttribute("roughnessMm", Number(set.RoughnessMm)),
                new XAttribute("systemFilter", set.SystemFilter ?? string.Empty),
                new XAttribute("pipeTypeFilter", set.PipeTypeFilter ?? string.Empty),
                new XAttribute("useFallbackSizeTable", set.UseFallbackSizeTable ? "true" : "false"));

            if (set.Ducts != null) element.Add(WriteDucts(set.Ducts));
            return element;
        }

        private static XElement WriteDucts(DuctRules ducts)
        {
            return new XElement("Ducts",
                new XAttribute("method", ducts.Method.ToString()),
                new XAttribute("targetVelocityMps", Number(ducts.TargetVelocityMps)),
                new XAttribute("targetFrictionPaPerM", Number(ducts.TargetFrictionPaPerM)),
                new XAttribute("maxAspectRatio", ducts.MaxAspectRatio),
                new XAttribute("airDensityKgPerM3", Number(ducts.AirDensityKgPerM3)),
                new XAttribute("airDynamicViscosityPaS", Number(ducts.AirDynamicViscosityPaS)),
                new XAttribute("roughnessMm", Number(ducts.RoughnessMm)),
                new XAttribute("keepCompliantSizes", ducts.KeepCompliantSizes ? "true" : "false"));
        }

        private static string Number(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Number(double? value)
        {
            return value.HasValue ? Number(value.Value) : string.Empty;
        }

        // ---- reading ----------------------------------------------------------------

        private static ResizerSettings Read(XElement root)
        {
            var settings = new ResizerSettings();
            settings.Version = ReadInt(root.Attribute("version"), ResizerSettings.CurrentVersion);

            XElement general = root.Element("General");
            if (general != null)
            {
                settings.UnitSystem = ReadEnum(general.Attribute("unitSystem"), UnitSystem.SI);
                settings.FlowUnit = ReadEnum(general.Attribute("flowUnit"), FlowUnit.LitersPerSecond);
                settings.FlowParameterName = ReadString(general.Attribute("flowParameter"), string.Empty);
                settings.Traversal = ReadEnum(general.Attribute("traversal"), TraversalMode.ConnectedRun);
                settings.WriteSharedParameters = ReadBool(general.Attribute("writeSharedParameters"), true);
                settings.SharedParameterGroup = ReadString(general.Attribute("sharedParameterGroup"), "MEP Resizer");
                settings.LastRuleSetName = ReadString(general.Attribute("lastRuleSet"), string.Empty);
            }

            XElement ruleSets = root.Element("RuleSets");
            if (ruleSets != null)
            {
                foreach (XElement element in ruleSets.Elements("RuleSet"))
                {
                    RuleSet set = ReadRuleSet(element);
                    if (set != null) settings.RuleSets.Add(set);
                }
            }

            if (settings.RuleSets.Count == 0)
            {
                foreach (RuleSet set in RuleSetPresets.CreateDefaults())
                    settings.RuleSets.Add(set);
            }

            if (settings.FindRuleSet(settings.LastRuleSetName) == null)
                settings.LastRuleSetName = settings.RuleSets[0].Name;

            return settings;
        }

        private static RuleSet ReadRuleSet(XElement element)
        {
            var set = new RuleSet();
            set.Name = ReadString(element.Attribute("name"), set.Name);
            set.MaxVelocity = ReadDouble(element.Attribute("maxVelocity"), set.MaxVelocity);
            set.MinVelocity = ReadNullableDouble(element.Attribute("minVelocity"));
            set.MaxGradientPaPerM = ReadNullableDouble(element.Attribute("maxGradientPaPerM"));
            set.MaxTotalHeadLossPa = ReadNullableDouble(element.Attribute("maxTotalHeadLossPa"));
            set.FittingAllowancePercent = ReadDouble(element.Attribute("fittingAllowancePercent"), set.FittingAllowancePercent);
            set.UseTypicalFittingLosses = ReadBool(element.Attribute("useTypicalFittingLosses"), true);
            set.KeepCompliantSizes = ReadBool(element.Attribute("keepCompliantSizes"), true);
            set.Loops = ReadEnum(element.Attribute("loops"), LoopPolicy.SizeForFullFlow);

            string fluid = ReadString(element.Attribute("fluid"), "Water");
            set.UseWater = !string.Equals(fluid, "Custom", StringComparison.OrdinalIgnoreCase);
            set.WaterTemperatureC = ReadDouble(element.Attribute("waterTemperatureC"), set.WaterTemperatureC);
            set.CustomDensityKgPerM3 = ReadDouble(element.Attribute("customDensityKgPerM3"), set.CustomDensityKgPerM3);
            set.CustomKinematicViscosityM2PerS = ReadDouble(element.Attribute("customKinematicViscosityM2PerS"), set.CustomKinematicViscosityM2PerS);

            set.FrictionModel = ReadEnum(element.Attribute("friction"), FrictionModelKind.HazenWilliams);
            set.HazenWilliamsC = ReadDouble(element.Attribute("hazenWilliamsC"), set.HazenWilliamsC);
            set.RoughnessMm = ReadDouble(element.Attribute("roughnessMm"), set.RoughnessMm);

            set.SystemFilter = ReadString(element.Attribute("systemFilter"), string.Empty);
            set.PipeTypeFilter = ReadString(element.Attribute("pipeTypeFilter"), string.Empty);
            set.UseFallbackSizeTable = ReadBool(element.Attribute("useFallbackSizeTable"), true);

            XElement ducts = element.Element("Ducts");
            if (ducts != null) ReadDucts(ducts, set.Ducts);
            return set;
        }

        private static void ReadDucts(XElement element, DuctRules ducts)
        {
            if (ducts == null) return;

            ducts.Method = ReadEnum(element.Attribute("method"), ducts.Method);
            ducts.TargetVelocityMps = ReadDouble(element.Attribute("targetVelocityMps"), ducts.TargetVelocityMps);
            ducts.TargetFrictionPaPerM = ReadDouble(element.Attribute("targetFrictionPaPerM"), ducts.TargetFrictionPaPerM);
            ducts.MaxAspectRatio = ReadInt(element.Attribute("maxAspectRatio"), ducts.MaxAspectRatio);
            ducts.AirDensityKgPerM3 = ReadDouble(element.Attribute("airDensityKgPerM3"), ducts.AirDensityKgPerM3);
            ducts.AirDynamicViscosityPaS = ReadDouble(element.Attribute("airDynamicViscosityPaS"), ducts.AirDynamicViscosityPaS);
            ducts.RoughnessMm = ReadDouble(element.Attribute("roughnessMm"), ducts.RoughnessMm);
            ducts.KeepCompliantSizes = ReadBool(element.Attribute("keepCompliantSizes"), ducts.KeepCompliantSizes);
        }

        private static string ReadString(XAttribute attribute, string fallback)
        {
            return attribute == null ? fallback : attribute.Value;
        }

        private static int ReadInt(XAttribute attribute, int fallback)
        {
            int value;
            if (attribute != null && int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                return value;
            return fallback;
        }

        private static double ReadDouble(XAttribute attribute, double fallback)
        {
            double value;
            if (attribute != null && double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return value;
            return fallback;
        }

        private static double? ReadNullableDouble(XAttribute attribute)
        {
            double value;
            if (attribute != null && double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return value;
            return null;
        }

        private static bool ReadBool(XAttribute attribute, bool fallback)
        {
            if (attribute == null) return fallback;
            string text = attribute.Value.Trim();
            if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) || text == "1") return true;
            if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase) || text == "0") return false;
            return fallback;
        }

        private static T ReadEnum<T>(XAttribute attribute, T fallback) where T : struct
        {
            if (attribute == null) return fallback;
            T value;
            if (Enum.TryParse(attribute.Value, true, out value) && Enum.IsDefined(typeof(T), value))
                return value;
            return fallback;
        }
    }
}
