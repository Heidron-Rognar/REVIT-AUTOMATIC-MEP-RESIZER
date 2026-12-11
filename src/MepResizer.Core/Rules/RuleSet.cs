using System;
using System.Collections.Generic;
using System.Globalization;
using MepResizer.Core.Hydraulics;

namespace MepResizer.Core.Rules
{
    /// <summary>How far the add-in follows the pipework away from the equipment.</summary>
    public enum TraversalMode
    {
        /// <summary>Through fittings and inline accessories up to the next piece of equipment.</summary>
        ConnectedRun = 0,

        /// <summary>Only the pipes directly attached to the equipment's connectors.</summary>
        DirectlyConnected = 1
    }

    /// <summary>What to do with pipes that are part of a loop (their flow split cannot be known).</summary>
    public enum LoopPolicy
    {
        /// <summary>Size them for the largest flow on the pipes feeding the loop (conservative).</summary>
        SizeForFullFlow = 0,

        /// <summary>Leave them unchanged and report them.</summary>
        Skip = 1
    }

    /// <summary>
    /// A user-defined set of sizing rules. All values are stored in SI units.
    /// </summary>
    public sealed class RuleSet
    {
        public RuleSet()
        {
            Name = "New rule set";
            MaxVelocity = 2.0;
            MinVelocity = null;
            MaxGradientPaPerM = 300.0;
            MaxTotalHeadLossPa = null;
            FittingAllowancePercent = 20.0;
            UseTypicalFittingLosses = true;
            KeepCompliantSizes = true;
            Loops = LoopPolicy.SizeForFullFlow;

            UseWater = true;
            WaterTemperatureC = 20.0;
            CustomDensityKgPerM3 = 1000.0;
            CustomKinematicViscosityM2PerS = 1.0e-6;

            FrictionModel = FrictionModelKind.HazenWilliams;
            HazenWilliamsC = 120.0;
            RoughnessMm = 0.045;

            SystemFilter = string.Empty;
            PipeTypeFilter = string.Empty;
            UseFallbackSizeTable = true;

            Ducts = new DuctRules();
        }

        public string Name { get; set; }

        // ---- limits -----------------------------------------------------------------

        /// <summary>Maximum mean velocity, m/s. Required.</summary>
        public double MaxVelocity { get; set; }

        /// <summary>Minimum mean velocity, m/s. Optional; treated as a soft limit.</summary>
        public double? MinVelocity { get; set; }

        /// <summary>Maximum pressure drop per metre of pipe, Pa/m. Optional.</summary>
        public double? MaxGradientPaPerM { get; set; }

        /// <summary>
        /// Maximum pressure drop from the equipment to the farthest end of the run, Pa.
        /// Optional. Pipe friction only, increased by the fitting allowance.
        /// </summary>
        public double? MaxTotalHeadLossPa { get; set; }

        /// <summary>
        /// Allowance for the fittings and valves of a run that have no loss data, as a
        /// percentage of the pipe friction of that run (0..200). Items with a loss value
        /// are calculated individually and get no allowance.
        /// </summary>
        public double FittingAllowancePercent { get; set; }

        /// <summary>
        /// Use a typical loss coefficient for fittings and valves whose family carries no
        /// loss data of its own.
        /// </summary>
        public bool UseTypicalFittingLosses { get; set; }

        /// <summary>Leave a pipe alone when its current size already satisfies every limit.</summary>
        public bool KeepCompliantSizes { get; set; }

        public LoopPolicy Loops { get; set; }

        // ---- fluid ------------------------------------------------------------------

        public bool UseWater { get; set; }

        /// <summary>Water temperature, degrees Celsius (0..100).</summary>
        public double WaterTemperatureC { get; set; }

        public double CustomDensityKgPerM3 { get; set; }
        public double CustomKinematicViscosityM2PerS { get; set; }

        // ---- friction ---------------------------------------------------------------

        public FrictionModelKind FrictionModel { get; set; }
        public double HazenWilliamsC { get; set; }

        /// <summary>Absolute roughness for Darcy-Weisbach, mm.</summary>
        public double RoughnessMm { get; set; }

        // ---- applicability ----------------------------------------------------------

        /// <summary>Only size pipes whose system name contains this text (empty = all systems).</summary>
        public string SystemFilter { get; set; }

        /// <summary>Only size pipes whose pipe type name contains this text (empty = all types).</summary>
        public string PipeTypeFilter { get; set; }

        /// <summary>Use the built-in size table when the pipe type has none.</summary>
        public bool UseFallbackSizeTable { get; set; }

        /// <summary>Rules for sizing ducts (method, targets, aspect ratio, air properties).</summary>
        public DuctRules Ducts { get; set; }

        // ---- derived ----------------------------------------------------------------

