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
using Element = Autodesk.Revit.DB.Element;
using ElementId = Autodesk.Revit.DB.ElementId;
using UIDocument = Autodesk.Revit.UI.UIDocument;
using UIView = Autodesk.Revit.UI.UIView;
using View = Autodesk.Revit.DB.View;
using XYZ = Autodesk.Revit.DB.XYZ;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit.UI
{
    /// <summary>
    /// The guided sizing dialog: connector source flows and stub-out demands, sizing rules,
    /// proposed sizes and the actions that calculate, apply and export them.
    /// </summary>
    internal sealed class MainWindow : Window
    {
        private sealed class SourceFlowEditor
        {
            public EquipmentItem Equipment;
            public SourceConnectorFlowInput Input;
            public TextBox Box;
            public TextBlock Unit;
        }

        private sealed class StubOutFlowEditor
        {
            public EquipmentItem Equipment;
            public StubOutFlowInput Input;
            public TextBox Box;
            public TextBlock Unit;
        }

        private readonly Autodesk.Revit.UI.UIApplication _uiApplication;
        private readonly ResizerService _service;
        private readonly ResizerSettings _settings;
        private readonly IList<EquipmentItem> _items;
        private readonly MepDomain _domain;
        private readonly bool _ducts;

        private readonly List<SourceFlowEditor> _sourceFlowEditors = new List<SourceFlowEditor>();
        private readonly List<StubOutFlowEditor> _stubOutFlowEditors = new List<StubOutFlowEditor>();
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
                ? "MEP Resizer - size ducts from connector flows"
                : "MEP Resizer - size pipes from connector flows";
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
            header.Children.Add(Ui.Heading("Step 1 — Set connector flows and stub-out demands"));
            header.Children.Add(Ui.Note(_ducts
                ? "Enter a flow for every connected equipment connector; use 0 where there is no flow. Revit-calculated connector flows are prefilled when available. " +
                  "These values apply to this sizing run only and are not written to family parameters."
                : "Enter a flow for every connected equipment connector and a demand for every open, uncapped pipe end; use 0 where there is no flow. " +
                  "Revit-calculated connector flows are prefilled when available; capped ends are not demands. " +
                  "These values apply to this sizing run only and are not written to family parameters."));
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

            buttons.Children.Add(Ui.Button("Calculate (Step 2)", OnCalculate));

            _applyButton = Ui.Button("Apply sizes (Step 3)", OnApply);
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
            tabs.Items.Add(new TabItem { Header = _ducts ? "Step 2 — Ducts" : "Step 2 — Pipes", Content = _grid });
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

            foreach (EquipmentItem item in _items)
            {
                string title = item.Name;
                if (!string.IsNullOrEmpty(item.TypeName) &&
                    !string.Equals(item.Name, item.TypeName, StringComparison.OrdinalIgnoreCase))
                    title += "  (" + item.TypeName + ")";

                var equipmentHeader = new TextBlock
                {
                    Text = title,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 8, 0, 2)
                };
                panel.Children.Add(equipmentHeader);

                panel.Children.Add(SectionLabel("Connected equipment connectors"));
                if (item.SourceFlows.Count == 0)
                {
                    panel.Children.Add(Ui.Note("No connected equipment connector was found in this network."));
                }
                else
                {
                    foreach (SourceConnectorFlowInput input in item.SourceFlows)
                        panel.Children.Add(BuildSourceFlowRow(item, input));
                }

                if (!_ducts)
                {
                    panel.Children.Add(SectionLabel("Open, uncapped pipe ends (stub-outs)"));
                    if (item.StubOutFlows.Count == 0)
                    {
                        panel.Children.Add(Ui.Note("No open pipe ends were found. Capped ends are excluded."));
                    }
                    else
                    {
                        foreach (StubOutFlowInput input in item.StubOutFlows)
                            panel.Children.Add(BuildStubOutFlowRow(item, input));
                    }
                }
            }

            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 230,
                Content = panel
            };
        }

        private static TextBlock SectionLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.DimGray,
                Margin = new Thickness(12, 4, 0, 0)
            };
        }

        private UIElement BuildSourceFlowRow(EquipmentItem item, SourceConnectorFlowInput input)
        {
            var row = CreateFlowInputRow(input.Name, FormatFlow(input.FlowM3s), input.FlowSource, null);
            _sourceFlowEditors.Add(new SourceFlowEditor
            {
                Equipment = item,
                Input = input,
                Box = row.Item1,
                Unit = row.Item2
            });
            row.Item1.TextChanged += OnFlowInputChanged;
            return row.Item3;
        }

        private UIElement BuildStubOutFlowRow(EquipmentItem item, StubOutFlowInput input)
        {
            var showButton = new Button
            {
                Content = "Show in Revit",
                ToolTip = "Select and zoom to this open pipe connector in the active view.",
                MinWidth = 92,
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(8, 1, 0, 1),
                VerticalAlignment = VerticalAlignment.Center
            };
            showButton.Click += delegate { HighlightStubOut(input); };

            var row = CreateFlowInputRow(input.Name, FormatFlow(input.FlowM3s), "Demand required", showButton);
            row.Item1.GotKeyboardFocus += delegate { HighlightStubOut(input); };
            row.Item1.TextChanged += OnFlowInputChanged;
            _stubOutFlowEditors.Add(new StubOutFlowEditor
            {
                Equipment = item,
                Input = input,
                Box = row.Item1,
                Unit = row.Item2
            });
            return row.Item3;
        }

        private Tuple<TextBox, TextBlock, UIElement> CreateFlowInputRow(string label, string flow, string source, UIElement action)
        {
            var row = new Grid { Margin = new Thickness(12, 0, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(115) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock
            {
                Text = label,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(name, 0);
            row.Children.Add(name);

            TextBox box = Ui.TextBox(flow, 100);
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(box, 1);
            row.Children.Add(box);

            TextBlock unit = Ui.Unit(UnitConverter.Symbol(_settings.FlowUnit));
            Grid.SetColumn(unit, 2);
            row.Children.Add(unit);

            var note = new TextBlock
            {
                Text = source,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.DimGray,
                Margin = new Thickness(12, 0, 0, 0)
            };
            Grid.SetColumn(note, 3);
            row.Children.Add(note);

            if (action != null)
            {
                Grid.SetColumn(action, 4);
                row.Children.Add(action);
            }

            return Tuple.Create(box, unit, (UIElement)row);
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

        private string FormatFlow(double? flowM3s)
        {
            return flowM3s.HasValue
                ? UnitConverter.FormatNumber(UnitConverter.FlowFromSi(flowM3s.Value, _settings.FlowUnit), 4)
                : string.Empty;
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

            // Keep the connector and stub-out fields in the selected display unit.
            string unit = UnitConverter.Symbol(_settings.FlowUnit);
            foreach (SourceFlowEditor editor in _sourceFlowEditors)
            {
                editor.Box.Text = FormatFlow(editor.Input.FlowM3s);
                editor.Unit.Text = unit;
            }

            foreach (StubOutFlowEditor editor in _stubOutFlowEditors)
            {
                editor.Box.Text = FormatFlow(editor.Input.FlowM3s);
                editor.Unit.Text = unit;
            }
        }

        private void OnFlowInputChanged(object sender, TextChangedEventArgs e)
        {
            if (_report == null) return;

            _report = null;
            _applyButton.IsEnabled = false;
            _exportButton.IsEnabled = false;
            _details.Text = "Flow inputs changed. Press Calculate (Step 2) to refresh the sizing results.";
        }

        private bool TryReadFlow(TextBox box, string label, out double flowM3s)
        {
            double value;
            if (!UnitConverter.TryParseNumber(box.Text, out value) ||
                double.IsNaN(value) || double.IsInfinity(value) || value < 0.0)
            {
                MessageBox.Show("Enter a non-negative flow for " + label + ". Zero is allowed.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                box.Focus();
                box.SelectAll();
                flowM3s = 0.0;
                return false;
            }

            flowM3s = UnitConverter.FlowToSi(value, _settings.FlowUnit);
            return true;
        }

        private bool ReadFlows()
        {
            foreach (SourceFlowEditor editor in _sourceFlowEditors)
            {
                double flowM3s;
                if (!TryReadFlow(editor.Box, editor.Equipment.Name + " — " + editor.Input.Name, out flowM3s))
                    return false;
                editor.Input.FlowM3s = flowM3s;
            }

            foreach (StubOutFlowEditor editor in _stubOutFlowEditors)
            {
                double flowM3s;
                if (!TryReadFlow(editor.Box, editor.Equipment.Name + " — " + editor.Input.Name, out flowM3s))
                    return false;
                editor.Input.FlowM3s = flowM3s;
            }

            foreach (EquipmentItem item in _items)
            {
                double outletFlow = 0.0;
                double inletFlow = 0.0;

                foreach (SourceConnectorFlowInput input in item.SourceFlows)
                {
                    double flow = input.FlowM3s.GetValueOrDefault();
                    if (input.Direction == PortDirection.In) inletFlow += flow;
                    else outletFlow += flow;
                }

                // Supply and return connectors represent the same overall equipment duty;
                // do not add the two sides together.
                item.FlowM3s = Math.Max(outletFlow, inletFlow);
            }

            return true;
        }

        private void HighlightStubOut(StubOutFlowInput input)
        {
            if (input == null) return;

            try
            {
                UIDocument uidoc = _uiApplication.ActiveUIDocument;
                if (uidoc == null) return;

                Element element = uidoc.Document.GetElement(input.ElementId);
                if (element == null) return;

                uidoc.ShowElements(input.ElementId);
                uidoc.Selection.SetElementIds(new List<ElementId> { input.ElementId });

                if (input.Origin != null)
                {
                    try
                    {
                        View activeView = uidoc.ActiveView;
                        UIView activeUiView = uidoc.GetOpenUIViews()
                            .FirstOrDefault(view => view.ViewId == activeView.Id);
                        if (activeUiView != null)
                        {
                            double halfSpan = RevitUnits.ToFeet(0.5);
                            XYZ right = activeView.RightDirection.Multiply(halfSpan);
                            XYZ up = activeView.UpDirection.Multiply(halfSpan);
                            XYZ lowerLeft = input.Origin.Subtract(right).Subtract(up);
                            XYZ upperRight = input.Origin.Add(right).Add(up);
                            activeUiView.ZoomAndCenterRectangle(lowerLeft, upperRight);
                        }
                    }
                    catch (Exception)
                    {
                        // Keep the element selected if the active view cannot zoom to a connector point.
                    }
                }

                uidoc.RefreshActiveView();
            }
            catch (Exception)
            {
                // The flow editor remains usable if the current view cannot show the element.
            }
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
                summary = _service.Apply(_report);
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
