using System;
using System.Collections.Generic;
using System.Globalization;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;

namespace MepResizer.Core.Sizing
{
    /// <summary>
    /// Builds the pressure-loss report of every run, from the equipment to each end of the
    /// run. Shared by the pipe and the duct sizing engines.
    /// </summary>
    internal static class RunPaths
    {
        private const double Tolerance = 1e-9;

        /// <summary>
        /// Finds the run to every terminal of the network. A run with only fittings and no
        /// pipe or duct is not reported.
        /// </summary>
        public static void Build(NetworkGraph graph, double limitPa, FlowSolution solution, SizingReport report)
        {
            int root = graph.RootIndex;

            foreach (NetworkTerminal terminal in graph.Terminals)
            {
                if (terminal.NodeIndex == root) continue;

                var nodes = new List<int>();
                int node = terminal.NodeIndex;
                int guard = 0;

                while (node >= 0 && node != root && guard <= graph.Nodes.Count)
                {
                    guard++;
                    nodes.Add(node);
                    node = solution.ParentNode[node];
                }

                if (node != root) continue; // not connected to the equipment
                nodes.Reverse();

                // A run that ends at an air terminal includes the terminal itself. Its flow
                // is the terminal's, and the terminal is a node of its own that follows the
                // duct it is connected to.
                int end = terminal.ElementNodeIndex;
                if (end >= 0 && end != terminal.NodeIndex && end < graph.Nodes.Count &&
                    graph.Nodes[end].Kind == NodeKind.PassThrough && !nodes.Contains(end))
                {
                    nodes.Add(end);
                }

                var pipes = new List<int>();
                var fittings = new List<int>();
                foreach (int index in nodes)
                {
                    NodeKind kind = graph.Nodes[index].Kind;
                    if (kind == NodeKind.Pipe) pipes.Add(index);
                    else if (kind == NodeKind.PassThrough) fittings.Add(index);
                }

                if (pipes.Count == 0) continue;

                report.Paths.Add(new PathResult
                {
                    TerminalName = string.IsNullOrEmpty(terminal.Name) ? "Open end" : terminal.Name,
                    PipeNodes = pipes,
                    FittingNodes = fittings,
                    NodePath = nodes,
                    Items = new List<PathItem>(),
                    LimitPa = limitPa,
                    Complies = true
                });
            }
        }

        /// <summary>Adds up the pressure loss of a run from its current sizes.</summary>
        public static void UpdateTotals(
            PathResult path,
            Dictionary<int, PipeSizingResult> results,
            Dictionary<int, FittingResult> fittingByNode,
            RuleSet rules)
        {
            double pipeLoss = 0.0;
            foreach (int nodeIndex in path.PipeNodes)
            {
                PipeSizingResult result = results[nodeIndex];
                pipeLoss += result.HasNewSize ? result.HeadLossPa : result.CurrentHeadLossPa;
            }

            double fittingLoss = 0.0;
            bool unknown = false;
            foreach (int nodeIndex in path.FittingNodes)
            {
                FittingResult fitting = fittingByNode[nodeIndex];
                fittingLoss += fitting.LossPa;
                if (fitting.NeedsAllowance) unknown = true;
            }

            // The allowance stands in for the items of the run that have no loss data.
            double allowance = unknown ? pipeLoss * rules.FittingAllowancePercent / 100.0 : 0.0;

            path.PipeLossPa = pipeLoss;
            path.FittingLossPa = fittingLoss;
            path.AllowancePa = allowance;
            path.TotalHeadLossPa = pipeLoss + fittingLoss + allowance;
            path.HasUnknownFittingLoss = unknown;
            path.Complies = !path.Unresolvable &&
                            (!path.HasLimit || path.TotalHeadLossPa <= path.LimitPa * (1.0 + Tolerance));
        }

        /// <summary>Lists the items of a run, from the equipment to its end.</summary>
        public static void BuildItems(
            PathResult path,
            Dictionary<int, PipeSizingResult> results,
            Dictionary<int, FittingResult> fittingByNode,
            RuleSet rules)
        {
            var items = new List<PathItem>();

            foreach (int nodeIndex in path.NodePath)
            {
                PipeSizingResult pipe;
                if (results.TryGetValue(nodeIndex, out pipe))
                {
                    items.Add(new PathItem
                    {
                        Kind = PathItemKind.Pipe,
                        Key = pipe.Key,
                        Name = pipe.PipeName,
                        SizeM = pipe.IsDuct ? 0.0 : (pipe.HasNewSize ? pipe.NewNominalM : pipe.CurrentNominalM),
                        DuctSize = pipe.IsDuct
                            ? (pipe.HasNewSize && pipe.NewDuctSize != null ? pipe.NewDuctSize : pipe.CurrentDuctSize)
                            : null,
                        LengthM = pipe.LengthM,
                        FlowM3s = pipe.FlowM3s,
                        Velocity = pipe.HasNewSize ? pipe.Velocity : pipe.CurrentVelocity,
                        LossPa = pipe.HasNewSize ? pipe.HeadLossPa : pipe.CurrentHeadLossPa,
                        Detail = string.Empty
                    });
                    continue;
                }

                FittingResult fitting;
                if (fittingByNode.TryGetValue(nodeIndex, out fitting))
                {
                    items.Add(new PathItem
                    {
                        Kind = PathItemKind.Fitting,
                        Key = fitting.Key,
                        Name = SizingEngine.DescribeFitting(fitting),
                        SizeM = fitting.Changed && fitting.HasTargetSize ? fitting.TargetSizeM : fitting.CurrentSizeM,
                        DuctSize = fitting.HasTargetSize && fitting.TargetDuctSize != null
                            ? fitting.TargetDuctSize
                            : fitting.CurrentDuctSize,
                        LengthM = 0.0,
                        FlowM3s = fitting.FlowM3s,
                        Velocity = fitting.Velocity,
                        LossPa = fitting.LossPa,
                        Detail = SizingEngine.DescribeLoss(fitting)
                    });
                }
            }

            if (path.AllowancePa > 0.0)
            {
                items.Add(new PathItem
                {
                    Kind = PathItemKind.Allowance,
                    Key = null,
                    Name = string.Format(CultureInfo.InvariantCulture,
                        "Allowance for items without loss data ({0:0.##} % of pipe friction)", rules.FittingAllowancePercent),
                    SizeM = 0.0,
                    LengthM = 0.0,
                    FlowM3s = 0.0,
                    Velocity = 0.0,
                    LossPa = path.AllowancePa,
                    Detail = string.Empty
                });
            }

            path.Items = items;
        }
    }
}