        public FluidProperties GetFluid()
        {
            if (UseWater) return WaterProperties.AtTemperature(WaterTemperatureC);
            return new FluidProperties(CustomDensityKgPerM3, CustomKinematicViscosityM2PerS);
        }

        public FrictionModel GetFrictionModel()
        {
            return FrictionModel == FrictionModelKind.HazenWilliams
                ? Hydraulics.FrictionModel.HazenWilliams(HazenWilliamsC)
                : Hydraulics.FrictionModel.DarcyWeisbach(RoughnessMm);
        }

        /// <summary>True when this rule set applies to a pipe with the given names.</summary>
        public bool Matches(string systemName, string pipeTypeName)
        {
            if (!string.IsNullOrWhiteSpace(SystemFilter))
            {
                if (systemName == null || systemName.IndexOf(SystemFilter.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
            }

            if (!string.IsNullOrWhiteSpace(PipeTypeFilter))
            {
                if (pipeTypeName == null || pipeTypeName.IndexOf(PipeTypeFilter.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
            }

            return true;
        }

        public RuleSet Clone()
        {
            return new RuleSet
            {
                Name = Name,
                MaxVelocity = MaxVelocity,
                MinVelocity = MinVelocity,
                MaxGradientPaPerM = MaxGradientPaPerM,
                MaxTotalHeadLossPa = MaxTotalHeadLossPa,
                FittingAllowancePercent = FittingAllowancePercent,
                UseTypicalFittingLosses = UseTypicalFittingLosses,
                KeepCompliantSizes = KeepCompliantSizes,
                Loops = Loops,
                UseWater = UseWater,
                WaterTemperatureC = WaterTemperatureC,
                CustomDensityKgPerM3 = CustomDensityKgPerM3,
                CustomKinematicViscosityM2PerS = CustomKinematicViscosityM2PerS,
                FrictionModel = FrictionModel,
                HazenWilliamsC = HazenWilliamsC,
                RoughnessMm = RoughnessMm,
                SystemFilter = SystemFilter,
                PipeTypeFilter = PipeTypeFilter,
                UseFallbackSizeTable = UseFallbackSizeTable,
                Ducts = Ducts != null ? Ducts.Clone() : new DuctRules()
            };
        }

        /// <summary>Returns a list of human-readable problems; empty when the rule set is usable.</summary>
        public IList<string> Validate()
        {
            var problems = new List<string>();

            if (string.IsNullOrWhiteSpace(Name))
                problems.Add("The rule set needs a name.");

            if (!(MaxVelocity > 0.0))
                problems.Add("Maximum velocity must be greater than zero.");

            if (MinVelocity.HasValue)
            {
                if (MinVelocity.Value < 0.0)
                    problems.Add("Minimum velocity cannot be negative.");
                else if (MinVelocity.Value > MaxVelocity)
                    problems.Add("Minimum velocity cannot exceed maximum velocity.");
            }

            if (MaxGradientPaPerM.HasValue && !(MaxGradientPaPerM.Value > 0.0))
                problems.Add("Maximum head loss per metre must be greater than zero.");

            if (MaxTotalHeadLossPa.HasValue && !(MaxTotalHeadLossPa.Value > 0.0))
                problems.Add("Maximum total head loss must be greater than zero.");

            if (FittingAllowancePercent < 0.0 || FittingAllowancePercent > 200.0)
                problems.Add("Fitting allowance must be between 0 and 200 percent.");

            if (UseWater)
            {
                if (WaterTemperatureC < WaterProperties.MinTemperatureC || WaterTemperatureC > WaterProperties.MaxTemperatureC)
                    problems.Add(string.Format(CultureInfo.InvariantCulture,
                        "Water temperature must be between {0:0} and {1:0} degC.",
                        WaterProperties.MinTemperatureC, WaterProperties.MaxTemperatureC));
            }
            else
            {
                if (!(CustomDensityKgPerM3 > 0.0))
                    problems.Add("Fluid density must be greater than zero.");
                if (!(CustomKinematicViscosityM2PerS > 0.0))
                    problems.Add("Fluid kinematic viscosity must be greater than zero.");
            }

            if (FrictionModel == FrictionModelKind.HazenWilliams)
            {
                if (!(HazenWilliamsC > 0.0))
                    problems.Add("Hazen-Williams C must be greater than zero.");
            }
            else if (RoughnessMm < 0.0)
            {
                problems.Add("Pipe roughness cannot be negative.");
            }

            return problems;
        }

        /// <summary>Returns the problems of the duct rules; empty when they are usable.</summary>
        public IList<string> ValidateDucts()
        {
            return Ducts == null ? new List<string>() : Ducts.Validate();
        }

        public override string ToString()
        {
            return Name;
        }
    }
}
