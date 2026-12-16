using System.Collections.Generic;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Core.Tests
{
    public sealed class FittingSizingTests
    {
        private const double WaterDensity = 998.2;

        /// <summary>Proposes a type for every requested size, with the given loss data.</summary>
        private sealed class FakeTypes : IFittingTypeProvider
        {
            private readonly FittingLossData _loss;

            public FakeTypes(FittingLossData loss = null)
            {
                _loss = loss;
            }

            public List<double> Requests { get; } = new List<double>();

            public FittingTypeProposal Propose(NetworkNode node, double targetSizeM)
            {
                Requests.Add(targetSizeM);
                string size = (targetSizeM * 1000.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                return new FittingTypeProposal
                {
                    TypeKey = "T" + size,
                    TypeName = "DN" + size,
                    Loss = _loss
                };
            }
        }

        /// <summary>Accepts connector-driven pipe items and records their target sizes.</summary>
        private sealed class FakeConnectorResizer : IFittingConnectorProvider
        {
            public int Requests { get; private set; }

            public IDictionary<string, double> LastTargets { get; private set; }

            public FittingTypeProposal ProposeConnectorResize(
                NetworkNode node,
                IDictionary<string, double> targetSizesByPort)
            {
                Requests++;
                LastTargets = targetSizesByPort;
                return new FittingTypeProposal { ResizeConnectors = true, SizeVerified = true };
            }
        }

        private static RuleSet Rules()
        {
            return new RuleSet
            {
                Name = "Test",
                MaxVelocity = 2.0,
                MaxGradientPaPerM = 300.0,
                KeepCompliantSizes = false,
                FittingAllowancePercent = 20.0
            };
        }

        /// <summary>Pump - pipe - item - pipe - open end.</summary>
        private static GraphBuilder RunWithItem(string family, double sizeMm, FittingLossData loss = null)
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0, 20.0);
            NetworkNode item = b.Fitting("V1", family: family, sizeMm: sizeMm, loss: loss, accessory: true);
            NetworkNode p2 = b.Pipe("P2", 10.0, 20.0);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, item, 0);
            b.Connect(item, 1, p2, 0);
            b.DeadEnd(p2, 1);
            return b;
        }

        private static bool Has(FittingResult result, FittingStatus flag)
        {
            return (result.Status & flag) == flag;
        }

        [Test]
        public void ItemFollowsThePipesItConnects()
        {
            GraphBuilder b = RunWithItem("M_Pipe Gate Valve - Flanged", 20.0);
            var types = new FakeTypes();

            SizingReport report = SizingEngine.Size(b.Graph, Rules(), 0.001, types);
            FittingResult item = report.Fittings[0];

            Assert.Equal(0.040, report.Pipes[0].NewNominalM, 1e-9);
            Assert.Equal(0.040, report.Pipes[1].NewNominalM, 1e-9);
            Assert.Equal(1, report.Fittings.Count);
            Assert.Equal(0.020, item.CurrentSizeM, 1e-9);
            Assert.True(item.HasTargetSize, "The item must get a target size.");
            Assert.Equal(0.040, item.TargetSizeM, 1e-9);
            Assert.True(item.Changed, "A type change is proposed.");
            Assert.True(Has(item, FittingStatus.Resize));
            Assert.Equal("T40", item.NewTypeKey);
            Assert.Equal("DN40", item.NewTypeName);
            Assert.Equal(1, types.Requests.Count);
            Assert.Equal(0.040, types.Requests[0], 1e-9);
            Assert.Equal(2, item.PipeKeys.Count);
            Assert.True(item.PipeKeys.Contains("P1") && item.PipeKeys.Contains("P2"), "Both pipes are listed.");
            Assert.True(item.IsAccessory, "A gate valve is an accessory.");
            Assert.Equal("Pump", item.EquipmentName);

            Assert.False(item.CanApply, "Nothing is applied until the user ticks the row.");
            item.Apply = true;
            Assert.True(item.CanApply, "A proposed type change can be applied.");
        }

        [Test]
        public void WithoutATypeProviderTheItemIsOnlyReported()
        {
            GraphBuilder b = RunWithItem("M_Pipe Gate Valve - Flanged", 20.0);

            FittingResult item = SizingEngine.Size(b.Graph, Rules(), 0.001).Fittings[0];

            Assert.True(Has(item, FittingStatus.NoMatchingType));
            Assert.False(item.Changed);
            Assert.Null(item.NewTypeKey);
            Assert.False(item.CanApply);
            Assert.Contains(item.Notes, "needs a type");
        }

        [Test]
        public void ItemOfTheRightSizeIsLeftAlone()
        {
            GraphBuilder b = RunWithItem("M_Pipe Gate Valve - Flanged", 40.0);
            var types = new FakeTypes();

            FittingResult item = SizingEngine.Size(b.Graph, Rules(), 0.001, types).Fittings[0];

            Assert.True(Has(item, FittingStatus.Ok));
            Assert.False(item.Changed);
            Assert.False(item.HasTargetSize);
            Assert.Equal(0, types.Requests.Count, "No type is looked up for an item that fits.");
        }

        [Test]
        public void ValveLossIsPartOfTheRunTotal()
        {
            GraphBuilder b = RunWithItem("M_Pipe Gate Valve - Flanged", 20.0);

            SizingReport report = SizingEngine.Size(b.Graph, Rules(), 0.001, new FakeTypes());
            FittingResult item = report.Fittings[0];
            PathResult path = report.Paths[0];

            double velocity = HydraulicCalculator.Velocity(0.001, report.Pipes[0].NewInnerM);
            double expectedValve = 0.5 * 0.2 * WaterDensity * velocity * velocity;

            Assert.Same(FittingLossSource.Typical, item.LossSource);
            Assert.Same(FittingLossMethod.Coefficient, item.LossMethod);
            Assert.Equal(0.2, item.LossCoefficient, 1e-12);
            Assert.Equal(velocity, item.Velocity, 1e-12);
            Assert.Equal(expectedValve, item.LossPa, 1e-9);
            Assert.True(Has(item, FittingStatus.LossFromTypical));
            Assert.False(item.NeedsAllowance, "An item with a loss value gets no allowance.");

            Assert.Equal(report.Pipes[0].HeadLossPa + report.Pipes[1].HeadLossPa, path.PipeLossPa, 1e-9);
            Assert.Equal(expectedValve, path.FittingLossPa, 1e-9);
            Assert.Equal(0.0, path.AllowancePa, 1e-12);
            Assert.Equal(path.PipeLossPa + path.FittingLossPa, path.TotalHeadLossPa, 1e-9);
            Assert.False(path.HasUnknownFittingLoss);

            Assert.Equal(3, path.Items.Count);
            Assert.Same(PathItemKind.Pipe, path.Items[0].Kind);
            Assert.Same(PathItemKind.Fitting, path.Items[1].Kind);
            Assert.Same(PathItemKind.Pipe, path.Items[2].Kind);
            Assert.Contains(path.Items[1].Detail, "typical K = 0.2");
            Assert.Equal(expectedValve, path.Items[1].LossPa, 1e-9);
            Assert.Equal(0.040, path.Items[1].SizeM, 1e-9);
        }

        [Test]
        public void ProposedTypeSuppliesTheLossData()
        {
            GraphBuilder b = RunWithItem("M_Pipe Gate Valve - Flanged", 20.0);
            var types = new FakeTypes(FittingLossData.FromCv(120.0));

            FittingResult item = SizingEngine.Size(b.Graph, Rules(), 0.001, types).Fittings[0];

            Assert.Same(FittingLossSource.Family, item.LossSource);
            Assert.Same(FittingLossMethod.Cv, item.LossMethod);
            Assert.Equal(120.0, item.LossCv, 1e-12);
            Assert.Equal(FittingLossCalculator.FromCv(120.0, 0.001, WaterDensity), item.LossPa, 1e-9);
            Assert.True(Has(item, FittingStatus.LossFromFamily));
            Assert.Contains(SizingEngine.DescribeLoss(item), "Cv = 120");
        }

        [Test]
        public void FamilyLossWinsOverTheTypicalValue()
        {
            GraphBuilder b = RunWithItem("M_Pipe Gate Valve - Flanged", 20.0, FittingLossData.FromCoefficient(0.5));

            FittingResult item = SizingEngine.Size(b.Graph, Rules(), 0.001, new FakeTypes()).Fittings[0];

            double velocity = HydraulicCalculator.Velocity(0.001, 0.04094);
            Assert.Same(FittingLossSource.Family, item.LossSource);
            Assert.Equal(0.5, item.LossCoefficient, 1e-12);
            Assert.Equal(0.5 * WaterDensity * velocity * velocity / 2.0, item.LossPa, 1e-9);
            Assert.Contains(SizingEngine.DescribeLoss(item), "K = 0.5 from the family");
        }

        [Test]
        public void TypicalValuesCanBeTurnedOff()
        {
            GraphBuilder b = RunWithItem("M_Pipe Gate Valve - Flanged", 20.0);
            RuleSet rules = Rules();
            rules.UseTypicalFittingLosses = false;

            SizingReport report = SizingEngine.Size(b.Graph, rules, 0.001, new FakeTypes());
            FittingResult item = report.Fittings[0];
            PathResult path = report.Paths[0];

            Assert.True(Has(item, FittingStatus.NoLossData));
            Assert.Equal(0.0, item.LossPa, 1e-12);
            Assert.True(item.NeedsAllowance);
            Assert.Equal(path.PipeLossPa * 0.2, path.AllowancePa, 1e-9);
            Assert.Equal(path.PipeLossPa * 1.2, path.TotalHeadLossPa, 1e-9);
        }

        [Test]
        public void TotalHeadLossUpsizesTheRunAndTheValve()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 1.0, 20.0);
            NetworkNode valve = b.Fitting("V1", family: "Globe Valve", sizeMm: 20.0, accessory: true);
            NetworkNode p2 = b.Pipe("P2", 1.0, 20.0);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, valve, 0);
            b.Connect(valve, 1, p2, 0);
            b.DeadEnd(p2, 1);

            RuleSet rules = Rules();
            rules.MaxTotalHeadLossPa = 1000.0;

            SizingReport report = SizingEngine.Size(b.Graph, rules, 0.001, new FakeTypes());
            FittingResult item = report.Fittings[0];
            PathResult path = report.Paths[0];

            // At DN40 the globe valve (K = 10) alone loses about 2.9 kPa.
            Assert.True(report.Pipes[0].NewNominalM > 0.040, "The pipes must be increased.");
            Assert.Equal(report.Pipes[0].NewNominalM, report.Pipes[1].NewNominalM, 1e-9);
            Assert.Equal(report.Pipes[0].NewNominalM, item.TargetSizeM, 1e-9);
            Assert.True(item.Changed);
            Assert.True(path.Complies, "The run must comply.");
            Assert.True(path.TotalHeadLossPa <= 1000.0, "The limit must be respected.");

            double velocity = HydraulicCalculator.Velocity(0.001, report.Pipes[0].NewInnerM);
            Assert.Equal(0.5 * 10.0 * WaterDensity * velocity * velocity, item.LossPa, 1e-9);
            Assert.Equal(path.PipeLossPa + item.LossPa, path.TotalHeadLossPa, 1e-9);
        }

        [Test]
        public void ItemBetweenDifferentSizesIsLeftAlone()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0, 20.0, system: "Chilled Water");
            NetworkNode item = b.Fitting("V1", family: "M_Pipe Gate Valve - Flanged", sizeMm: 20.0, accessory: true);
            NetworkNode p2 = b.Pipe("P2", 10.0, 25.0, system: "Domestic Water");
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, item, 0);
            b.Connect(item, 1, p2, 0);
            b.DeadEnd(p2, 1);

            RuleSet rules = Rules();
            rules.SystemFilter = "Chilled";
            var types = new FakeTypes();

            SizingReport report = SizingEngine.Size(b.Graph, rules, 0.001, types);
            FittingResult item2 = report.Fittings[0];

            Assert.Equal(0.040, report.Pipes[0].NewNominalM, 1e-9);
            Assert.False(report.Pipes[1].HasNewSize, "The filtered pipe keeps its size.");
            Assert.True(Has(item2, FittingStatus.DifferentSizes));
            Assert.False(item2.Changed);
            Assert.Null(item2.NewTypeKey);
            Assert.Equal(0, types.Requests.Count);
            Assert.Contains(item2.Notes, "different sizes");
        }

        [Test]
        public void SizeCodedNinetyDegreeElbowFollowsDownstreamPipeWhenPipeSizesDiffer()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            var upstreamSizes = new List<PipeSize>
            {
                new PipeSize(0.020, 0.016, 0.0213),
                new PipeSize(0.040, 0.035, 0.0422)
            };
            var downstreamSizes = new List<PipeSize>
            {
                new PipeSize(0.025, 0.020, 0.0267),
                new PipeSize(0.032, 0.026, 0.0334),
                new PipeSize(0.040, 0.035, 0.0422)
            };
            NetworkNode upstream = b.Pipe(
                "P1", 10.0, 20.0, 16.0, system: "Chilled Water", sizes: upstreamSizes, connectorMm: 20.0);
            NetworkNode elbow = b.Fitting(
                "E1", family: "B.I 90 degree elbow", sizeMm: 20.0, portSizesMm: new[] { 20.0, 25.0 });
            NetworkNode downstream = b.Pipe(
                "P2", 10.0, 25.0, 20.0, system: "Domestic Water", sizes: downstreamSizes, connectorMm: 25.0);
            b.Connect(b.Root, 0, upstream, 0);
            b.Connect(upstream, 1, elbow, 0);
            b.Connect(elbow, 1, downstream, 0);
            b.DeadEnd(downstream, 1);

            RuleSet rules = Rules();
            rules.SystemFilter = "Domestic";
            var types = new FakeTypes();

            SizingReport report = SizingEngine.Size(b.Graph, rules, 0.001, types);
            FittingResult result = report.Fittings[0];

            Assert.False(report.Pipes[0].HasNewSize, "The upstream pipe is outside the selected system.");
            Assert.True(report.Pipes[1].HasNewSize, "The downstream pipe is resized.");
            Assert.True(result.Changed, "The elbow should switch to the downstream pipe size.");
            Assert.True(Has(result, FittingStatus.Resize));
            Assert.False(Has(result, FittingStatus.DifferentSizes));
            Assert.Equal(report.Pipes[1].NewNominalM, result.TargetSizeM, 1e-9);
            Assert.Equal(report.Pipes[1].NewNominalM, types.Requests[0], 1e-9);
            Assert.Contains(result.Notes, "downstream pipe");
            Assert.Contains(result.Notes, "upstream side");
        }

        [Test]
        public void ItemReachesPipesThroughOtherItems()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0, 20.0);
            NetworkNode flange = b.Fitting("F1", family: "Flange", sizeMm: 20.0);
            NetworkNode valve = b.Fitting("V1", family: "Gate Valve", sizeMm: 20.0, accessory: true);
            NetworkNode p2 = b.Pipe("P2", 10.0, 20.0);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, flange, 0);
            b.Connect(flange, 1, valve, 0);
            b.Connect(valve, 1, p2, 0);
            b.DeadEnd(p2, 1);

            SizingReport report = SizingEngine.Size(b.Graph, Rules(), 0.001, new FakeTypes());

            Assert.Equal(2, report.Fittings.Count);
            foreach (FittingResult item in report.Fittings)
            {
                Assert.Equal(0.040, item.TargetSizeM, 1e-9);
                Assert.True(item.Changed);
            }
        }

        [Test]
        public void ItemWithoutPipesIsReported()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode item = b.Fitting("V1", family: "Gate Valve", sizeMm: 20.0, accessory: true);
            b.Connect(b.Root, 0, item, 0);
            b.DeadEnd(item, 1);

            SizingReport report = SizingEngine.Size(b.Graph, Rules(), 0.001, new FakeTypes());

            Assert.Equal(1, report.Fittings.Count);
            Assert.True(Has(report.Fittings[0], FittingStatus.NoPipes));
            Assert.Equal(0, report.Paths.Count);
        }

        [Test]
        public void LimitThatNoSizeCanMeetLeavesThePipesAlone()
        {
            GraphBuilder b = RunWithItem("Custom Valve", 20.0, FittingLossData.FromCv(5.0));
            RuleSet rules = Rules();
            rules.MaxTotalHeadLossPa = 1000.0;

            SizingReport report = SizingEngine.Size(b.Graph, rules, 0.001, new FakeTypes());
            PathResult path = report.Paths[0];

            // The valve alone loses about 69 kPa whatever the pipe size.
            Assert.Equal(0.040, report.Pipes[0].NewNominalM, 1e-9);
            Assert.Equal(0.040, report.Pipes[1].NewNominalM, 1e-9);
            Assert.False(path.Complies, "The run cannot comply.");
            Assert.True(path.TotalHeadLossPa > 1000.0);
            bool warned = false;
            foreach (string warning in report.Warnings)
            {
                if (warning.IndexOf("cannot be met", System.StringComparison.OrdinalIgnoreCase) >= 0) warned = true;
            }

            Assert.True(warned, "An unresolvable run must be reported.");
        }

        [Test]
        public void ConnectorDrivenReducerFollowsEachPipeSeparately()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            var firstSizes = new List<PipeSize> { new PipeSize(0.020, 0.016, 0.0213) };
            var secondSizes = new List<PipeSize> { new PipeSize(0.025, 0.020, 0.0267) };
            NetworkNode p1 = b.Pipe("P1", 10.0, 20.0, 16.0, sizes: firstSizes, connectorMm: 20.0);
            NetworkNode reducer = b.Fitting(
                "R1", family: "B.I. Sch 40 Reducer", sizeMm: 15.0,
                portSizesMm: new[] { 15.0, 20.0 });
            NetworkNode p2 = b.Pipe("P2", 10.0, 25.0, 20.0, sizes: secondSizes, connectorMm: 25.0);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, reducer, 0);
            b.Connect(reducer, 1, p2, 0);
            b.DeadEnd(p2, 1);

            var types = new FakeTypes();
            var connectors = new FakeConnectorResizer();
            SizingReport report = SizingEngine.Size(b.Graph, Rules(), 0.001, types, connectors);
            FittingResult item = report.Fittings[0];

            Assert.True(Has(item, FittingStatus.ConnectorResize), "The reducer follows its connectors.");
            Assert.True(item.Changed);
            Assert.True(item.HasProposal);
            Assert.Null(item.NewTypeKey);
            Assert.Equal(0, types.Requests.Count, "A connector-driven item does not need a new type.");
            Assert.Equal(1, connectors.Requests);
            Assert.False(item.HasCurrentSize, "A reducer has no single common size.");
            Assert.Equal(2, item.CurrentConnectorSizes.Count);
            Assert.Equal(2, item.ConnectorTargets.Count);
            Assert.Equal(0.020, item.ConnectorTargets["R1|port:0"], 1e-9);
            Assert.Equal(0.025, item.ConnectorTargets["R1|port:1"], 1e-9);
            Assert.False(Has(item, FittingStatus.SizeUnknown));
            Assert.False(Has(item, FittingStatus.DifferentSizes));
            Assert.False(Has(item, FittingStatus.NoMatchingType));
            Assert.Contains(item.Notes, "different sizes");

            Assert.False(item.CanApply, "Nothing is applied until the user ticks the row.");
            item.Apply = true;
            Assert.True(item.CanApply, "A connector resize can be applied without a type key.");
        }

        [Test]
        public void ConnectorDrivenItemCanFollowPipesWhenItsCurrentConnectorSizesAreUnreadable()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0, 20.0, 16.0, connectorMm: 21.3);
            NetworkNode item = b.Fitting("V1", family: "Connector-driven Valve", sizeMm: 0.0, accessory: true);
            NetworkNode p2 = b.Pipe("P2", 10.0, 20.0, 16.0, connectorMm: 21.3);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, item, 0);
            b.Connect(item, 1, p2, 0);
            b.DeadEnd(p2, 1);

            var types = new FakeTypes();
            var connectors = new FakeConnectorResizer();
            SizingReport report = SizingEngine.Size(b.Graph, Rules(), 0.001, types, connectors);
            FittingResult result = report.Fittings[0];

            Assert.True(report.Pipes[0].Changed, "The connected pipes have a new design size.");
            Assert.Equal(0, result.CurrentConnectorSizes.Count,
                "The family does not expose its current connector diameters.");
            Assert.True(Has(result, FittingStatus.ConnectorResize),
                "A missing current radius must not block a target derived from the pipes.");
            Assert.True(result.HasProposal);
            Assert.Equal(1, connectors.Requests);
            Assert.Equal(0, types.Requests.Count);
            Assert.Equal(2, result.ConnectorTargets.Count);
            Assert.Equal(report.Pipes[0].NewConnectorM, result.ConnectorTargets["V1|port:0"], 1e-9);
            Assert.Equal(report.Pipes[1].NewConnectorM, result.ConnectorTargets["V1|port:1"], 1e-9);
        }

        [Test]
        public void TypeProposalsUseNominalDiameters()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0, 20.0, 20.96,
                sizes: StandardPipeSizes.MetricSteelSchedule40(), connectorMm: 20.0);
            NetworkNode valve = b.Fitting("V1", family: "Size-coded Valve", sizeMm: 20.0, accessory: true);
            NetworkNode p2 = b.Pipe("P2", 10.0, 20.0, 20.96,
                sizes: StandardPipeSizes.MetricSteelSchedule40(), connectorMm: 20.0);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, valve, 0);
            b.Connect(valve, 1, p2, 0);
            b.DeadEnd(p2, 1);

            var types = new FakeTypes();
            FittingResult item = SizingEngine.Size(b.Graph, Rules(), 0.001, types).Fittings[0];

            // The pipe is resized to DN40; the fitting connector target must follow the
            // nominal diameter (40 mm), not the outer pipe wall diameter (48.3 mm).
            Assert.Equal(0.040, FirstRequest(types), 1e-9);
            Assert.Equal(0.040, item.TargetSizeM, 1e-9);
            Assert.True(Has(item, FittingStatus.Resize));
            Assert.True(item.Changed);
        }

        [Test]
        public void ConnectorDrivenItemUsesNominalDiameterNotOuterDiameter()
        {
            // DN250: nominal 250 mm, outer 273.1 mm. The connector target must be the
            // nominal diameter (what Revit's pipe Diameter parameter and connector use),
            // not the outer/physical pipe wall diameter.
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0, 20.0, 20.96,
                sizes: StandardPipeSizes.MetricSteelSchedule40(), connectorMm: 20.0);
            NetworkNode tap = b.Fitting("Tap", family: "B.I. Pipe Spud - BI Tap", sizeMm: 20.0);
            NetworkNode p2 = b.Pipe("P2", 10.0, 20.0, 20.96,
                sizes: StandardPipeSizes.MetricSteelSchedule40(), connectorMm: 20.0);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, tap, 0);
            b.Connect(tap, 1, p2, 0);
            b.DeadEnd(p2, 1);

            var connectors = new FakeConnectorResizer();
            SizingReport report = SizingEngine.Size(b.Graph, Rules(), 0.08, null, connectors);

            Assert.True(report.Pipes[0].Changed);
            Assert.Equal(0.250, report.Pipes[0].NewNominalM, 1e-9);

            FittingResult result = report.Fittings[0];
            Assert.True(Has(result, FittingStatus.ConnectorResize));
            Assert.Equal(0.250, result.ConnectorTargets["Tap|port:0"], 1e-9);
            Assert.Equal(0.250, result.ConnectorTargets["Tap|port:1"], 1e-9);
        }

        [Test]
        public void EqualTeeConnectorTargetsUseNominalDiameterForAllPorts()
        {
            // Equal tee (3 ports) where all connected pipes remain DN20. The tee is
            // still at DN15, so it needs connector resize. All targets must use the
            // nominal diameter (20 mm), not the outer diameter (26.7 mm).
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0, 20.0, 20.96,
                sizes: StandardPipeSizes.MetricSteelSchedule40(), connectorMm: 20.0);
            NetworkNode tee = b.Fitting("Tee", 3, family: "Equal Tee - Generic", sizeMm: 15.0);
            NetworkNode p2 = b.Pipe("P2", 10.0, 20.0, 20.96,
                sizes: StandardPipeSizes.MetricSteelSchedule40(), connectorMm: 20.0);
            NetworkNode p3 = b.Pipe("P3", 5.0, 20.0, 20.96,
                sizes: StandardPipeSizes.MetricSteelSchedule40(), connectorMm: 20.0);
            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, tee, 0);
            b.Connect(tee, 1, p2, 0);
            b.Connect(tee, 2, p3, 0);
            b.DeadEnd(p2, 1);
            b.DeadEnd(p3, 1);

            RuleSet rules = Rules();
            rules.KeepCompliantSizes = true;
            rules.MaxGradientPaPerM = null;

            var connectors = new FakeConnectorResizer();
            SizingReport report = SizingEngine.Size(b.Graph, rules, 0.0006, null, connectors);

            // All pipes stay DN20.
            Assert.False(report.Pipes[0].Changed);
            Assert.False(report.Pipes[1].Changed);
            Assert.False(report.Pipes[2].Changed);

            FittingResult result = report.Fittings[0];
            Assert.True(Has(result, FittingStatus.ConnectorResize));

            // All three connector targets must be the nominal diameter (20 mm).
            // DN20 outer diameter is 26.7 mm — that would be the wrong value.
            Assert.Equal(3, result.ConnectorTargets.Count);
            Assert.Equal(0.020, result.ConnectorTargets["Tee|port:0"], 1e-9);
            Assert.Equal(0.020, result.ConnectorTargets["Tee|port:1"], 1e-9);
            Assert.Equal(0.020, result.ConnectorTargets["Tee|port:2"], 1e-9);
        }

        private static double FirstRequest(FakeTypes types)
        {
            Assert.Equal(1, types.Requests.Count);
            return types.Requests[0];
        }

        [Test]
        public void MergeKeepsTheLargerFlowOfSharedItems()
        {
            SizingReport first = SizingEngine.Size(RunWithItem("Gate Valve", 20.0).Graph, Rules(), 0.001);
            SizingReport second = SizingEngine.Size(RunWithItem("Gate Valve", 20.0).Graph, Rules(), 0.005);

            SizingReport merged = SizingReport.Merge(new[] { first, second });

            Assert.Equal(1, merged.Fittings.Count);
            Assert.Equal(0.005, merged.Fittings[0].FlowM3s, 1e-12);
            Assert.Equal(0.080, merged.Fittings[0].TargetSizeM, 1e-9);
            bool warned = false;
            foreach (string warning in merged.Warnings)
            {
                if (warning.IndexOf("fitting", System.StringComparison.OrdinalIgnoreCase) >= 0) warned = true;
            }

            Assert.True(warned, "A shared item must be reported.");
        }
    }
}
