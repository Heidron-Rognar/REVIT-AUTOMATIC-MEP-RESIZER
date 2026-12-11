using System;
using System.Collections.Generic;
using System.Globalization;
using MepResizer.Core.Hydraulics;

namespace MepResizer.Core.Rules
{
    /// <summary>How the size of a duct is worked out from its design flow.</summary>
    public enum DuctSizingMethod
    {
        /// <summary>Every duct is sized to bring the air speed to the target velocity.</summary>
        ConstantVelocity = 0,

        /// <summary>Every duct is sized so that its pressure loss per metre matches the target.</summary>
        EqualFriction = 1
    }

    /// <summary>
    /// The duct part of a rule set. All values are stored in SI units.
    /// </summary>
    public sealed class DuctRules
    {
        public DuctRules()
        {
            Method = DuctSizingMethod.EqualFriction;
            TargetVelocityMps = 6.0;
            TargetFrictionPaPerM = 1.0;
            MaxAspectRatio = 2;
            AirDensityKgPerM3 = 1.204;
            AirDynamicViscosityPaS = 1.81e-5;
            RoughnessMm = DuctCalculator.GalvanizedSteelRoughnessMm;
            KeepCompliantSizes = false;
        }

        public DuctSizingMethod Method { get; set; }

        /// <summary>Air speed the constant-velocity method aims for, m/s.</summary>
        public double TargetVelocityMps { get; set; }

        /// <summary>Pressure loss per metre the equal-friction method aims for, Pa/m.</summary>
        public double TargetFrictionPaPerM { get; set; }

        /// <summary>
        /// Aspect ratio (longer side divided by the shorter side) of rectangular and oval
        /// ducts: 1, 2, 3 or 4.
        /// </summary>
        public int MaxAspectRatio { get; set; }

        public double AirDensityKgPerM3 { get; set; }

        /// <summary>Dynamic viscosity of the air, Pa.s.</summary>
        public double AirDynamicViscosityPaS { get; set; }

        /// <summary>Absolute roughness of the duct wall, mm.</summary>
        public double RoughnessMm { get; set; }

        /// <summary>
        /// Leave a duct alone when its current size already meets the target. Off by
        /// default: both methods size every duct so that it matches the target.
        /// </summary>
        public bool KeepCompliantSizes { get; set; }

        public AirProperties GetAir()
        {
            return new AirProperties(AirDensityKgPerM3, AirDynamicViscosityPaS);
        }

        public DuctRules Clone()
        {
            return new DuctRules
            {
                Method = Method,
                TargetVelocityMps = TargetVelocityMps,
                TargetFrictionPaPerM = TargetFrictionPaPerM,
                MaxAspectRatio = MaxAspectRatio,
                AirDensityKgPerM3 = AirDensityKgPerM3,
                AirDynamicViscosityPaS = AirDynamicViscosityPaS,
                RoughnessMm = RoughnessMm,
                KeepCompliantSizes = KeepCompliantSizes
            };
        }

        /// <summary>Returns a list of human-readable problems; empty when the rules are usable.</summary>
        public IList<string> Validate()
        {
            var problems = new List<string>();

            if (!(TargetVelocityMps > 0.0))
                problems.Add("The target air velocity must be greater than zero.");

            if (!(TargetFrictionPaPerM > 0.0))
                problems.Add("The target pressure loss per metre must be greater than zero.");

            if (MaxAspectRatio < 1 || MaxAspectRatio > 4)
                problems.Add("The aspect ratio of rectangular ducts must be 1:1, 2:1, 3:1 or 4:1.");

            if (!(AirDensityKgPerM3 > 0.0))
                problems.Add("Air density must be greater than zero.");

            if (!(AirDynamicViscosityPaS > 0.0))
                problems.Add("Air viscosity must be greater than zero.");

            if (RoughnessMm < 0.0)
                problems.Add("Duct roughness cannot be negative.");

            return problems;
        }

        /// <summary>Describes the method and its target, for the report.</summary>
        public string Describe()
        {
            return Method == DuctSizingMethod.ConstantVelocity
                ? string.Format(CultureInfo.InvariantCulture, "Constant velocity, {0:0.###} m/s", TargetVelocityMps)
                : string.Format(CultureInfo.InvariantCulture, "Equal friction, {0:0.###} Pa/m", TargetFrictionPaPerM);
        }
    }
}
