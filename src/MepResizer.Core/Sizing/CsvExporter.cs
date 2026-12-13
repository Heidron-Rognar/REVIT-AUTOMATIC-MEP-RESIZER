using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;

namespace MepResizer.Core.Sizing
{
    /// <summary>Writes a sizing report as CSV (UTF-8, SI units, invariant number format).</summary>
    public static class CsvExporter
    {
        private static readonly string[] Header =
        {
            "Equipment",
            "Pipe",
            "Pipe type",
            "System",
            "Length (m)",
            "Flow (L/s)",
            "Flow basis",
            "Current nominal (mm)",
            "Current inner (mm)",
            "New nominal (mm)",
            "New inner (mm)",
            "Velocity (m/s)",
            "Head loss (Pa/m)",
            "Head loss (Pa)",
            "Status",
            "Notes",
            "Apply",
            "Shape",
            "Current duct size",
            "New duct size"
        };

        private static readonly string[] FittingHeader =
        {
            "Equipment",
            "Family",
            "Type",
            "System",
            "Kind",
            "Flow (L/s)",
            "Velocity (m/s)",
            "Current size (mm)",
            "New size (mm)",
            "New type",
            "Loss basis",
            "Loss (Pa)",
            "Status",
            "Notes",
            "Apply",
            "Current duct size",
            "New duct size"
        };

        public static void Write(SizingReport report, TextWriter writer)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            if (writer == null) throw new ArgumentNullException(nameof(writer));

            WriteRow(writer, Header);

            foreach (PipeSizingResult pipe in report.Pipes)
            {
                var fields = new List<string>
                {
                    pipe.EquipmentName,
                    pipe.PipeName,
                    pipe.PipeTypeName,
                    pipe.SystemName,
                    Number(pipe.LengthM, "0.###"),
                    Number(pipe.FlowM3s * 1000.0, "0.###"),
                    NetworkFlowSolver.DescribeBasis(pipe.FlowBasis),
                    pipe.HasCurrentSize ? Number(pipe.CurrentNominalM * 1000.0, "0.##") : string.Empty,
                    pipe.CurrentInnerM > 0.0 ? Number(pipe.CurrentInnerM * 1000.0, "0.##") : string.Empty,
                    pipe.HasNewSize ? Number(pipe.NewNominalM * 1000.0, "0.##") : string.Empty,
                    pipe.HasNewSize ? Number(pipe.NewInnerM * 1000.0, "0.##") : string.Empty,
                    pipe.HasNewSize ? Number(pipe.Velocity, "0.###") : string.Empty,
                    pipe.HasNewSize ? Number(pipe.GradientPaPerM, "0.##") : string.Empty,
                    pipe.HasNewSize ? Number(pipe.HeadLossPa, "0.##") : string.Empty,
                    DescribeStatus(pipe.Status),
                    pipe.Notes,
                    pipe.Apply ? "Yes" : "No",
                    pipe.IsDuct ? pipe.CurrentDuctSize != null ? pipe.CurrentDuctSize.Shape.ToString() : string.Empty : string.Empty,
                    DuctText(pipe.CurrentDuctSize),
                    DuctText(pipe.NewDuctSize)
                };

                WriteRow(writer, fields);
            }

            if (report.Fittings.Count > 0)
            {
                writer.WriteLine();
                WriteRow(writer, FittingHeader);
                foreach (FittingResult fitting in report.Fittings)
                {
                    WriteRow(writer, new List<string>
                    {
                        fitting.EquipmentName,
                        fitting.FamilyName,
                        fitting.Name,
                        fitting.SystemName,
                        DescribeFittingKind(fitting),
                        Number(fitting.FlowM3s * 1000.0, "0.###"),
                        Number(fitting.Velocity, "0.###"),
                        fitting.HasCurrentSize ? Number(fitting.CurrentSizeM * 1000.0, "0.##") : string.Empty,
                        ConnectorSizeText(fitting),
                        fitting.NewTypeName ?? string.Empty,
                        DescribeLoss(fitting),
                        Number(fitting.LossPa, "0.##"),
                        DescribeFittingStatus(fitting.Status),
                        fitting.Notes,
                        fitting.Apply ? "Yes" : "No",
                        DuctText(fitting.CurrentDuctSize),
                        DuctText(fitting.HasTargetSize ? fitting.TargetDuctSize : null)
                    });
                }
            }

