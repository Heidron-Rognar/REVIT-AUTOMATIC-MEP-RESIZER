using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit.UI
{
    /// <summary>
    /// The main dialog: the equipment and its design flow, the rule set to apply, the
    /// proposed sizes and the buttons that calculate, apply and export them.
    /// </summary>
    internal sealed class MainWindow : Window
    {
        private readonly Autodesk.Revit.UI.UIApplication _uiApplication;
        private readonly ResizerService _service;
        private readonly ResizerSettings _settings;
        private readonly IList<EquipmentItem> _items;
        private readonly MepDomain _domain;
        private readonly bool _ducts;

        private readonly List<TextBox> _flowBoxes = new List<TextBox>();
        private readonly List<TextBlock> _flowUnits = new List<TextBlock>();
        private readonly List<SizingRow> _rows = new List<SizingRow>();
        private readonly List<FittingRow> _fittingRows = new List<FittingRow>();

        private readonly ComboBox _ruleSetBox;
        private readonly Button _applyButton;
        private readonly Button _exportButton;
        private readonly DataGrid _grid;
        private readonly DataGrid _fittingGrid;
        private readonly TextBox _pressureLoss;
        private readonly TextBox _details;

        private SizingReport _report;
        private RuleSet _rules;

        // Duct options: the method and the aspect ratio of the selected rule set.
        private ComboBox _ductMethodBox;
        private ComboBox _ductRatioBox;
        private TextBlock _ductTarget;
        private bool _updatingDuctOptions;

        /// <summary>True when the dialog wrote changes to the model.</summary>
        public bool Applied { get; private set; }

        public MainWindow(
            Autodesk.Revit.UI.UIApplication uiApplication,
            ResizerService service,
            ResizerSettings settings,
            IList<EquipmentItem> items,
            string settingsWarning)
        {
            _uiApplication = uiApplication;
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _domain = service.Discipline;
            _ducts = _domain == MepDomain.Hvac;

            Title = _ducts
                ? "MEP Resizer - size ducts from the equipment flow"
                : "MEP Resizer - size pipes from the equipment flow";
            Width = 1180;
            Height = 760;
            MinWidth = 900;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            _ruleSetBox = new ComboBox { MinWidth = 240, VerticalAlignment = VerticalAlignment.Center };
            _ruleSetBox.SelectionChanged += OnRuleSetChanged;
            _grid = BuildGrid();
            _fittingGrid = BuildFittingGrid();
            _pressureLoss = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas"),
                Margin = new Thickness(0, 8, 0, 0)
            };
            _details = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = 120,
                Margin = new Thickness(0, 8, 0, 0)
            };

            var root = new DockPanel { Margin = new Thickness(12) };

            var header = new StackPanel { Orientation = Orientation.Vertical };
            header.Children.Add(Ui.Heading("Equipment and design flow"));
            header.Children.Add(Ui.Note("The flow of each item drives the sizing of the " + (_ducts ? "ducts" : "pipes") +
                " connected to it. Type a value to replace what was read from the model."));
            header.Children.Add(BuildEquipmentPanel());
            header.Children.Add(BuildRuleSetRow());
            if (_ducts) header.Children.Add(BuildDuctOptionsRow());
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 8, 0, 0)
            };

            buttons.Children.Add(Ui.Button("Calculate", OnCalculate));

            _applyButton = Ui.Button("Apply", OnApply);
            _applyButton.IsEnabled = false;
            buttons.Children.Add(_applyButton);

            _exportButton = Ui.Button("Export CSV...", OnExport);
            _exportButton.IsEnabled = false;
            buttons.Children.Add(_exportButton);

            buttons.Children.Add(Ui.Button("Close", OnClose));

            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            DockPanel.SetDock(_details, Dock.Bottom);
            root.Children.Add(_details);

            var tabs = new TabControl();
            tabs.Items.Add(new TabItem { Header = _ducts ? "Ducts" : "Pipes", Content = _grid });
            tabs.Items.Add(new TabItem
            {
                Header = _ducts ? "Fittings, dampers and terminals" : "Fittings and valves",
                Content = _fittingGrid
            });
            tabs.Items.Add(new TabItem { Header = "Pressure loss", Content = _pressureLoss });
            root.Children.Add(tabs);

            Content = root;

            ReloadRuleSets();

            _details.Text = string.IsNullOrEmpty(settingsWarning)
                ? "Press Calculate to size the connected " + (_ducts ? "ducts." : "pipes.")
                : settingsWarning;

            AttachToRevit();
        }

        // ---- layout -------------------------------------------------------------------

        private UIElement BuildEquipmentPanel()
        {
            var panel = new StackPanel { Orientation = Orientation.Vertical };

            for (int i = 0; i < _items.Count; i++)
            {
                EquipmentItem item = _items[i];

                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                string title = item.Name;
                if (!string.IsNullOrEmpty(item.TypeName) &&
                    !string.Equals(item.Name, item.TypeName, StringComparison.OrdinalIgnoreCase))
                    title += "  (" + item.TypeName + ")";

                var name = new TextBlock
                {
                    Text = title,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                };

                Grid.SetColumn(name, 0);
                row.Children.Add(name);

                TextBox box = Ui.TextBox(FormatFlow(item.FlowM3s), 110);
                Grid.SetColumn(box, 1);
                row.Children.Add(box);
                _flowBoxes.Add(box);

                TextBlock unit = Ui.Unit(UnitConverter.Symbol(_settings.FlowUnit));
                Grid.SetColumn(unit, 2);
                row.Children.Add(unit);
                _flowUnits.Add(unit);

                var source = new TextBlock
                {
                    Text = item.FlowSource + "; " + item.ConnectedPipes.ToString(CultureInfo.CurrentCulture) +
                           (_ducts ? " duct(s) attached" : " pipe(s) attached"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brushes.DimGray,
                    Margin = new Thickness(12, 0, 0, 0)
                };

                Grid.SetColumn(source, 3);
                row.Children.Add(source);

                panel.Children.Add(row);
            }

            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 150,
                Content = panel
            };
        }

        private UIElement BuildRuleSetRow()
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 8, 0, 4)
            };

            row.Children.Add(Ui.Label("Sizing rules:"));
            row.Children.Add(_ruleSetBox);
            row.Children.Add(Ui.Button("Edit rules...", OnEditRules));
            return row;
        }

        private UIElement BuildDuctOptionsRow()
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 4, 0, 4)
            };

            row.Children.Add(Ui.Label("Duct method:"));

            _ductMethodBox = Ui.ComboBox(new[] { "Equal friction", "Constant velocity" }, 0);
            _ductMethodBox.MinWidth = 150;
            _ductMethodBox.SelectionChanged += OnDuctOptionsChanged;
            row.Children.Add(_ductMethodBox);

            row.Children.Add(Ui.Label("Aspect ratio:"));

            _ductRatioBox = Ui.ComboBox(new[] { "1:1", "2:1", "3:1", "4:1" }, 1);
            _ductRatioBox.MinWidth = 70;
            _ductRatioBox.SelectionChanged += OnDuctOptionsChanged;
            row.Children.Add(_ductRatioBox);

            _ductTarget = Ui.Unit(string.Empty);
            _ductTarget.Margin = new Thickness(12, 0, 0, 0);
            row.Children.Add(_ductTarget);

            return row;
        }

        private DataGrid BuildGrid()
        {
            var grid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserResizeRows = false,
                SelectionMode = DataGridSelectionMode.Single,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                RowHeaderWidth = 0
            };

            grid.Columns.Add(CheckColumn("Apply", "Apply"));
            grid.Columns.Add(TextColumn("Equipment", "Equipment", false));
            grid.Columns.Add(TextColumn(_ducts ? "Duct" : "Pipe", "Pipe", false));
            grid.Columns.Add(TextColumn("System", "System", false));
            grid.Columns.Add(TextColumn("Length", "Length", false));
            grid.Columns.Add(TextColumn("Flow", "Flow", false));
            grid.Columns.Add(TextColumn("Current size", "CurrentSize", false));
            grid.Columns.Add(TextColumn("New size", "NewSize", false));
            grid.Columns.Add(TextColumn("Velocity", "Velocity", false));
            grid.Columns.Add(TextColumn(_ducts ? "Pressure loss per m" : "Head loss", "HeadLoss", false));
            grid.Columns.Add(TextColumn("Status", "Status", false));
            grid.Columns.Add(TextColumn("Notes", "Notes", true));

            return grid;
        }

        private DataGrid BuildFittingGrid()
        {
            var grid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserResizeRows = false,
                SelectionMode = DataGridSelectionMode.Single,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                RowHeaderWidth = 0
            };

            grid.Columns.Add(CheckColumn("Apply", "Apply"));
            grid.Columns.Add(TextColumn("Equipment", "Equipment", false));
            grid.Columns.Add(TextColumn("Item", "Name", false));
            grid.Columns.Add(TextColumn("System", "System", false));
            grid.Columns.Add(TextColumn("Kind", "Kind", false));
            grid.Columns.Add(TextColumn("Current size", "CurrentSize", false));
            grid.Columns.Add(TextColumn("New size", "NewSize", false));
            grid.Columns.Add(TextColumn("New type", "NewType", false));
            grid.Columns.Add(TextColumn("Flow", "Flow", false));
            grid.Columns.Add(TextColumn("Velocity", "Velocity", false));
            grid.Columns.Add(TextColumn("Loss", "Loss", false));
            grid.Columns.Add(TextColumn("Loss basis", "LossBasis", false));
            grid.Columns.Add(TextColumn("Status", "Status", false));
            grid.Columns.Add(TextColumn("Notes", "Notes", true));

            return grid;
        }

        private static DataGridTextColumn TextColumn(string header, string path, bool fill)
        {
            return new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path),
                IsReadOnly = true,
                Width = fill ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto
            };
        }

        private static DataGridTemplateColumn CheckColumn(string header, string path)
        {
            var factory = new FrameworkElementFactory(typeof(CheckBox));
            factory.SetBinding(CheckBox.IsCheckedProperty, new Binding(path)
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
            });
            factory.SetBinding(UIElement.IsEnabledProperty, new Binding("CanApply"));
            factory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            factory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            return new DataGridTemplateColumn
            {
                Header = header,
                Width = DataGridLength.Auto,
                CellTemplate = new DataTemplate { VisualTree = factory }
            };
        }

        private void AttachToRevit()
        {
            IntPtr handle = _uiApplication.MainWindowHandle;
            if (handle == IntPtr.Zero) return;

            var helper = new WindowInteropHelper(this);
            helper.Owner = handle;
        }

        // ---- state --------------------------------------------------------------------

        private string FormatFlow(double flowM3s)
        {
            return UnitConverter.FormatNumber(UnitConverter.FlowFromSi(flowM3s, _settings.FlowUnit), 4);
        }

        private RuleSet SelectedRules()
        {
            return _settings.GetRuleSetOrDefault(_ruleSetBox.SelectedItem as string);
        }

        private static DuctRules DuctRulesOf(RuleSet rules)
        {
            if (rules.Ducts == null) rules.Ducts = new DuctRules();
            return rules.Ducts;
        }

        /// <summary>Shows the method and the aspect ratio of the selected rule set.</summary>
        private void SyncDuctOptions()
        {
            if (!_ducts || _ductMethodBox == null) return;

            DuctRules ducts = DuctRulesOf(SelectedRules());

            _updatingDuctOptions = true;
            _ductMethodBox.SelectedIndex = ducts.Method == DuctSizingMethod.ConstantVelocity ? 1 : 0;
            _ductRatioBox.SelectedIndex = Math.Max(0, Math.Min(3, ducts.MaxAspectRatio - 1));
            _updatingDuctOptions = false;

            UpdateDuctTarget();
        }

        private void UpdateDuctTarget()
        {
            if (!_ducts || _ductTarget == null) return;

            DuctRules ducts = DuctRulesOf(SelectedRules());

            if (_ductMethodBox.SelectedIndex == 1)
            {
                VelocityUnit unit = UnitConverter.DefaultVelocityUnit(_settings.UnitSystem);
                _ductTarget.Text = "Target velocity " + UnitConverter.FormatWithUnit(
                    UnitConverter.VelocityFromSi(ducts.TargetVelocityMps, unit), 2, UnitConverter.Symbol(unit));
            }
            else
            {
                GradientUnit unit = UnitConverter.DefaultDuctGradientUnit(_settings.UnitSystem);
                _ductTarget.Text = "Target friction " + UnitConverter.FormatWithUnit(
                    UnitConverter.GradientFromSi(ducts.TargetFrictionPaPerM, unit, ducts.AirDensityKgPerM3),
                    3, UnitConverter.Symbol(unit));
            }

            _ductTarget.Text += "  (changed under Edit rules)";
        }

        /// <summary>
        /// Applies the method and the aspect ratio chosen in the dialog. The choice holds
        /// for this run only: the rule set itself is not saved, so the next run starts
        /// again from the values stored in the rule set.
        /// </summary>
        private void OnDuctOptionsChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingDuctOptions || !_ducts || _ductMethodBox == null) return;
            UpdateDuctTarget();
        }

        /// <summary>
        /// Returns the selected rule set with the method and the aspect ratio chosen in the
        /// dialog. The stored rule set is not changed.
        /// </summary>
        private RuleSet RulesForRun()
        {
            RuleSet rules = SelectedRules();
            if (_ducts && rules != null)
            {
                rules = rules.Clone();
                DuctRules ducts = DuctRulesOf(rules);
                ducts.Method = _ductMethodBox.SelectedIndex == 1
                    ? DuctSizingMethod.ConstantVelocity
                    : DuctSizingMethod.EqualFriction;
                ducts.MaxAspectRatio = Math.Max(1, Math.Min(4, _ductRatioBox.SelectedIndex + 1));
            }

            return rules;
        }

        private void OnRuleSetChanged(object sender, SelectionChangedEventArgs e)
        {
            SyncDuctOptions();
        }

        private void ReloadRuleSets()
        {
            _ruleSetBox.Items.Clear();
            foreach (RuleSet set in _settings.RuleSets) _ruleSetBox.Items.Add(set.Name);

            int index = -1;
            for (int i = 0; i < _settings.RuleSets.Count; i++)
            {
                if (string.Equals(_settings.RuleSets[i].Name, _settings.LastRuleSetName, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }

            _ruleSetBox.SelectedIndex = index >= 0 ? index : (_settings.RuleSets.Count > 0 ? 0 : -1);
            SyncDuctOptions();

            // The flow boxes follow the unit chosen in the settings.
            for (int i = 0; i < _items.Count; i++)
            {
                _flowBoxes[i].Text = FormatFlow(_items[i].FlowM3s);
                _flowUnits[i].Text = UnitConverter.Symbol(_settings.FlowUnit);
            }
        }

        private bool ReadFlows()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                double value;
                if (!UnitConverter.TryParseNumber(_flowBoxes[i].Text, out value) || value < 0.0)
                {
                    MessageBox.Show("The flow of \"" + _items[i].Name + "\" is not a number.",
                        Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    _flowBoxes[i].Focus();
                    _flowBoxes[i].SelectAll();
                    return false;
                }

                _items[i].FlowM3s = UnitConverter.FlowToSi(value, _settings.FlowUnit);
            }

            return true;
        }

        private void Analyze()
        {
            _rules = RulesForRun();

            IList<string> problems = _rules.Validate();
            if (_ducts)
            {
                foreach (string problem in DuctRulesOf(_rules).Validate()) problems.Add(problem);
            }

            if (problems.Count > 0)
            {
                MessageBox.Show("The rule set \"" + _rules.Name + "\" cannot be used:\n\n" + string.Join("\n", problems),
                    Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _report = _service.Analyze(_items, _rules);
            _settings.LastRuleSetName = _rules.Name;

            try
            {
                SettingsStore.Save(SettingsStore.DefaultFilePath, _settings);
            }
            catch (Exception)
            {
                // Remembering the last rule set is a convenience; failing to save is not fatal.
            }

            ShowReport();
        }

        private void ShowReport()
        {
            double density = _ducts
                ? DuctRulesOf(_rules).GetAir().DensityKgPerM3
                : _rules.GetFluid().DensityKgPerM3;

            _rows.Clear();
            var appliedPipes = new HashSet<string>(StringComparer.Ordinal);
            foreach (PipeSizingResult result in _report.Pipes)
            {
                result.Apply = result.HasNewSize &&
                               result.Changed &&
                               (result.Status & SizingStatus.NotResizable) == 0;

                if (result.Apply && result.Key != null) appliedPipes.Add(result.Key);

                _rows.Add(new SizingRow(result, _settings, density, _domain));
            }

            _fittingRows.Clear();
            foreach (FittingResult result in _report.Fittings)
            {
                // An item follows the pipes it sits between: it is ticked only when at
                // least one of them is ticked.
                bool pipeApplied = false;
                foreach (string key in result.PipeKeys)
                {
                    if (!appliedPipes.Contains(key)) continue;
                    pipeApplied = true;
                    break;
                }

                result.Apply = result.Changed && !string.IsNullOrEmpty(result.NewTypeKey) && pipeApplied;
                _fittingRows.Add(new FittingRow(result, _settings, density, _domain));
            }

            _grid.ItemsSource = null;
            _grid.ItemsSource = _rows;
            _fittingGrid.ItemsSource = null;
            _fittingGrid.ItemsSource = _fittingRows;

            _applyButton.IsEnabled = _rows.Count > 0 || _fittingRows.Count > 0;
            _exportButton.IsEnabled = _rows.Count > 0 || _fittingRows.Count > 0;
            _details.Text = BuildDetails();
            _pressureLoss.Text = BuildPressureLossText(density);
        }

        private string BuildDetails()
        {
            var text = new StringBuilder();

            if (_report.Pipes.Count == 0 && _report.Fittings.Count == 0)
                text.AppendLine("No " + (_ducts ? "ducts" : "pipes") + " were found for the selected equipment.");

            if (_report.Warnings.Count > 0)
            {
                text.AppendLine("Warnings:");
                foreach (string warning in _report.Warnings) text.AppendLine("  - " + warning);
            }

            if (text.Length == 0) text.AppendLine("No warnings.");
            return text.ToString();
        }

        // ---- pressure loss report -----------------------------------------------------

        private string BuildPressureLossText(double density)
        {
            var text = new StringBuilder();

            if (_report.Paths.Count == 0)
            {
                text.AppendLine("No run was found for the selected equipment.");
                return text.ToString();
            }

            PressureUnit pressureUnit = _ducts
                ? UnitConverter.DefaultDuctPressureUnit(_settings.UnitSystem)
                : UnitConverter.DefaultPressureUnit(_settings.UnitSystem);
            string pressureSymbol = UnitConverter.Symbol(pressureUnit);
            LengthUnit lengthUnit = UnitConverter.DefaultLengthUnit(_settings.UnitSystem);

            text.Append(Pad("Item", 40)).Append(Pad("Size (" + UnitConverter.Symbol(lengthUnit) + ")", 12))
                .Append(Pad("Length (" + UnitConverter.Symbol(lengthUnit) + ")", 14))
                .Append(Pad("Flow (" + UnitConverter.Symbol(_settings.FlowUnit) + ")", 14))
                .Append(Pad("Velocity (" + UnitConverter.Symbol(UnitConverter.DefaultVelocityUnit(_settings.UnitSystem)) + ")", 14))
                .Append("Loss (" + pressureSymbol + ")").AppendLine();

            int run = 0;
            foreach (PathResult path in _report.Paths)
            {
                run++;
                text.AppendLine();

                text.Append("Run ").Append(run.ToString(CultureInfo.CurrentCulture)).Append(" to ").Append(path.TerminalName)
                    .Append(":  ").Append(Pressure(path.TotalHeadLossPa, density, pressureUnit)).Append(' ').Append(pressureSymbol);

                if (path.HasLimit)
                {
                    text.Append(" of ").Append(Pressure(path.LimitPa, density, pressureUnit)).Append(' ').Append(pressureSymbol)
                        .Append(path.Complies ? "  (within the limit)" : "  (limit exceeded)");
                }

                text.AppendLine();

                foreach (PathItem item in path.Items)
                {
                    string itemSize = item.DuctSize != null
                        ? item.DuctSize.Format(lengthUnit)
                        : item.SizeM > 0.0 ? Size(item.SizeM, lengthUnit) : string.Empty;

                    text.Append("  ").Append(Pad(item.Kind == PathItemKind.Pipe ? (_ducts ? "Duct" : "Pipe") : string.Empty, 6))
                        .Append(Pad(item.Name ?? string.Empty, 34))
                        .Append(Pad(itemSize, 12))
                        .Append(Pad(item.Kind == PathItemKind.Pipe ? Size(item.LengthM, lengthUnit) : string.Empty, 14));

                    if (item.Kind == PathItemKind.Allowance)
                    {
                        text.Append(Pad(string.Empty, 28));
                    }
                    else
                    {
                        text.Append(Pad(Flow(item.FlowM3s), 14))
                            .Append(Pad(Velocity(item.Velocity), 14));
                    }

                    text.Append(Pressure(item.LossPa, density, pressureUnit));
                    if (!string.IsNullOrEmpty(item.Detail)) text.Append("   ").Append(item.Detail);
                    text.AppendLine();
                }

                text.Append(_ducts ? "  = ducts " : "  = pipes ").Append(Pressure(path.PipeLossPa, density, pressureUnit))
                    .Append(_ducts ? " + fittings, dampers and terminals " : " + fittings and valves ")
                    .Append(Pressure(path.FittingLossPa, density, pressureUnit))
                    .Append(" + allowance ").Append(Pressure(path.AllowancePa, density, pressureUnit))
                    .Append(' ').Append(pressureSymbol).AppendLine();
            }

            return text.ToString();
        }

        private string Pressure(double pascals, double density, PressureUnit unit)
        {
            return UnitConverter.FormatNumber(UnitConverter.PressureFromSi(pascals, unit, density), 3);
        }

        private string Size(double meters, LengthUnit unit)
        {
            return UnitConverter.FormatNumber(UnitConverter.LengthFromSi(meters, unit), 2);
        }

        private string Flow(double flowM3s)
        {
            return UnitConverter.FormatNumber(UnitConverter.FlowFromSi(flowM3s, _settings.FlowUnit), 3);
        }

        private string Velocity(double metersPerSecond)
        {
            return UnitConverter.FormatNumber(
                UnitConverter.VelocityFromSi(metersPerSecond, UnitConverter.DefaultVelocityUnit(_settings.UnitSystem)), 2);
        }

        private static string Pad(string value, int width)
        {
            return value.Length >= width ? value : value.PadRight(width);
        }

        // ---- buttons ------------------------------------------------------------------

        private void OnCalculate(object sender, RoutedEventArgs e)
        {
            if (!ReadFlows()) return;

            try
            {
                Analyze();
            }
            catch (Exception ex)
            {
                MessageBox.Show("The " + (_ducts ? "ducts" : "pipes") + " could not be sized.\n\n" + ex.Message,
                    Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnApply(object sender, RoutedEventArgs e)
        {
            if (_report == null) return;

            int ticked = 0;
            foreach (SizingRow row in _rows)
            {
                if (row.Apply && row.CanApply) ticked++;
            }

            int fittingsTicked = 0;
            foreach (FittingRow row in _fittingRows)
            {
                if (row.Apply && row.CanApply) fittingsTicked++;
            }

            if (ticked == 0 && fittingsTicked == 0)
            {
                MessageBox.Show(_ducts
                        ? "No duct, fitting, damper or air terminal is ticked for resizing."
                        : "No pipe or fitting is ticked for resizing.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ApplySummary summary;
            try
            {
                summary = _service.Apply(_report, _items);
            }
            catch (Exception ex)
            {
                MessageBox.Show("The changes could not be applied and were rolled back.\n\n" + ex.Message,
                    Title, MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var text = new StringBuilder();
            text.AppendLine(summary.Resized.ToString(CultureInfo.CurrentCulture) +
                (_ducts ? " duct(s) resized." : " pipe(s) resized."));
            text.AppendLine(summary.FittingsResized.ToString(CultureInfo.CurrentCulture) +
                (_ducts
                    ? " fitting(s), damper(s) or air terminal(s) switched to their new type."
                    : " fitting(s) or valve(s) switched to their new type."));

            if (_settings.WriteSharedParameters)
                text.AppendLine(summary.ParametersWritten.ToString(CultureInfo.CurrentCulture) +
                    (_ducts
                        ? " duct(s) received the Design Air Flow, Air Velocity and Air Pressure Loss parameters."
                        : " pipe(s) received the Design Flow, Velocity and Head Loss parameters."));

            if (summary.FlowsStored > 0)
                text.AppendLine(summary.FlowsStored.ToString(CultureInfo.CurrentCulture) +
                    " equipment flow value(s) stored in the family.");

            if (summary.Messages.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("Problems:");
                foreach (string message in summary.Messages.Take(12)) text.AppendLine("  - " + message);
                if (summary.Messages.Count > 12)
                    text.AppendLine("  ... and " + (summary.Messages.Count - 12).ToString(CultureInfo.CurrentCulture) + " more.");
            }

            MessageBox.Show(text.ToString(), Title, MessageBoxButton.OK,
                summary.ResizeFailed > 0 || summary.ParametersFailed > 0 || summary.FittingsFailed > 0
                    ? MessageBoxImage.Warning
                    : MessageBoxImage.Information);

            Applied = true;

            // Show the model as it is now.
            try
            {
                Analyze();
            }
            catch (Exception)
            {
                _applyButton.IsEnabled = false;
            }
        }

        private void OnExport(object sender, RoutedEventArgs e)
        {
            if (_report == null) return;

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export the sizing report",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = "MEP Resizer report.csv",
                DefaultExt = ".csv"
            };

            if (dialog.ShowDialog() != true) return;

            try
            {
                using (var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true)))
                {
                    CsvExporter.Write(_report, writer);
                }

                MessageBox.Show("The report was written to\n" + dialog.FileName,
                    Title, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("The report could not be written.\n\n" + ex.Message,
                    Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnEditRules(object sender, RoutedEventArgs e)
        {
            var window = new SettingsWindow(_settings, SelectedRules().Name) { Owner = this };
            if (window.ShowDialog() == true) ReloadRuleSets();
        }

        private void OnClose(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
