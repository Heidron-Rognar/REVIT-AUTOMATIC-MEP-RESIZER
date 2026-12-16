using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Core.Tests
{
    public sealed class FlowSolverTests
    {
        private static FlowBasis BasisOf(GraphBuilder builder, NetworkNode pipe)
        {
            PipeFlow flow;
            Assert.True(builder.FlowSolver.PipeFlows.TryGetValue(pipe.Index, out flow), "No flow for " + pipe.Name);
            return flow.Basis;
        }

        private static bool HasWarning(FlowSolution solution, string text)
        {
            foreach (string warning in solution.Warnings)
            {
                if (warning.IndexOf(text, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            return false;
        }

        [Test]
        public void SinglePipeToOpenEndCarriesTheEquipmentFlow()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            b.Connect(b.Root, 0, p1, 0);
            b.DeadEnd(p1, 1);

            b.Solve(1.0);

            Assert.Equal(1.0, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.Same(FlowBasis.UpstreamBalance, BasisOf(b, p1));
            Assert.Equal(0, b.FlowSolver.Warnings.Count);
            Assert.Equal(-1, b.FlowSolver.ParentNode[b.Graph.RootIndex]);
        }

        [Test]
        public void MissingOpenStubOutFlowProducesAWarning()
        {
            var b = new GraphBuilder("Pump");
            double sourceFlow = 0.005;
            NetworkPort outlet = b.AddRootPort(PortDirection.Out);
            outlet.FlowM3s = sourceFlow;
            NetworkNode pipe = b.Pipe("Tenant branch", 5.0);
            b.Connect(b.Root, 0, pipe, 0);
            AddStubOutDemand(b, pipe, null, "Tenant");

            b.Solve(sourceFlow * 1000.0);

            Assert.True(HasWarning(b.FlowSolver, "No flow was entered for open stub-out"),
                "The user should be told when an open-end demand is missing.");
            Assert.Equal(sourceFlow * 1000.0, b.FlowLitersPerSecond(pipe.Index), 1e-12);

            SizingReport report = SizingEngine.Size(b.Graph, new RuleSet
            {
                Name = "Missing tenant demand",
                MaxVelocity = 2.0,
                MaxGradientPaPerM = null
            }, sourceFlow);
            bool reportWarns = false;
            foreach (string warning in report.Warnings)
            {
                if (warning.IndexOf("No flow was entered for open stub-out", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    reportWarns = true;
            }
            Assert.True(reportWarns, "The sizing report should surface the stub-out warning.");
        }

        [Test]
        public void FittingsAndAccessoriesPassTheFlowThrough()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode valve = b.Fitting("Valve");
            NetworkNode p2 = b.Pipe("P2", 5.0);
            NetworkNode elbow = b.Fitting("Elbow");
            NetworkNode p3 = b.Pipe("P3", 8.0);

            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, valve, 0);
            b.Connect(valve, 1, p2, 0);
            b.Connect(p2, 1, elbow, 0);
            b.Connect(elbow, 1, p3, 0);
            b.DeadEnd(p3, 1);

            b.Solve(2.5);

            Assert.Equal(2.5, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.Equal(2.5, b.FlowLitersPerSecond(p2.Index), 1e-12);
            Assert.Equal(2.5, b.FlowLitersPerSecond(p3.Index), 1e-12);
            Assert.Equal(0, b.FlowSolver.Warnings.Count);
        }

        [Test]
        public void BranchesCarryTheFlowOfTheEquipmentBeyondThem()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode tee = b.Fitting("Tee", 3);
            NetworkNode p2 = b.Pipe("P2", 4.0);
            NetworkNode p3 = b.Pipe("P3", 6.0);
            NetworkNode coilA = b.Equipment("Coil A");
            NetworkNode coilB = b.Equipment("Coil B");

            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, tee, 0);
            b.Connect(tee, 1, p2, 0);
            b.Connect(tee, 2, p3, 0);
            b.EquipmentTerminal(p2, 1, coilA, PortDirection.In, 0.4, "Coil A");
            b.EquipmentTerminal(p3, 1, coilB, PortDirection.In, 0.6, "Coil B");

            b.Solve(1.0);

            Assert.Equal(1.0, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.Equal(0.4, b.FlowLitersPerSecond(p2.Index), 1e-12);
            Assert.Equal(0.6, b.FlowLitersPerSecond(p3.Index), 1e-12);
            Assert.Same(FlowBasis.DownstreamEquipment, BasisOf(b, p2));
            Assert.Same(FlowBasis.DownstreamEquipment, BasisOf(b, p3));
            Assert.Equal(0, b.FlowSolver.Warnings.Count);
        }

        [Test]
        public void SupplyAndReturnSidesAreIndependent()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            b.AddRootPort(PortDirection.In);
            NetworkNode supply = b.Pipe("Supply", 12.0);
            NetworkNode ret = b.Pipe("Return", 12.0);

            b.Connect(b.Root, 0, supply, 0);
            b.Connect(b.Root, 1, ret, 1); // the return enters the pump at its second connector
            b.DeadEnd(supply, 1);
            b.DeadEnd(ret, 0);

            b.Solve(3.0);

            Assert.Equal(3.0, b.FlowLitersPerSecond(supply.Index), 1e-12);
            Assert.Equal(3.0, b.FlowLitersPerSecond(ret.Index), 1e-12);
        }

        [Test]
        public void SeveralOutletsAreReportedAsSeparateRuns()
        {
            var b = new GraphBuilder("Manifold");
            b.AddRootPort(PortDirection.Out);
            b.AddRootPort(PortDirection.Out);
            NetworkNode first = b.Pipe("First", 10.0);
            NetworkNode second = b.Pipe("Second", 10.0);

            b.Connect(b.Root, 0, first, 0);
            b.Connect(b.Root, 1, second, 0);
            b.DeadEnd(first, 1);
            b.DeadEnd(second, 1);

            b.Solve(1.0);

            Assert.Equal(1.0, b.FlowLitersPerSecond(first.Index), 1e-12);
            Assert.Equal(1.0, b.FlowLitersPerSecond(second.Index), 1e-12);
            Assert.True(HasWarning(b.FlowSolver, "separate runs"), "The unknown split must be reported.");
        }

        [Test]
        public void SupplyAndReturnAreNotSeparateRuns()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            b.AddRootPort(PortDirection.In);
            NetworkNode supply = b.Pipe("Supply", 10.0);
            NetworkNode ret = b.Pipe("Return", 10.0);

            b.Connect(b.Root, 0, supply, 0);
            b.Connect(b.Root, 1, ret, 1);
            b.DeadEnd(supply, 1);
            b.DeadEnd(ret, 0);

            b.Solve(1.0);

            Assert.False(HasWarning(b.FlowSolver, "separate runs"), "A pump with one supply and one return is one run.");
            Assert.Equal(0, b.FlowSolver.Warnings.Count);
        }

        [Test]
        public void ReturnRunIsSizedFromTheEquipmentFeedingIt()
        {
            // The pump draws 1 L/s; two units feed the return main with 0.6 and 0.4 L/s.
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.In);
            NetworkNode main = b.Pipe("Main", 10.0);
            NetworkNode tee = b.Fitting("Tee", 3);
            NetworkNode branchA = b.Pipe("Branch A", 3.0);
            NetworkNode branchB = b.Pipe("Branch B", 3.0);
            NetworkNode unitA = b.Equipment("Unit A");
            NetworkNode unitB = b.Equipment("Unit B");

            b.Connect(b.Root, 0, main, 1);
            b.Connect(main, 0, tee, 0);
            b.Connect(tee, 1, branchA, 0);
            b.Connect(tee, 2, branchB, 0);
            b.EquipmentTerminal(branchA, 1, unitA, PortDirection.Out, 0.6, "Unit A");
            b.EquipmentTerminal(branchB, 1, unitB, PortDirection.Out, 0.4, "Unit B");

            b.Solve(1.0);

            Assert.Equal(1.0, b.FlowLitersPerSecond(main.Index), 1e-12);
            Assert.Equal(0.6, b.FlowLitersPerSecond(branchA.Index), 1e-12);
            Assert.Equal(0.4, b.FlowLitersPerSecond(branchB.Index), 1e-12);
            Assert.Equal(0, b.FlowSolver.Warnings.Count);
        }

        [Test]
        public void EquipmentWithoutAFlowValueDoesNotCountAsKnown()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode coil = b.Equipment("Coil");

            b.Connect(b.Root, 0, p1, 0);
            b.EquipmentTerminal(p1, 1, coil, PortDirection.In, null, "Coil");

            b.Solve(1.5);

            Assert.Equal(1.5, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.Same(FlowBasis.UpstreamBalance, BasisOf(b, p1));
            Assert.False(HasWarning(b.FlowSolver, "full equipment flow"), "A known root flow must not be reported as assumed.");
        }

        [Test]
        public void EquipmentWithoutADirectionIsTreatedAsAConsumer()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode coil = b.Equipment("Coil");

            b.Connect(b.Root, 0, p1, 0);
            b.EquipmentTerminal(p1, 1, coil, PortDirection.Bidirectional, 0.7, "Coil");

            b.Solve(0.5);

            // Both sides are known: the larger flow wins and the difference is reported.
            Assert.Equal(0.7, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.Same(FlowBasis.DownstreamEquipment, BasisOf(b, p1));
            Assert.True(HasWarning(b.FlowSolver, "disagree"), "A mismatch warning is expected.");
        }

        [Test]
        public void EquipmentWithSeveralUnknownDirectionsIsSummed()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode tee = b.Fitting("Tee", 3);
            NetworkNode p2 = b.Pipe("P2", 4.0);
            NetworkNode p3 = b.Pipe("P3", 6.0);
            NetworkNode coilA = b.Equipment("Coil A");
            NetworkNode coilB = b.Equipment("Coil B");

            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, tee, 0);
            b.Connect(tee, 1, p2, 0);
            b.Connect(tee, 2, p3, 0);
            b.EquipmentTerminal(p2, 1, coilA, PortDirection.Bidirectional, 0.6, "Coil A");
            b.EquipmentTerminal(p3, 1, coilB, PortDirection.Bidirectional, 0.4, "Coil B");

            b.Solve(1.0);

            Assert.Equal(1.0, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.Equal(0.6, b.FlowLitersPerSecond(p2.Index), 1e-12);
            Assert.Equal(0.4, b.FlowLitersPerSecond(p3.Index), 1e-12);
            Assert.Equal(0, b.FlowSolver.Warnings.Count);
        }

        [Test]
        public void MismatchBetweenEquipmentFlowsUsesTheLargerValueAndWarns()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode coil = b.Equipment("Coil");

            b.Connect(b.Root, 0, p1, 0);
            b.EquipmentTerminal(p1, 1, coil, PortDirection.In, 0.8, "Coil");

            b.Solve(1.0);

            Assert.Equal(1.0, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.True(HasWarning(b.FlowSolver, "disagree"), "A mismatch warning is expected.");
            Assert.True(HasWarning(b.FlowSolver, "P1"), "The warning must name the pipe.");
        }

        [Test]
        public void SmallMismatchIsTolerated()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode coil = b.Equipment("Coil");

            b.Connect(b.Root, 0, p1, 0);
            b.EquipmentTerminal(p1, 1, coil, PortDirection.In, 0.995, "Coil");

            b.Solve(1.0);

            Assert.Equal(1.0, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.False(HasWarning(b.FlowSolver, "disagree"), "A 0.5 % difference is within tolerance.");
        }

        [Test]
        public void LoopThroughTheEquipmentIsSizedForTheEquipmentFlow()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            b.AddRootPort(PortDirection.In);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode teeA = b.Fitting("Tee A", 3);
            NetworkNode p2 = b.Pipe("P2", 10.0);
            NetworkNode teeB = b.Fitting("Tee B", 3);
            NetworkNode p3 = b.Pipe("P3", 10.0);

            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, teeA, 0);
            b.Connect(teeA, 1, p2, 0);
            b.Connect(p2, 1, teeB, 0);
            b.Connect(teeB, 1, p3, 0);
            b.Connect(p3, 1, b.Root, 1);

            b.Solve(1.2);

            Assert.Equal(1.2, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.Equal(1.2, b.FlowLitersPerSecond(p2.Index), 1e-12);
            Assert.Equal(1.2, b.FlowLitersPerSecond(p3.Index), 1e-12);
            Assert.Same(FlowBasis.LoopConservative, BasisOf(b, p2));
            Assert.True(HasWarning(b.FlowSolver, "loop"), "Loops must be reported.");
        }

        [Test]
        public void LoopBesideTheRunDoesNotHideTheRun()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode teeA = b.Fitting("Tee A", 3);
            NetworkNode p2 = b.Pipe("P2", 10.0);
            NetworkNode teeB = b.Fitting("Tee B", 3);
            NetworkNode p3 = b.Pipe("P3", 10.0);
            NetworkNode p4 = b.Pipe("P4", 10.0);

            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, teeA, 0);
            b.Connect(teeA, 1, p2, 0);
            b.Connect(p2, 1, teeB, 0);
            b.Connect(teeB, 1, p3, 0);
            b.Connect(p3, 1, teeA, 2);
            b.Connect(teeB, 2, p4, 0);
            b.DeadEnd(p4, 1);

            b.Solve(2.0);

            Assert.Equal(2.0, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.Equal(2.0, b.FlowLitersPerSecond(p4.Index), 1e-12);
            Assert.Same(FlowBasis.UpstreamBalance, BasisOf(b, p1));
            Assert.Same(FlowBasis.UpstreamBalance, BasisOf(b, p4));
            Assert.Equal(2.0, b.FlowLitersPerSecond(p2.Index), 1e-12);
            Assert.Equal(2.0, b.FlowLitersPerSecond(p3.Index), 1e-12);
            Assert.Same(FlowBasis.LoopConservative, BasisOf(b, p2));
            Assert.Same(FlowBasis.LoopConservative, BasisOf(b, p3));
        }

        [Test]
        public void BranchOffALoopThroughTheEquipmentFallsBackToTheEquipmentFlow()
        {
            // Two connectors of the pump reach the same header: the split between them is
            // unknown, so a pipe leaving that header is sized for the full equipment flow.
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode header = b.Fitting("Header", 3);
            NetworkNode p2 = b.Pipe("P2", 10.0);
            NetworkNode p3 = b.Pipe("P3", 10.0);

            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 1, header, 0);
            b.Connect(header, 1, p2, 0);
            b.Connect(p2, 1, b.Root, 1);
            b.Connect(header, 2, p3, 0);
            b.DeadEnd(p3, 1);

            b.Solve(1.0);

            Assert.Equal(1.0, b.FlowLitersPerSecond(p3.Index), 1e-12);
            Assert.Same(FlowBasis.AssumedSourceFlow, BasisOf(b, p3));
            Assert.True(HasWarning(b.FlowSolver, "full equipment flow"), "The assumption must be reported.");
            Assert.Same(FlowBasis.LoopConservative, BasisOf(b, p1));
            Assert.Same(FlowBasis.LoopConservative, BasisOf(b, p2));
        }

        [Test]
        public void PerConnectorRootFlowsOverrideTheEquipmentFallbackIndependently()
        {
            var b = new GraphBuilder("Manifold");
            NetworkPort firstPort = b.AddRootPort(PortDirection.Out);
            NetworkPort secondPort = b.AddRootPort(PortDirection.Out);
            firstPort.FlowM3s = 0.25 / 1000.0;
            secondPort.FlowM3s = 0.75 / 1000.0;

            NetworkNode first = b.Pipe("First", 10.0);
            NetworkNode second = b.Pipe("Second", 10.0);
            b.Connect(b.Root, 0, first, 0);
            b.Connect(b.Root, 1, second, 0);
            b.DeadEnd(first, 1);
            b.DeadEnd(second, 1);

            // The equipment-level value is deliberately different: the connector overrides win.
            b.Solve(5.0);

            Assert.Equal(0.25, b.FlowLitersPerSecond(first.Index), 1e-12);
            Assert.Equal(0.75, b.FlowLitersPerSecond(second.Index), 1e-12);
            Assert.False(HasWarning(b.FlowSolver, "separate runs"),
                "Explicit connector flows resolve the split between the runs.");
        }

        [Test]
        public void TenantStubOutLoadsOverrideSourceAndAccumulateAlongTheHeader()
        {
            var b = new GraphBuilder("Pump");
            double tenantDemand = UnitConverter.FlowToSi(50.0, FlowUnit.UsGallonsPerMinute);
            double sourceFlow = UnitConverter.FlowToSi(400.0, FlowUnit.UsGallonsPerMinute);
            NetworkPort outlet = b.AddRootPort(PortDirection.Out);
            outlet.FlowM3s = sourceFlow;

            NetworkNode headerBeforeFirstBranch = b.Pipe("Header before branch 1", 2.0);
            NetworkNode tee1 = b.Fitting("Tee 1", 3);
            NetworkNode branch1 = b.Pipe("Tenant 1 branch", 1.0);
            NetworkNode headerBeforeSecondBranch = b.Pipe("Header before branch 2", 2.0);
            NetworkNode tee2 = b.Fitting("Tee 2", 3);
            NetworkNode branch2 = b.Pipe("Tenant 2 branch", 1.0);
            NetworkNode headerBeforeThirdBranch = b.Pipe("Header before branch 3", 2.0);
            NetworkNode tee3 = b.Fitting("Tee 3", 3);
            NetworkNode branch3 = b.Pipe("Tenant 3 branch", 1.0);
            NetworkNode headerBeforeFourthBranch = b.Pipe("Header before branch 4", 2.0);
            NetworkNode branch4 = b.Pipe("Tenant 4 branch", 1.0);

            b.Connect(b.Root, 0, headerBeforeFirstBranch, 0);
            b.Connect(headerBeforeFirstBranch, 1, tee1, 0);
            b.Connect(tee1, 1, branch1, 0);
            b.Connect(tee1, 2, headerBeforeSecondBranch, 0);
            b.Connect(headerBeforeSecondBranch, 1, tee2, 0);
            b.Connect(tee2, 1, branch2, 0);
            b.Connect(tee2, 2, headerBeforeThirdBranch, 0);
            b.Connect(headerBeforeThirdBranch, 1, tee3, 0);
            b.Connect(tee3, 1, branch3, 0);
            b.Connect(tee3, 2, headerBeforeFourthBranch, 0);
            b.Connect(headerBeforeFourthBranch, 1, branch4, 0);

            AddStubOutDemand(b, branch1, tenantDemand, "Tenant 1");
            AddStubOutDemand(b, branch2, tenantDemand, "Tenant 2");
            AddStubOutDemand(b, branch3, tenantDemand, "Tenant 3");
            AddStubOutDemand(b, branch4, tenantDemand, "Tenant 4");

            b.Solve(sourceFlow * 1000.0);

            Assert.Equal(200.0, ToGpm(b.FlowLitersPerSecond(headerBeforeFirstBranch.Index)), 1e-9);
            Assert.Equal(150.0, ToGpm(b.FlowLitersPerSecond(headerBeforeSecondBranch.Index)), 1e-9);
            Assert.Equal(100.0, ToGpm(b.FlowLitersPerSecond(headerBeforeThirdBranch.Index)), 1e-9);
            Assert.Equal(50.0, ToGpm(b.FlowLitersPerSecond(headerBeforeFourthBranch.Index)), 1e-9);
            Assert.Equal(50.0, ToGpm(b.FlowLitersPerSecond(branch1.Index)), 1e-9);
            Assert.Equal(50.0, ToGpm(b.FlowLitersPerSecond(branch2.Index)), 1e-9);
            Assert.Equal(50.0, ToGpm(b.FlowLitersPerSecond(branch3.Index)), 1e-9);
            Assert.Equal(50.0, ToGpm(b.FlowLitersPerSecond(branch4.Index)), 1e-9);
            Assert.Same(FlowBasis.DownstreamStubOut, BasisOf(b, headerBeforeFirstBranch));
            Assert.Equal(0, b.FlowSolver.Warnings.Count,
                "The difference from the source connector is intentional when stub-out demands are entered.");

            SizingReport report = SizingEngine.Size(b.Graph, new RuleSet
            {
                Name = "Tenant loads",
                MaxVelocity = 2.0,
                MaxGradientPaPerM = null,
                KeepCompliantSizes = false
            }, sourceFlow);

            PipeSizingResult sizedHeader = null;
            foreach (PipeSizingResult result in report.Pipes)
            {
                if (result.NodeIndex == headerBeforeFirstBranch.Index) sizedHeader = result;
            }

            Assert.True(sizedHeader != null, "The header must be included in sizing.");
            Assert.Equal(tenantDemand * 4.0, sizedHeader.FlowM3s, 1e-12);
            Assert.Equal(HydraulicCalculator.Velocity(tenantDemand * 4.0, sizedHeader.NewInnerM),
                sizedHeader.Velocity, 1e-9);
        }

        private static void AddStubOutDemand(GraphBuilder builder, NetworkNode pipe, double? demandM3s, string name)
        {
            builder.Graph.AddTerminal(new NetworkTerminal
            {
                NodeIndex = pipe.Index,
                PortIndex = 1,
                ElementNodeIndex = pipe.Index,
                Kind = TerminalKind.DeadEnd,
                Direction = PortDirection.In,
                FlowM3s = demandM3s,
                IsOpenPipeEnd = true,
                Name = name + " stub-out"
            });
        }

        private static double ToGpm(double litersPerSecond)
        {
            return UnitConverter.FlowFromSi(litersPerSecond / 1000.0, FlowUnit.UsGallonsPerMinute);
        }

        [Test]
        public void OpenStubOutDemandsDetermineTheirBranchesAndSumOnTheMain()
        {
            var b = new GraphBuilder("AHU");
            double demandA = UnitConverter.FlowToSi(100.0, FlowUnit.UsGallonsPerMinute);
            double demandB = UnitConverter.FlowToSi(349.0, FlowUnit.UsGallonsPerMinute);
            double sourceFlow = UnitConverter.FlowToSi(449.0, FlowUnit.UsGallonsPerMinute);
            Assert.Equal(sourceFlow, demandA + demandB, 1e-12);

            NetworkPort outlet = b.AddRootPort(PortDirection.Out);
            outlet.FlowM3s = sourceFlow;

            NetworkNode main = b.Pipe("Main", 10.0);
            NetworkNode tee = b.Fitting("Tee", 3);
            NetworkNode branchA = b.Pipe("Tenant A", 5.0);
            NetworkNode branchB = b.Pipe("Tenant B", 5.0);
            b.Connect(b.Root, 0, main, 0);
            b.Connect(main, 1, tee, 0);
            b.Connect(tee, 1, branchA, 0);
            b.Connect(tee, 2, branchB, 0);

            b.Graph.AddTerminal(new NetworkTerminal
            {
                NodeIndex = branchA.Index,
                PortIndex = 1,
                ElementNodeIndex = branchA.Index,
                Kind = TerminalKind.DeadEnd,
                Direction = PortDirection.In,
                FlowM3s = demandA,
                IsOpenPipeEnd = true,
                Name = "Tenant A stub-out"
            });
            b.Graph.AddTerminal(new NetworkTerminal
            {
                NodeIndex = branchB.Index,
                PortIndex = 1,
                ElementNodeIndex = branchB.Index,
                Kind = TerminalKind.DeadEnd,
                Direction = PortDirection.In,
                FlowM3s = demandB,
                IsOpenPipeEnd = true,
                Name = "Tenant B stub-out"
            });

            b.Solve(sourceFlow * 1000.0);

            Assert.Equal(449.0,
                UnitConverter.FlowFromSi(b.FlowLitersPerSecond(main.Index) / 1000.0, FlowUnit.UsGallonsPerMinute),
                1e-9);
            Assert.Equal(100.0,
                UnitConverter.FlowFromSi(b.FlowLitersPerSecond(branchA.Index) / 1000.0, FlowUnit.UsGallonsPerMinute),
                1e-9);
            Assert.Equal(349.0,
                UnitConverter.FlowFromSi(b.FlowLitersPerSecond(branchB.Index) / 1000.0, FlowUnit.UsGallonsPerMinute),
                1e-9);

            SizingReport report = SizingEngine.Size(b.Graph, new RuleSet
            {
                Name = "AHU, one metre per second maximum",
                MaxVelocity = 1.0,
                MaxGradientPaPerM = null,
                KeepCompliantSizes = false
            }, sourceFlow);

            PipeSizingResult mainResult = null;
            foreach (PipeSizingResult result in report.Pipes)
            {
                if (result.NodeIndex == main.Index)
                {
                    mainResult = result;
                    break;
                }
            }

            Assert.True(mainResult != null, "The AHU main must be included in the sizing report.");
            Assert.Equal(449.0,
                UnitConverter.FlowFromSi(mainResult.FlowM3s, FlowUnit.UsGallonsPerMinute),
                1e-9);
            foreach (PipeSizingResult result in report.Pipes)
            {
                Assert.True(result.Velocity <= 1.0,
                    result.PipeName + " must stay at or below the 1 m/s maximum velocity.");
            }
        }

        [Test]
        public void TwoLoadsOnOneAhuAt100And349GpmTotal449AndMeetOneMeterPerSecond()
        {
            var b = new GraphBuilder("AHU");
            double demandA = UnitConverter.FlowToSi(100.0, FlowUnit.UsGallonsPerMinute);
            double demandB = UnitConverter.FlowToSi(349.0, FlowUnit.UsGallonsPerMinute);
            double sourceFlow = UnitConverter.FlowToSi(449.0, FlowUnit.UsGallonsPerMinute);
            Assert.Equal(sourceFlow, demandA + demandB, 1e-12);

            NetworkPort outlet = b.AddRootPort(PortDirection.Out);
            outlet.FlowM3s = sourceFlow;

            NetworkNode main = b.Pipe("AHU Main", 10.0);
            NetworkNode tee = b.Fitting("Tee", 3);
            NetworkNode branchA = b.Pipe("Load A branch", 5.0);
            NetworkNode branchB = b.Pipe("Load B branch", 5.0);
            NetworkNode loadA = b.Equipment("Load A");
            NetworkNode loadB = b.Equipment("Load B");
            b.Connect(b.Root, 0, main, 0);
            b.Connect(main, 1, tee, 0);
            b.Connect(tee, 1, branchA, 0);
            b.Connect(tee, 2, branchB, 0);
            b.EquipmentTerminal(branchA, 1, loadA, PortDirection.In, demandA * 1000.0, "Load A");
            b.EquipmentTerminal(branchB, 1, loadB, PortDirection.In, demandB * 1000.0, "Load B");

            b.Solve(sourceFlow * 1000.0);

            Assert.Equal(449.0,
                UnitConverter.FlowFromSi(b.FlowLitersPerSecond(main.Index) / 1000.0, FlowUnit.UsGallonsPerMinute),
                1e-9);
            Assert.Equal(100.0,
                UnitConverter.FlowFromSi(b.FlowLitersPerSecond(branchA.Index) / 1000.0, FlowUnit.UsGallonsPerMinute),
                1e-9);
            Assert.Equal(349.0,
                UnitConverter.FlowFromSi(b.FlowLitersPerSecond(branchB.Index) / 1000.0, FlowUnit.UsGallonsPerMinute),
                1e-9);

            SizingReport report = SizingEngine.Size(b.Graph, new RuleSet
            {
                Name = "AHU, one metre per second maximum",
                MaxVelocity = 1.0,
                MaxGradientPaPerM = null,
                KeepCompliantSizes = false
            }, sourceFlow);

            PipeSizingResult mainResult = null;
            foreach (PipeSizingResult result in report.Pipes)
            {
                if (result.NodeIndex == main.Index)
                {
                    mainResult = result;
                    break;
                }
            }

            Assert.True(mainResult != null, "The AHU main must be included in the sizing report.");
            Assert.Equal(449.0,
                UnitConverter.FlowFromSi(mainResult.FlowM3s, FlowUnit.UsGallonsPerMinute),
                1e-9);
            foreach (PipeSizingResult result in report.Pipes)
            {
                Assert.True(result.Velocity <= 1.0,
                    result.PipeName + " must stay at or below the 1 m/s maximum velocity.");
            }
        }

        [Test]
        public void ExplicitZeroRootConnectorFlowOverridesNonzeroEquipmentFallback()
        {
            var b = new GraphBuilder("Pump");
            NetworkPort port = b.AddRootPort(PortDirection.Out);
            port.FlowM3s = 0.0;
            NetworkNode pipe = b.Pipe("P1", 10.0);
            b.Connect(b.Root, 0, pipe, 0);
            b.DeadEnd(pipe, 1);

            b.Solve(2.0);

            Assert.Equal(0.0, b.FlowLitersPerSecond(pipe.Index), 1e-12);
        }

        [Test]
        public void ExplicitZeroEquipmentTerminalFlowIsKnown()
        {
            var b = new GraphBuilder("Pump");
            NetworkPort outlet = b.AddRootPort(PortDirection.Out);
            outlet.FlowM3s = 0.0;
            NetworkNode pipe = b.Pipe("P1", 10.0);
            NetworkNode coil = b.Equipment("Coil");
            b.Connect(b.Root, 0, pipe, 0);
            b.EquipmentTerminal(pipe, 1, coil, PortDirection.In, 0.0, "Coil");

            b.Solve(2.0);

            Assert.Equal(0.0, b.FlowLitersPerSecond(pipe.Index), 1e-12);
            Assert.Same(FlowBasis.DownstreamEquipment, BasisOf(b, pipe));
        }

        [Test]
        public void ZeroEquipmentFlowGivesNoFlow()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            b.Connect(b.Root, 0, p1, 0);
            b.DeadEnd(p1, 1);

            b.Solve(0.0);

            Assert.Equal(0.0, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.True(HasWarning(b.FlowSolver, "zero"), "A zero flow must be reported.");
        }

        [Test]
        public void NegativeFlowIsTreatedAsMagnitude()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            b.Connect(b.Root, 0, p1, 0);
            b.DeadEnd(p1, 1);

            b.Solve(-1.0);

            Assert.Equal(1.0, b.FlowLitersPerSecond(p1.Index), 1e-12);
        }

        [Test]
        public void DisconnectedPipeIsNotSized()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);
            NetworkNode loose = b.Pipe("Loose", 10.0);
            b.Connect(b.Root, 0, p1, 0);
            b.DeadEnd(p1, 1);
            b.DeadEnd(loose, 0);
            b.DeadEnd(loose, 1);

            b.Solve(1.0);

            Assert.Equal(1.0, b.FlowLitersPerSecond(p1.Index), 1e-12);
            Assert.Equal(0.0, b.FlowLitersPerSecond(loose.Index), 1e-12);
            Assert.Same(FlowBasis.None, BasisOf(b, loose));
            Assert.True(HasWarning(b.FlowSolver, "not connected"), "A disconnected pipe must be reported.");
        }

        [Test]
        public void DuplicateConnectionsAreIgnored()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);

            b.Connect(b.Root, 0, p1, 0);
            b.Connect(p1, 0, b.Root, 0); // same connection, other direction
            b.Connect(b.Root, 0, p1, 0);

            Assert.Equal(1, b.Graph.Edges.Count);
            Assert.True(b.Root.Ports[0].IsConnected);
            Assert.True(p1.Ports[0].IsConnected);
            Assert.False(p1.Ports[1].IsConnected);
        }

        [Test]
        public void InvalidConnectionsAreRejected()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);
            NetworkNode p1 = b.Pipe("P1", 10.0);

            Assert.Throws<System.ArgumentOutOfRangeException>(() => b.Graph.Connect(b.Root.Index, 5, p1.Index, 0));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => b.Graph.Connect(99, 0, p1.Index, 0));
        }

        [Test]
        public void LongRunsDoNotOverflowTheStack()
        {
            var b = new GraphBuilder("Pump");
            b.AddRootPort(PortDirection.Out);

            const int pipes = 5000;
            NetworkNode previous = null;
            NetworkNode last = null;
            for (int i = 0; i < pipes; i++)
            {
                NetworkNode pipe = b.Pipe("P" + i, 1.0);
                NetworkNode fitting = b.Fitting("F" + i);
                if (previous == null) b.Connect(b.Root, 0, pipe, 0);
                else b.Connect(previous, 1, pipe, 0);
                b.Connect(pipe, 1, fitting, 0);
                previous = fitting;
                last = pipe;
            }

            b.DeadEnd(previous, 1);
            b.Solve(1.0);

            Assert.Equal(2 * pipes + 1, b.Graph.Nodes.Count);
            Assert.Equal(1.0, b.FlowLitersPerSecond(last.Index), 1e-12);
        }

        [Test]
        public void SolveRejectsNullGraph()
        {
            Assert.Throws<System.ArgumentNullException>(() => NetworkFlowSolver.Solve(null, 1.0));
        }
    }
}
