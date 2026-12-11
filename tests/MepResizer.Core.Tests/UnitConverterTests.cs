using System;
using System.Globalization;
using System.Threading;
using MepResizer.Core.Rules;

namespace MepResizer.Core.Tests
{
    public sealed class UnitConverterTests
    {
        private const double Density = 998.2;

        [Test]
        public void FlowConversions()
        {
            Assert.Equal(0.001, UnitConverter.FlowToSi(1.0, FlowUnit.LitersPerSecond), 1e-12);
            Assert.Equal(1.0 / 3600.0, UnitConverter.FlowToSi(1.0, FlowUnit.CubicMetersPerHour), 1e-12);
            Assert.Equal(6.30901964e-5, UnitConverter.FlowToSi(1.0, FlowUnit.UsGallonsPerMinute), 1e-6);
            Assert.Equal(100.0, UnitConverter.FlowFromSi(0.1, FlowUnit.LitersPerSecond), 1e-12);
            Assert.Equal(15.8503, UnitConverter.FlowFromSi(0.001, FlowUnit.UsGallonsPerMinute), 1e-5);
        }

        [Test]
        public void FlowRoundTrip()
        {
            foreach (FlowUnit unit in Enum.GetValues(typeof(FlowUnit)))
            {
                double si = UnitConverter.FlowToSi(12.5, unit);
                Assert.Equal(12.5, UnitConverter.FlowFromSi(si, unit), 1e-12, "Round trip for " + unit);
                Assert.True(UnitConverter.Symbol(unit).Length > 0, "Missing symbol for " + unit);
            }
        }

        [Test]
        public void VelocityRoundTrip()
        {
            Assert.Equal(0.3048, UnitConverter.VelocityToSi(1.0, VelocityUnit.FeetPerSecond), 1e-12);
            Assert.Equal(2.0, UnitConverter.VelocityToSi(2.0, VelocityUnit.MetersPerSecond), 1e-12);
            foreach (VelocityUnit unit in Enum.GetValues(typeof(VelocityUnit)))
            {
                Assert.Equal(3.3, UnitConverter.VelocityFromSi(UnitConverter.VelocityToSi(3.3, unit), unit), 1e-12);
            }
        }

        [Test]
        public void GradientConversions()
        {
            // 1 m of head per 100 m of water at 998.2 kg/m3
            double expected = Density * 9.80665 / 100.0;
            Assert.Equal(expected, UnitConverter.GradientToSi(1.0, GradientUnit.MetersPer100M, Density), 1e-12);
            // ft/100ft is dimensionless, so it converts like m/100m
            Assert.Equal(expected, UnitConverter.GradientToSi(1.0, GradientUnit.FeetPer100Ft, Density), 1e-12);
            // 1 psi per 100 ft
            Assert.Equal(6894.757293168 / 30.48, UnitConverter.GradientToSi(1.0, GradientUnit.PsiPer100Ft, Density), 1e-12);

            foreach (GradientUnit unit in Enum.GetValues(typeof(GradientUnit)))
            {
                double si = UnitConverter.GradientToSi(2.5, unit, Density);
                Assert.Equal(2.5, UnitConverter.GradientFromSi(si, unit, Density), 1e-12, "Round trip for " + unit);
            }
        }

        [Test]
        public void PressureConversions()
        {
            Assert.Equal(1000.0, UnitConverter.PressureToSi(1.0, PressureUnit.Kilopascals, Density), 1e-12);
            Assert.Equal(Density * 9.80665, UnitConverter.PressureToSi(1.0, PressureUnit.MetersOfWater, Density), 1e-12);
            Assert.Equal(0.3048 * Density * 9.80665, UnitConverter.PressureToSi(1.0, PressureUnit.FeetOfWater, Density), 1e-12);
            Assert.Equal(6894.757293168, UnitConverter.PressureToSi(1.0, PressureUnit.Psi, Density), 1e-12);

            foreach (PressureUnit unit in Enum.GetValues(typeof(PressureUnit)))
            {
                double si = UnitConverter.PressureToSi(7.25, unit, Density);
                Assert.Equal(7.25, UnitConverter.PressureFromSi(si, unit, Density), 1e-12, "Round trip for " + unit);
            }
        }

