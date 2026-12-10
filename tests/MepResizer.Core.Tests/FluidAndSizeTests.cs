using System;
using System.Collections.Generic;
using MepResizer.Core.Hydraulics;

namespace MepResizer.Core.Tests
{
    public sealed class FluidAndSizeTests
    {
        [Test]
        public void WaterAt20Degrees()
        {
            FluidProperties water = WaterProperties.AtTemperature(20.0);
            Assert.Equal(998.2, water.DensityKgPerM3, 1e-12);
            Assert.Equal(1.002e-3 / 998.2, water.KinematicViscosityM2PerS, 1e-12);
        }

        [Test]
        public void WaterIsInterpolatedBetweenTableRows()
        {
            FluidProperties mid = WaterProperties.AtTemperature(22.5);
            double density = (998.2 + 997.0) / 2.0;
            double dynamic = (1.002e-3 + 0.891e-3) / 2.0;
            Assert.Equal(density, mid.DensityKgPerM3, 1e-12);
            Assert.Equal(dynamic / density, mid.KinematicViscosityM2PerS, 1e-12);
        }

        [Test]
        public void WaterTemperatureIsClamped()
        {
            Assert.Equal(999.8, WaterProperties.AtTemperature(-10.0).DensityKgPerM3, 1e-12);
            Assert.Equal(958.4, WaterProperties.AtTemperature(150.0).DensityKgPerM3, 1e-12);
            Assert.Equal(999.8, WaterProperties.AtTemperature(0.0).DensityKgPerM3, 1e-12);
            Assert.Equal(958.4, WaterProperties.AtTemperature(100.0).DensityKgPerM3, 1e-12);
            Assert.True(WaterProperties.IsSupported(0.0));
            Assert.True(WaterProperties.IsSupported(100.0));
            Assert.False(WaterProperties.IsSupported(-1.0));
            Assert.False(WaterProperties.IsSupported(101.0));
        }

        [Test]
        public void WaterDensityFallsAndFluidityRisesWithTemperature()
        {
            // Water is densest near 4 degC, so the density only falls from 5 degC upwards.
            double previousDensity = WaterProperties.AtTemperature(5.0).DensityKgPerM3;
            double previousViscosity = double.MaxValue;

            for (double t = 0.0; t <= 100.0; t += 5.0)
            {
                FluidProperties water = WaterProperties.AtTemperature(t);
                Assert.True(water.KinematicViscosityM2PerS < previousViscosity, "Viscosity must fall with temperature at " + t);
                previousViscosity = water.KinematicViscosityM2PerS;

                if (t > 5.0)
                {
                    Assert.True(water.DensityKgPerM3 < previousDensity, "Density must fall with temperature at " + t);
                    previousDensity = water.DensityKgPerM3;
                }
            }
        }

        [Test]
        public void FluidRejectsNonPositiveProperties()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new FluidProperties(0.0, 1e-6));
            Assert.Throws<ArgumentOutOfRangeException>(() => new FluidProperties(1000.0, 0.0));
        }

        [Test]
        public void Schedule40TableIsOrderedAndConsistent()
        {
            IList<PipeSize> sizes = StandardPipeSizes.MetricSteelSchedule40();
            Assert.Equal(19, sizes.Count);

            double previousInner = 0.0;
            double previousNominal = 0.0;
            foreach (PipeSize size in sizes)
            {
                Assert.True(size.InnerDiameterM > previousInner, "Inner diameters must increase: " + size);
                Assert.True(size.NominalDiameterM > previousNominal, "Nominal diameters must increase: " + size);
                Assert.True(size.OuterDiameterM > size.InnerDiameterM, "Outer diameter must exceed inner diameter: " + size);
                Assert.True(size.UsedInSizing, "Built-in sizes are selectable.");
                previousInner = size.InnerDiameterM;
                previousNominal = size.NominalDiameterM;
            }

            Assert.Equal(0.01576, sizes[0].InnerDiameterM, 1e-9);   // DN15: 21.3 - 2 x 2.77
            Assert.Equal(0.57504, sizes[sizes.Count - 1].InnerDiameterM, 1e-9); // DN600: 610 - 2 x 17.48
        }

        [Test]
        public void Schedule40TableReturnsAFreshList()
        {
            IList<PipeSize> first = StandardPipeSizes.MetricSteelSchedule40();
            first[0].UsedInSizing = false;
            IList<PipeSize> second = StandardPipeSizes.MetricSteelSchedule40();
            Assert.True(second[0].UsedInSizing, "Callers must not be able to corrupt the shared table.");
        }

        [Test]
        public void PipeSizeToStringShowsNominalAndInnerDiameter()
        {
            var size = new PipeSize(0.050, 0.0525, 0.0603);
            Assert.Equal("DN50 (ID 52.5 mm)", size.ToString());
        }
    }
}
