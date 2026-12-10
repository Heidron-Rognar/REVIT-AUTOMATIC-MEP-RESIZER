using System;
using System.Collections.Generic;
using System.Globalization;
using MepResizer.Core.Hydraulics;

namespace MepResizer.Core.Rules
{
    /// <summary>User-level settings: general options plus the list of rule sets.</summary>
    public sealed class ResizerSettings
    {
        public const int CurrentVersion = 1;

        public ResizerSettings()
        {
            Version = CurrentVersion;
            UnitSystem = UnitSystem.SI;
            FlowUnit = FlowUnit.LitersPerSecond;
            FlowParameterName = string.Empty;
            Traversal = TraversalMode.ConnectedRun;
            WriteSharedParameters = true;
            SharedParameterGroup = "MEP Resizer";
            LastRuleSetName = string.Empty;
            RuleSets = new List<RuleSet>();
        }

        public int Version { get; set; }
        public UnitSystem UnitSystem { get; set; }
        public FlowUnit FlowUnit { get; set; }

        /// <summary>
        /// Name of the family parameter that holds the design flow. Empty means "use the
        /// built-in MEP Flow parameter".
        /// </summary>
        public string FlowParameterName { get; set; }

        public TraversalMode Traversal { get; set; }

        /// <summary>Write design flow, velocity and head loss to shared parameters on each pipe.</summary>
        public bool WriteSharedParameters { get; set; }

        public string SharedParameterGroup { get; set; }

        public string LastRuleSetName { get; set; }

        public IList<RuleSet> RuleSets { get; private set; }

        public RuleSet FindRuleSet(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (RuleSet set in RuleSets)
            {
                if (string.Equals(set.Name, name, StringComparison.OrdinalIgnoreCase))
                    return set;
            }

            return null;
        }

        /// <summary>Returns the named rule set, or the first one, or a default when none exist.</summary>
        public RuleSet GetRuleSetOrDefault(string name)
        {
            RuleSet set = FindRuleSet(name);
            if (set != null) return set;
            if (RuleSets.Count > 0) return RuleSets[0];
            return RuleSetPresets.CreateGeneric();
        }

        public ResizerSettings Clone()
        {
            var copy = new ResizerSettings
            {
                Version = Version,
                UnitSystem = UnitSystem,
                FlowUnit = FlowUnit,
                FlowParameterName = FlowParameterName,
                Traversal = Traversal,
                WriteSharedParameters = WriteSharedParameters,
                SharedParameterGroup = SharedParameterGroup,
                LastRuleSetName = LastRuleSetName
            };

            foreach (RuleSet set in RuleSets)
                copy.RuleSets.Add(set.Clone());

            return copy;
        }

        public static ResizerSettings CreateDefault()
        {
            var settings = new ResizerSettings();
            foreach (RuleSet set in RuleSetPresets.CreateDefaults())
                settings.RuleSets.Add(set);
            settings.LastRuleSetName = settings.RuleSets.Count > 0 ? settings.RuleSets[0].Name : string.Empty;
            return settings;
        }
    }

    /// <summary>Starting points for common piping systems. The user is expected to edit them.</summary>
    public static class RuleSetPresets
    {
        /// <summary>
        /// The rule sets a new installation starts with. The first one is the default: it has
        /// no system filter, so every connected pipe is sized until the user picks a preset
        /// for a specific system.
        /// </summary>
        public static IList<RuleSet> CreateDefaults()
        {
            return new List<RuleSet>
            {
                CreateGeneric(),
                CreateChilledWater(),
                CreateHotWater(),
                CreateCondenserWater(),
                CreateDomesticWater()
            };
        }

        public static RuleSet CreateChilledWater()
        {
            return new RuleSet
            {
                Name = "Chilled water",
                MaxVelocity = 2.4,
                MinVelocity = null,
                MaxGradientPaPerM = 300.0,
                MaxTotalHeadLossPa = null,
                UseWater = true,
                WaterTemperatureC = 7.0,
                FrictionModel = FrictionModelKind.HazenWilliams,
                HazenWilliamsC = 120.0,
                RoughnessMm = 0.045,
                SystemFilter = "Chilled"
            };
        }

        public static RuleSet CreateHotWater()
        {
            return new RuleSet
            {
                Name = "Hot water",
                MaxVelocity = 2.4,
                MinVelocity = null,
                MaxGradientPaPerM = 300.0,
                MaxTotalHeadLossPa = null,
                UseWater = true,
                WaterTemperatureC = 60.0,
                FrictionModel = FrictionModelKind.HazenWilliams,
                HazenWilliamsC = 120.0,
                RoughnessMm = 0.045,
                SystemFilter = "Hot Water"
            };
        }

        public static RuleSet CreateCondenserWater()
        {
            return new RuleSet
            {
                Name = "Condenser water",
                MaxVelocity = 3.0,
                MinVelocity = null,
                MaxGradientPaPerM = 400.0,
                MaxTotalHeadLossPa = null,
                UseWater = true,
                WaterTemperatureC = 30.0,
                FrictionModel = FrictionModelKind.HazenWilliams,
                HazenWilliamsC = 120.0,
                RoughnessMm = 0.045,
                SystemFilter = "Condenser"
            };
        }

        public static RuleSet CreateDomesticWater()
        {
            return new RuleSet
            {
                Name = "Domestic water",
                MaxVelocity = 2.0,
                MinVelocity = null,
                MaxGradientPaPerM = 300.0,
                MaxTotalHeadLossPa = null,
                UseWater = true,
                WaterTemperatureC = 20.0,
                FrictionModel = FrictionModelKind.HazenWilliams,
                HazenWilliamsC = 140.0,
                RoughnessMm = 0.0015,
                SystemFilter = "Domestic"
            };
        }

        public static RuleSet CreateGeneric()
        {
            return new RuleSet
            {
                Name = "Generic",
                MaxVelocity = 2.0,
                MinVelocity = null,
                MaxGradientPaPerM = 250.0,
                MaxTotalHeadLossPa = null,
                UseWater = true,
                WaterTemperatureC = 20.0,
                FrictionModel = FrictionModelKind.HazenWilliams,
                HazenWilliamsC = 120.0,
                RoughnessMm = 0.045,
                SystemFilter = string.Empty
            };
        }
    }
}