        [Test]
        public void DuctPressureAndFrictionUnits()
        {
            Assert.Equal(1.0, UnitConverter.PressureToSi(1.0, PressureUnit.Pascals, 1.204), 1e-12);
            Assert.Equal(249.0889, UnitConverter.PressureToSi(1.0, PressureUnit.InchesOfWater, 1.204), 1e-12);
            Assert.Equal(1.0, UnitConverter.PressureFromSi(249.0889, PressureUnit.InchesOfWater, 1.204), 1e-12);

            // 0.1 in. w.g. per 100 ft is about 0.82 Pa/m.
            double paPerM = UnitConverter.GradientToSi(0.1, GradientUnit.InchesOfWaterPer100Ft, 1.204);
            Assert.Equal(0.1 * 249.0889 / 30.48, paPerM, 1e-12);
            Assert.Equal(0.817, paPerM, 1e-3);
            Assert.Equal(0.1, UnitConverter.GradientFromSi(paPerM, GradientUnit.InchesOfWaterPer100Ft, 1.204), 1e-12);

            Assert.Equal("Pa", UnitConverter.Symbol(PressureUnit.Pascals));
            Assert.Equal("in. w.g.", UnitConverter.Symbol(PressureUnit.InchesOfWater));
            Assert.Equal("in. w.g./100 ft", UnitConverter.Symbol(GradientUnit.InchesOfWaterPer100Ft));

            Assert.Same(PressureUnit.Pascals, UnitConverter.DefaultDuctPressureUnit(UnitSystem.SI));
            Assert.Same(PressureUnit.InchesOfWater, UnitConverter.DefaultDuctPressureUnit(UnitSystem.Imperial));
            Assert.Same(GradientUnit.PascalsPerMeter, UnitConverter.DefaultDuctGradientUnit(UnitSystem.SI));
            Assert.Same(GradientUnit.InchesOfWaterPer100Ft, UnitConverter.DefaultDuctGradientUnit(UnitSystem.Imperial));
        }

        [Test]
        public void LengthConversions()
        {
            Assert.Equal(0.001, UnitConverter.LengthToSi(1.0, LengthUnit.Millimeters), 1e-12);
            Assert.Equal(1.0, UnitConverter.LengthToSi(1.0, LengthUnit.Meters), 1e-12);
            Assert.Equal(0.3048, UnitConverter.LengthToSi(1.0, LengthUnit.Feet), 1e-12);
            Assert.Equal(0.0254, UnitConverter.LengthToSi(1.0, LengthUnit.Inches), 1e-12);

            foreach (LengthUnit unit in Enum.GetValues(typeof(LengthUnit)))
            {
                Assert.Equal(4.0, UnitConverter.LengthFromSi(UnitConverter.LengthToSi(4.0, unit), unit), 1e-12);
            }
        }

        [Test]
        public void TemperatureConversions()
        {
            Assert.Equal(0.0, UnitConverter.TemperatureToCelsius(32.0, TemperatureUnit.Fahrenheit), 1e-12);
            Assert.Equal(100.0, UnitConverter.TemperatureToCelsius(212.0, TemperatureUnit.Fahrenheit), 1e-12);
            Assert.Equal(-40.0, UnitConverter.TemperatureToCelsius(-40.0, TemperatureUnit.Fahrenheit), 1e-12);
            Assert.Equal(68.0, UnitConverter.TemperatureFromCelsius(20.0, TemperatureUnit.Fahrenheit), 1e-12);
            Assert.Equal(20.0, UnitConverter.TemperatureFromCelsius(20.0, TemperatureUnit.Celsius), 1e-12);
        }

        [Test]
        public void DensityViscosityAndRoughnessConversions()
        {
            Assert.Equal(16.01846337, UnitConverter.DensityToSi(1.0, DensityUnit.PoundsPerCubicFoot), 1e-8);
            Assert.Equal(62.428, UnitConverter.DensityFromSi(1000.0, DensityUnit.PoundsPerCubicFoot), 1e-5);
            Assert.Equal(1.0e-6, UnitConverter.ViscosityToSi(1.0, ViscosityUnit.SquareMillimetersPerSecond), 1e-12);
            Assert.Equal(1.0, UnitConverter.ViscosityFromSi(1.0e-6, ViscosityUnit.SquareMillimetersPerSecond), 1e-12);
            Assert.Equal(0.0254, UnitConverter.RoughnessToMm(0.001, RoughnessUnit.Inches), 1e-12);
            Assert.Equal(0.001, UnitConverter.RoughnessFromMm(0.0254, RoughnessUnit.Inches), 1e-9);
        }

