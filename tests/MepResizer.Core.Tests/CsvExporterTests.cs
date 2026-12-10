using System;
using System.IO;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Core.Tests
{
    public sealed class CsvExporterTests
    {
        private static SizingReport SampleReport()
        {
            var b = new GraphBuilder("Pump, 1");
            b.AddRootPort(PortDirection.Out);
            NetworkNode pipe = b.Pipe("P1", 10.0, 20.0, pipeType: "Steel \"Schedule\" 40", system: "Chilled Water");
            pipe.Name = "Pipe 1";
            b.Connect(b.Root, 0, pipe, 0);
            b.DeadEnd(pipe, 1);

            RuleSet rules = new RuleSet
            {
                Name = "Test",
                MaxVelocity = 2.0,
                MaxGradientPaPerM = 300.0,
                MaxTotalHeadLossPa = 1.0e9
            };

            SizingReport report = SizingEngine.Size(b.Graph, rules, 0.001);
            report.Pipes[0].Apply = true;
            return report;
        }

        [Test]
        public void WritesHeaderAndOneRowPerPipe()
        {
            string csv = CsvExporter.ToCsv(SampleReport());
            string[] lines = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

            Assert.Contains(lines[0], "Equipment,Pipe,Pipe type,System,Length (m),Flow (L/s)");
            Assert.Contains(lines[0], "Velocity (m/s),Head loss (Pa/m),Head loss (Pa),Status,Notes,Apply");

            // Header, one pipe, run header, one run, item header, one item (blank lines are
            // dropped by the split).
            Assert.Equal(6, lines.Length);
            Assert.Contains(lines[1], "\"Pump, 1\"");
            Assert.Contains(lines[1], "Pipe 1");
            Assert.Contains(lines[1], "\"Steel \"\"Schedule\"\" 40\"");
            Assert.Contains(lines[1], "Chilled Water,10,1,");
            Assert.Contains(lines[1], ",20,20.96,40,40.94,0.76,235.02,2350.17,OK,,Yes");
            Assert.Contains(lines[2], "Run to,Pipe loss (Pa),Fitting loss (Pa),Allowance (Pa),Total head loss (Pa),Limit (Pa),Complies");
            Assert.Contains(lines[3], "Open end,2350.17,0,0,2350.17,1000000000,Yes");
            Assert.Contains(lines[4], "Run to,Item,Kind,Size (mm),Length (m),Flow (L/s),Velocity (m/s),Loss (Pa),Detail");
            Assert.Contains(lines[5], "Open end,Pipe 1,Pipe,40,10,1,0.76,2350.17,");
        }

        [Test]
        public void WritesFittingsAndTheirLoss()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode pipe = b.Pipe("P1", 10.0, 20.0);
            NetworkNode valve = b.Fitting("V1", family: "M_Pipe Gate Valve - Flanged", sizeMm: 20.0, accessory: true);
            b.Connect(b.Root, 0, pipe, 0);
            b.Connect(pipe, 1, valve, 0);
            b.DeadEnd(valve, 1);

            SizingReport report = SizingEngine.Size(b.Graph, new RuleSet { Name = "Test", MaxVelocity = 2.0 }, 0.001);
            string csv = CsvExporter.ToCsv(report);
            string[] lines = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

            Assert.Contains(csv, "Equipment,Family,Type,System,Kind,Flow (L/s),Velocity (m/s),Current size (mm),New size (mm),New type,Loss basis,Loss (Pa),Status,Notes,Apply");
            Assert.Contains(csv, "Pump,M_Pipe Gate Valve - Flanged,V1,Chilled Water,Valve,1,0.76,20,40,,\"typical K = 0.2 (gate valve, fully open)\"");
            Assert.Contains(csv, "No type for the new size");
            Assert.Contains(csv, "Open end,P1,Pipe,40,10,1,0.76,2350.17,");
            Assert.Contains(csv, "Open end,M_Pipe Gate Valve - Flanged - V1,Fitting,20,,1,0.76,");
            Assert.True(lines.Length >= 8, "Pipes, runs and run items are written.");
        }

        [Test]
        public void NumbersUseTheInvariantFormat()
        {
            string csv = CsvExporter.ToCsv(SampleReport());
            Assert.False(csv.Contains("234,99"), "A decimal comma would break the columns.");
        }

        [Test]
        public void WritesWarningsAtTheEnd()
        {
            SizingReport report = SampleReport();
            report.Warnings.Add("Something to check, please");

            string csv = CsvExporter.ToCsv(report);
            Assert.Contains(csv, "Warnings");
            Assert.Contains(csv, "\"Something to check, please\"");
        }

        [Test]
        public void EmptyReportHasOnlyAHeader()
        {
            string csv = CsvExporter.ToCsv(new SizingReport());
            string[] lines = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(1, lines.Length);
        }

        [Test]
        public void StatusIsDescribedInWords()
        {
            Assert.Equal(string.Empty, CsvExporter.DescribeStatus(SizingStatus.None));
            Assert.Equal("OK", CsvExporter.DescribeStatus(SizingStatus.Ok));
            Assert.Equal("OK; Current size kept", CsvExporter.DescribeStatus(SizingStatus.Ok | SizingStatus.Unchanged));
            Assert.Equal("Limits exceeded; Recommendation only",
                CsvExporter.DescribeStatus(SizingStatus.LimitsExceeded | SizingStatus.NotResizable));
        }

        [Test]
        public void WriteRejectsMissingArguments()
        {
            Assert.Throws<ArgumentNullException>(() => CsvExporter.ToCsv(null));
            Assert.Throws<ArgumentNullException>(() => CsvExporter.Write(new SizingReport(), null));
        }

        [Test]
        public void WriteGoesToTheGivenWriter()
        {
            using (var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture))
            {
                CsvExporter.Write(SampleReport(), writer);
                Assert.Contains(writer.ToString(), "Pipe 1");
            }
        }
    }
}
