using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using MepResizer.Core.Rules;

namespace MepResizer.Revit.UI
{
    /// <summary>
    /// Editor for the rule sets and the general options. The settings are written to the
    /// settings file when the dialog is confirmed.
    /// </summary>
    internal sealed class SettingsWindow : Window
    {
        private readonly ResizerSettings _target;
        private readonly ResizerSettings _working;
        private readonly ObservableCollection<RuleSet> _ruleSets = new ObservableCollection<RuleSet>();
        private readonly string _initialRuleSetName;

        private readonly ListBox _list;
        private readonly ContentControl _editorHost;
        private readonly ComboBox _unitSystem;
        private readonly ComboBox _flowUnit;
        private readonly TextBox _flowParameter;
        private readonly ComboBox _traversal;
        private readonly CheckBox _writeShared;
        private readonly TextBox _sharedGroup;

        private RuleSetEditor _editor;
        private RuleSet _editing;
        private bool _updating;

        public SettingsWindow(ResizerSettings settings, string selectedRuleSetName)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            _target = settings;
            _working = settings.Clone();
            _initialRuleSetName = selectedRuleSetName;
            foreach (RuleSet set in _working.RuleSets) _ruleSets.Add(set);

            Title = "MEP Resizer - sizing rules";
            Width = 880;
            Height = 720;
            MinWidth = 760;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            _list = new ListBox { Width = 220, ItemsSource = _ruleSets, DisplayMemberPath = "Name" };
            _list.SelectionChanged += OnRuleSetSelected;

            _editorHost = new ContentControl();

            _unitSystem = Ui.ComboBox(new[] { "SI (metric)", "Imperial" },
                _working.UnitSystem == UnitSystem.Imperial ? 1 : 0);
            _unitSystem.SelectionChanged += OnUnitSystemChanged;

            _flowUnit = Ui.ComboBox(new[] { "L/s", "m\u00B3/h", "gpm" }, (int)_working.FlowUnit);
            _flowParameter = Ui.TextBox(_working.FlowParameterName, 220);
            _traversal = Ui.ComboBox(new[]
            {
                "Whole connected run (through fittings and accessories)",
                "Only the pipes or ducts attached directly to the equipment"
            }, _working.Traversal == TraversalMode.DirectlyConnected ? 1 : 0);
            _writeShared = Ui.CheckBox("Write the design flow, velocity and pressure loss to shared parameters " +
                "on each pipe or duct", _working.WriteSharedParameters);
            _sharedGroup = Ui.TextBox(_working.SharedParameterGroup, 220);