        [Test]
        public void DefaultUnitsPerSystem()
        {
            Assert.Same(FlowUnit.LitersPerSecond, UnitConverter.DefaultFlowUnit(UnitSystem.SI));
            Assert.Same(FlowUnit.UsGallonsPerMinute, UnitConverter.DefaultFlowUnit(UnitSystem.Imperial));
            Assert.Same(VelocityUnit.MetersPerSecond, UnitConverter.DefaultVelocityUnit(UnitSystem.SI));
            Assert.Same(VelocityUnit.FeetPerSecond, UnitConverter.DefaultVelocityUnit(UnitSystem.Imperial));
            Assert.Same(GradientUnit.PascalsPerMeter, UnitConverter.DefaultGradientUnit(UnitSystem.SI));
            Assert.Same(GradientUnit.FeetPer100Ft, UnitConverter.DefaultGradientUnit(UnitSystem.Imperial));
            Assert.Same(PressureUnit.Kilopascals, UnitConverter.DefaultPressureUnit(UnitSystem.SI));
            Assert.Same(PressureUnit.Psi, UnitConverter.DefaultPressureUnit(UnitSystem.Imperial));
            Assert.Same(LengthUnit.Millimeters, UnitConverter.DefaultLengthUnit(UnitSystem.SI));
            Assert.Same(LengthUnit.Inches, UnitConverter.DefaultLengthUnit(UnitSystem.Imperial));
            Assert.Same(TemperatureUnit.Celsius, UnitConverter.DefaultTemperatureUnit(UnitSystem.SI));
            Assert.Same(TemperatureUnit.Fahrenheit, UnitConverter.DefaultTemperatureUnit(UnitSystem.Imperial));
        }

        [Test]
        public void ParseNumberAcceptsSeparatorsAndTrailingUnits()
        {
            double value;
            Assert.True(UnitConverter.TryParseNumber("12.5", out value));
            Assert.Equal(12.5, value, 1e-12);
            Assert.True(UnitConverter.TryParseNumber("  3,75 L/s ", out value));
            Assert.Equal(3.75, value, 1e-12);
            Assert.True(UnitConverter.TryParseNumber("250 Pa/m", out value));
            Assert.Equal(250.0, value, 1e-12);
            Assert.True(UnitConverter.TryParseNumber("-0.5", out value));
            Assert.Equal(-0.5, value, 1e-12);

            Assert.False(UnitConverter.TryParseNumber(null, out value));
            Assert.False(UnitConverter.TryParseNumber("   ", out value));
            Assert.False(UnitConverter.TryParseNumber("abc", out value));
            Assert.False(UnitConverter.TryParseNumber("1.2.3", out value));
        }

        [Test]
        public void ParseNumberUsesTheCurrentCultureFirst()
        {
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                double value;
                Assert.True(UnitConverter.TryParseNumber("1,5", out value));
                Assert.Equal(1.5, value, 1e-12);
                Assert.True(UnitConverter.TryParseNumber("1.5", out value));
                Assert.Equal(1.5, value, 1e-12);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }

        [Test]
        public void FormatNumberUsesTheCurrentCulture()
        {
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                Assert.Equal("1.5", UnitConverter.FormatNumber(1.5, 2));
                Assert.Equal("1.25", UnitConverter.FormatNumber(1.25, 2));
                Assert.Equal("3", UnitConverter.FormatNumber(3.0, 0));
                Assert.Equal("-", UnitConverter.FormatNumber(double.NaN, 2));
                Assert.Equal("-", UnitConverter.FormatNumber(double.PositiveInfinity, 2));
                Assert.Equal("1.5 L/s", UnitConverter.FormatWithUnit(1.5, 2, "L/s"));
                Assert.Equal("1.5", UnitConverter.FormatWithUnit(1.5, 2, null));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }
    }
}
