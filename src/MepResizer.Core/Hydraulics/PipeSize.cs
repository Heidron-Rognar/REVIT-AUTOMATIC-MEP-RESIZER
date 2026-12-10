using System;
using System.Collections.Generic;
using System.Globalization;

namespace MepResizer.Core.Hydraulics
{
    /// <summary>
    /// One selectable pipe size. Diameters are in metres. The nominal diameter is the value
    /// Revit stores in the pipe's "Diameter" parameter; the inner diameter is what the
    /// hydraulic calculations use.
    /// </summary>
    public sealed class PipeSize
    {
        public PipeSize(double nominalDiameterM, double innerDiameterM, double outerDiameterM)
        {
            NominalDiameterM = nominalDiameterM;
            InnerDiameterM = innerDiameterM;
            OuterDiameterM = outerDiameterM;
            UsedInSizing = true;
        }

        public double NominalDiameterM { get; private set; }
        public double InnerDiameterM { get; private set; }
        public double OuterDiameterM { get; private set; }

        /// <summary>False for sizes that the pipe type's size table excludes from automatic sizing.</summary>
        public bool UsedInSizing { get; set; }

        /// <summary>True when the inner diameter is unknown and the nominal was used as a stand-in.</summary>
        public bool InnerDiameterIsApproximate { get; set; }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "DN{0:0.##} (ID {1:0.##} mm)",
                NominalDiameterM * 1000.0, InnerDiameterM * 1000.0);
        }
    }

    /// <summary>
    /// Built-in size table used only when a pipe type does not expose a size table
    /// (no pipe segment). Values are ASME B36.10 Schedule 40 steel pipe: DN, outer diameter
    /// and wall thickness in millimetres.
    /// </summary>
    public static class StandardPipeSizes
    {
        private static readonly double[,] Schedule40 =
        {
            // DN,   OD [mm], wall [mm]
            {  15.0,  21.3,  2.77 },
            {  20.0,  26.7,  2.87 },
            {  25.0,  33.4,  3.38 },
            {  32.0,  42.2,  3.56 },
            {  40.0,  48.3,  3.68 },
            {  50.0,  60.3,  3.91 },
            {  65.0,  73.0,  5.16 },
            {  80.0,  88.9,  5.49 },
            { 100.0, 114.3,  6.02 },
            { 125.0, 141.3,  6.55 },
            { 150.0, 168.3,  7.11 },
            { 200.0, 219.1,  8.18 },
            { 250.0, 273.1,  9.27 },
            { 300.0, 323.9, 10.31 },
            { 350.0, 355.6, 11.13 },
            { 400.0, 406.4, 12.70 },
            { 450.0, 457.2, 14.27 },
            { 500.0, 508.0, 15.09 },
            { 600.0, 610.0, 17.48 }
        };

        /// <summary>Returns a fresh list of metric steel Schedule 40 sizes, smallest first.</summary>
        public static IList<PipeSize> MetricSteelSchedule40()
        {
            var result = new List<PipeSize>();
            int rows = Schedule40.GetLength(0);
            for (int i = 0; i < rows; i++)
            {
                double nominal = Schedule40[i, 0] / 1000.0;
                double outer = Schedule40[i, 1] / 1000.0;
                double inner = (Schedule40[i, 1] - 2.0 * Schedule40[i, 2]) / 1000.0;
                result.Add(new PipeSize(nominal, inner, outer));
            }

            return result;
        }
    }
}