            if (report.Paths.Count > 0)
            {
                writer.WriteLine();
                WriteRow(writer, new[]
                {
                    "Run to", "Pipe loss (Pa)", "Fitting loss (Pa)", "Allowance (Pa)",
                    "Total head loss (Pa)", "Limit (Pa)", "Complies"
                });
                foreach (PathResult path in report.Paths)
                {
                    WriteRow(writer, new[]
                    {
                        path.TerminalName,
                        Number(path.PipeLossPa, "0.##"),
                        Number(path.FittingLossPa, "0.##"),
                        Number(path.AllowancePa, "0.##"),
                        Number(path.TotalHeadLossPa, "0.##"),
                        path.HasLimit ? Number(path.LimitPa, "0.##") : string.Empty,
                        path.HasLimit ? (path.Complies ? "Yes" : "No") : string.Empty
                    });
                }

                writer.WriteLine();
                WriteRow(writer, new[]
                {
                    "Run to", "Item", "Kind", "Size (mm)", "Length (m)", "Flow (L/s)", "Velocity (m/s)", "Loss (Pa)", "Detail", "Duct size"
                });
                foreach (PathResult path in report.Paths)
                {
                    foreach (PathItem item in path.Items)
                    {
                        WriteRow(writer, new[]
                        {
                            path.TerminalName,
                            item.Name,
                            DescribeItemKind(item.Kind),
                            item.SizeM > 0.0 ? Number(item.SizeM * 1000.0, "0.##") : string.Empty,
                            item.Kind == PathItemKind.Pipe ? Number(item.LengthM, "0.###") : string.Empty,
                            item.Kind == PathItemKind.Allowance ? string.Empty : Number(item.FlowM3s * 1000.0, "0.###"),
                            item.Kind == PathItemKind.Allowance ? string.Empty : Number(item.Velocity, "0.###"),
                            Number(item.LossPa, "0.##"),
                            item.Detail ?? string.Empty,
                            DuctText(item.DuctSize)
                        });
                    }
                }
            }

            if (report.Warnings.Count > 0)
            {
                writer.WriteLine();
                WriteRow(writer, new[] { "Warnings" });
                foreach (string warning in report.Warnings)
                    WriteRow(writer, new[] { warning });
            }
        }

        public static string ToCsv(SizingReport report)
        {
            using (var writer = new StringWriter(CultureInfo.InvariantCulture))
            {
                Write(report, writer);
                return writer.ToString();
            }
        }

        public static string DescribeStatus(SizingStatus status)
        {
            if (status == SizingStatus.None) return string.Empty;

            var parts = new List<string>();
            if ((status & SizingStatus.Ok) != 0) parts.Add("OK");
            if ((status & SizingStatus.Unchanged) != 0) parts.Add("Current size kept");
            if ((status & SizingStatus.MinVelocityNotMet) != 0) parts.Add("Minimum velocity not met");
            if ((status & SizingStatus.LimitsExceeded) != 0) parts.Add("Limits exceeded");
            if ((status & SizingStatus.NoSizeTable) != 0) parts.Add("No size table");
            if ((status & SizingStatus.SkippedByFilter) != 0) parts.Add("Excluded by filters");
            if ((status & SizingStatus.NoFlow) != 0) parts.Add("No flow");
            if ((status & SizingStatus.LoopSkipped) != 0) parts.Add("Loop left unchanged");
            if ((status & SizingStatus.NotResizable) != 0) parts.Add("Recommendation only");
            if ((status & SizingStatus.UpsizedForTotalHeadLoss) != 0) parts.Add("Increased for total head loss");
            if ((status & SizingStatus.ExistingSizeApproximate) != 0) parts.Add("Existing inner diameter approximate");
            if ((status & SizingStatus.AspectRatioAdjusted) != 0) parts.Add("Aspect ratio adjusted");
            return string.Join("; ", parts.ToArray());
        }