            var root = new DockPanel { Margin = new Thickness(12) };

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 8, 0, 0)
            };

            Button ok = Ui.Button("OK", OnOk);
            ok.IsDefault = true;
            buttons.Children.Add(ok);

            Button cancel = Ui.Button("Cancel", OnCancel);
            cancel.IsCancel = true;
            buttons.Children.Add(cancel);

            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            var tabs = new TabControl();
            tabs.Items.Add(new TabItem { Header = "Rule sets", Content = BuildRuleSetsTab() });
            tabs.Items.Add(new TabItem { Header = "General", Content = BuildGeneralTab() });
            root.Children.Add(tabs);

            Content = root;

            RuleSet initial = Find(_initialRuleSetName);
            if (initial == null && _ruleSets.Count > 0) initial = _ruleSets[0];
            Select(initial);
        }

        // ---- layout -------------------------------------------------------------------

        private UIElement BuildRuleSetsTab()
        {
            var dock = new DockPanel { Margin = new Thickness(8) };

            var listButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 8, 0, 0)
            };

            listButtons.Children.Add(SmallButton("Add", OnAdd));
            listButtons.Children.Add(SmallButton("Duplicate", OnDuplicate));
            listButtons.Children.Add(SmallButton("Delete", OnDelete));

            DockPanel.SetDock(listButtons, Dock.Bottom);
            dock.Children.Add(listButtons);

            DockPanel.SetDock(_list, Dock.Left);
            dock.Children.Add(_list);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(12, 0, 0, 0),
                Content = _editorHost
            };

            dock.Children.Add(scroll);
            return dock;
        }

        private UIElement BuildGeneralTab()
        {
            var form = Ui.Form();
            form.Margin = new Thickness(8);

            Ui.AddRow(form, "Unit system", _unitSystem, null);
            Ui.AddRow(form, "Flow unit", _flowUnit, null);
            Ui.AddRow(form, "Flow parameter of the family", _flowParameter, null);
            Ui.AddRow(form, Ui.Note("Leave empty to use the flow Revit calculates for the equipment's connectors, " +
                "or the first flow-type parameter of the family."));
            Ui.AddRow(form, "Runs to size", _traversal, null);
            Ui.AddRow(form, _writeShared);
            Ui.AddRow(form, "Shared parameter group", _sharedGroup, null);

            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = form
            };
        }

        private static Button SmallButton(string text, RoutedEventHandler onClick)
        {
            Button button = Ui.Button(text, onClick);
            button.MinWidth = 0;
            button.Margin = new Thickness(0, 0, 6, 0);
            return button;
        }

        // ---- rule set list ------------------------------------------------------------

        private void OnRuleSetSelected(object sender, SelectionChangedEventArgs e)
        {
            if (_updating) return;

            if (!CommitEditor())
            {
                _updating = true;
                _list.SelectedItem = _editing;
                _updating = false;
                return;
            }

            RefreshList();
            _editing = _list.SelectedItem as RuleSet;
            BuildEditor();
        }

        private void OnAdd(object sender, RoutedEventArgs e)
        {
            if (!CommitEditor()) return;

            var set = new RuleSet { Name = UniqueName("New rule set") };
            _ruleSets.Add(set);
            Select(set);
        }

        private void OnDuplicate(object sender, RoutedEventArgs e)
        {
            if (_editing == null || !CommitEditor()) return;

            RuleSet copy = _editing.Clone();
            copy.Name = UniqueName(_editing.Name + " copy");
            _ruleSets.Add(copy);
            Select(copy);
        }

        private void OnDelete(object sender, RoutedEventArgs e)
        {
            if (_editing == null) return;

            if (_ruleSets.Count <= 1)
            {
                MessageBox.Show("At least one rule set is needed.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (MessageBox.Show("Delete the rule set \"" + _editing.Name + "\"?", Title,
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            int index = _ruleSets.IndexOf(_editing);
            _ruleSets.Remove(_editing);
            Select(_ruleSets[Math.Min(index, _ruleSets.Count - 1)]);
        }

        private void Select(RuleSet set)
        {
            _updating = true;
            _list.SelectedItem = set;
            _updating = false;

            _editing = set;
            BuildEditor();
        }

        private void RefreshList()
        {
            _updating = true;
            object selected = _list.SelectedItem;
            _list.ItemsSource = null;
            _list.ItemsSource = _ruleSets;
            _list.SelectedItem = selected;
            _updating = false;
        }

        private void BuildEditor()
        {
            _editor = _editing == null ? null : new RuleSetEditor(_editing, _working.UnitSystem);
            _editorHost.Content = _editor == null ? null : _editor.Build();
        }

        private bool CommitEditor()
        {
            if (_editor == null) return true;

            IList<string> problems = _editor.TryApply();
            if (problems.Count == 0) return true;

            MessageBox.Show("This rule set cannot be saved yet:\n\n" + string.Join("\n", problems),
                Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private RuleSet Find(string name)
        {
            foreach (RuleSet set in _ruleSets)
            {
                if (string.Equals(set.Name, name, StringComparison.OrdinalIgnoreCase)) return set;
            }

            return null;
        }

        private bool Exists(string name)
        {
            return Find(name) != null;
        }

        private string UniqueName(string baseName)
        {
            string name = baseName;
            int counter = 2;
            while (Exists(name))
            {
                name = baseName + " " + counter.ToString(System.Globalization.CultureInfo.InvariantCulture);
                counter++;
            }

            return name;
        }

        // ---- general options ----------------------------------------------------------

        private void OnUnitSystemChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updating) return;

            UnitSystem system = _unitSystem.SelectedIndex == 1 ? UnitSystem.Imperial : UnitSystem.SI;
            if (system == _working.UnitSystem) return;

            if (!CommitEditor())
            {
                _updating = true;
                _unitSystem.SelectedIndex = _working.UnitSystem == UnitSystem.Imperial ? 1 : 0;
                _updating = false;
                return;
            }

            _working.UnitSystem = system;
            _working.FlowUnit = UnitConverter.DefaultFlowUnit(system);

            _updating = true;
            _flowUnit.SelectedIndex = (int)_working.FlowUnit;
            _updating = false;

            BuildEditor();
        }

        // ---- OK / Cancel --------------------------------------------------------------

        private void OnOk(object sender, RoutedEventArgs e)
        {
            if (!CommitEditor()) return;
            RefreshList();

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RuleSet set in _ruleSets)
            {
                if (names.Add(set.Name)) continue;

                Select(set);
                MessageBox.Show("Two rule sets are named \"" + set.Name + "\". Names must be unique.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _working.UnitSystem = _unitSystem.SelectedIndex == 1 ? UnitSystem.Imperial : UnitSystem.SI;
            _working.FlowUnit = (FlowUnit)Math.Max(0, Math.Min(2, _flowUnit.SelectedIndex));
            _working.FlowParameterName = (_flowParameter.Text ?? string.Empty).Trim();
            _working.Traversal = _traversal.SelectedIndex == 1
                ? TraversalMode.DirectlyConnected
                : TraversalMode.ConnectedRun;
            _working.WriteSharedParameters = _writeShared.IsChecked == true;

            string group = (_sharedGroup.Text ?? string.Empty).Trim();
            _working.SharedParameterGroup = group.Length == 0 ? "MEP Resizer" : group;

            RuleSet last = Find(_initialRuleSetName);
            if (last == null) last = _editing;
            _working.LastRuleSetName = last != null ? last.Name : string.Empty;

            _working.RuleSets.Clear();
            foreach (RuleSet set in _ruleSets) _working.RuleSets.Add(set);

            try
            {
                SettingsStore.Save(SettingsStore.DefaultFilePath, _working);
            }
            catch (Exception ex)
            {
                MessageBox.Show("The settings could not be saved.\n\n" + ex.Message,
                    Title, MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            Copy(_working, _target);
            DialogResult = true;
        }

        private void OnCancel(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private static void Copy(ResizerSettings source, ResizerSettings target)
        {
            target.Version = source.Version;
            target.UnitSystem = source.UnitSystem;
            target.FlowUnit = source.FlowUnit;
            target.FlowParameterName = source.FlowParameterName;
            target.Traversal = source.Traversal;
            target.WriteSharedParameters = source.WriteSharedParameters;
            target.SharedParameterGroup = source.SharedParameterGroup;
            target.LastRuleSetName = source.LastRuleSetName;

            target.RuleSets.Clear();
            foreach (RuleSet set in source.RuleSets) target.RuleSets.Add(set.Clone());
        }
    }
}