        /// <summary>What an item of a run is called in the report.</summary>
        public static string DescribeFittingKind(FittingResult fitting)
        {
            if (fitting == null) return string.Empty;
            if (fitting.IsAirTerminal) return "Air terminal";
            if (!fitting.IsAccessory) return "Fitting";
            return fitting.CurrentDuctSize != null || fitting.TargetDuctSize != null ? "Damper" : "Valve";
        }

        private static string DuctText(DuctSize size)
        {
            return size == null ? string.Empty : size.ToString();
        }

        /// <summary>One value for a normal item, or every distinct connector size for a reducer.</summary>
        private static string ConnectorSizeText(FittingResult fitting)
        {
            if (fitting == null || !fitting.HasTargetSize) return string.Empty;

            FittingStatus unchanged =
                FittingStatus.Ok | FittingStatus.DifferentSizes |
                FittingStatus.SizeUnknown | FittingStatus.NoPipes;
            if ((fitting.Status & unchanged) != 0) return string.Empty;

            if ((fitting.Status & FittingStatus.ConnectorResize) == 0 ||
                fitting.ConnectorTargets == null || fitting.ConnectorTargets.Count == 0)
            {
                return Number(fitting.TargetSizeM * 1000.0, "0.##");
            }

            var values = new List<double>();
            foreach (double value in fitting.ConnectorTargets.Values)
            {
                if (!(value > 0.0)) continue;
                bool duplicate = false;
                foreach (double existing in values)
                {
                    if (Math.Abs(existing - value) <= Math.Max(1e-4, 0.005 * Math.Max(existing, value)))
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (!duplicate) values.Add(value);
            }

            if (values.Count == 0) return Number(fitting.TargetSizeM * 1000.0, "0.##");
            values.Sort();

            var parts = new List<string>();
            foreach (double value in values) parts.Add(Number(value * 1000.0, "0.##"));
            return string.Join(" / ", parts.ToArray());
        }

        public static string DescribeFittingStatus(FittingStatus status)
        {
            if (status == FittingStatus.None) return string.Empty;

            var parts = new List<string>();
            if ((status & FittingStatus.Ok) != 0) parts.Add("OK");
            if ((status & FittingStatus.Resize) != 0) parts.Add("Type change");
            if ((status & FittingStatus.ConnectorResize) != 0) parts.Add("Connectors follow pipes");
            if ((status & FittingStatus.NoMatchingType) != 0) parts.Add("No type for the new size");
            if ((status & FittingStatus.DifferentSizes) != 0) parts.Add("Connects different sizes");
            if ((status & FittingStatus.SizeUnknown) != 0) parts.Add("Size unknown");
            if ((status & FittingStatus.NoPipes) != 0) parts.Add("No pipe connected");
            if ((status & FittingStatus.NoFlow) != 0) parts.Add("No flow");
            if ((status & FittingStatus.NoLossData) != 0) parts.Add("No loss data");
            if ((status & FittingStatus.LossFromFamily) != 0) parts.Add("Loss from the family");
            if ((status & FittingStatus.LossFromTypical) != 0) parts.Add("Typical loss value");
            // An unsupported family loss method is described in the loss-basis column; it
            // is not a sizing failure and should not crowd the status column.
            return string.Join("; ", parts.ToArray());
        }

        private static string DescribeItemKind(PathItemKind kind)
        {
            switch (kind)
            {
                case PathItemKind.Pipe: return "Pipe";
                case PathItemKind.Fitting: return "Fitting";
                case PathItemKind.Allowance: return "Allowance";
                default: return string.Empty;
            }
        }

        private static string DescribeLoss(FittingResult fitting)
        {
            return SizingEngine.DescribeLoss(fitting);
        }

        private static string Number(double value, string format)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return string.Empty;
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        private static void WriteRow(TextWriter writer, IList<string> fields)
        {
            var builder = new StringBuilder();
            for (int i = 0; i < fields.Count; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append(Escape(fields[i]));
            }

            writer.WriteLine(builder.ToString());
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            bool needsQuotes = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0;
            if (!needsQuotes) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
