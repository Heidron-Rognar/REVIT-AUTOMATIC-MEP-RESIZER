using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Rules;

namespace MepResizer.Revit.UI
{
    /// <summary>
    /// A form for one rule set. Values are shown in the units of the chosen unit system
    /// and converted back to SI when the form is applied.
    /// </summary>
    internal sealed class RuleSetEditor
    {
        private static readonly string[] LoopOptions =
        {
            "Size for the largest adjacent flow",
            "Leave unchanged"
        };

        private static readonly string[] FluidOptions = { "Water", "Custom fluid" };

        private static readonly string[] FrictionOptions =
        {
            "Hazen-Williams",
            "Darcy-Weisbach (Colebrook-White)"
        };

        private readonly RuleSet _ruleSet;
        private readonly UnitSystem _units;

        private readonly TextBox _name;
        private readonly TextBox _maxVelocity;
        private readonly TextBox _minVelocity;
        private readonly TextBox _maxGradient;
        private readonly TextBox _maxTotal;
        private readonly TextBox _allowance;
        private readonly CheckBox _typical;
        private readonly CheckBox _keep;
        private readonly ComboBox _loops;
        private readonly ComboBox _fluid;
        private readonly TextBox _temperature;
        private readonly TextBox _density;
        private readonly TextBox _viscosity;
        private readonly ComboBox _friction;
        private readonly TextBox _hazenC;
        private readonly TextBox _roughness;
        private readonly TextBox _systemFilter;
        private readonly TextBox _pipeTypeFilter;
        private readonly CheckBox _fallback;

        public RuleSetEditor(RuleSet ruleSet, UnitSystem units)
        {
            _ruleSet = ruleSet ?? throw new ArgumentNullException(nameof(ruleSet));
            _units = units;

            double density = ruleSet.GetFluid().DensityKgPerM3;

            _name = Ui.TextBox(ruleSet.Name, 220);
            _maxVelocity = Ui.TextBox(Format(UnitConverter.VelocityFromSi(ruleSet.MaxVelocity, VelocityUnit), 2), 120);
            _minVelocity = Ui.TextBox(FormatOptional(UnitConverter.VelocityFromSi(ruleSet.MinVelocity, VelocityUnit), 2), 120);
            _maxGradient = Ui.TextBox(FormatOptional(UnitConverter.GradientFromSi(ruleSet.MaxGradientPaPerM, GradientUnit, density), 2), 120);
            _maxTotal = Ui.TextBox(FormatOptional(UnitConverter.PressureFromSi(ruleSet.MaxTotalHeadLossPa, PressureUnit, density), 2), 120);
            _allowance = Ui.TextBox(Format(ruleSet.FittingAllowancePercent, 0), 120);
            _typical = Ui.CheckBox("Use typical loss coefficients for fittings and valves without family data",
                ruleSet.UseTypicalFittingLosses);
            _keep = Ui.CheckBox("Keep the current size when it already satisfies every limit", ruleSet.KeepCompliantSizes);
            _loops = Ui.ComboBox(LoopOptions, ruleSet.Loops == LoopPolicy.Skip ? 1 : 0);
            _fluid = Ui.ComboBox(FluidOptions, ruleSet.UseWater ? 0 : 1);
            _temperature = Ui.TextBox(Format(UnitConverter.TemperatureFromCelsius(ruleSet.WaterTemperatureC, TemperatureUnit), 1), 120);
            _density = Ui.TextBox(Format(UnitConverter.DensityFromSi(ruleSet.CustomDensityKgPerM3, DensityUnit), 1), 120);
            _viscosity = Ui.TextBox(Format(UnitConverter.ViscosityFromSi(ruleSet.CustomKinematicViscosityM2PerS, ViscosityUnit), _units == UnitSystem.Imperial ? 7 : 3), 120);
            _friction = Ui.ComboBox(FrictionOptions, ruleSet.FrictionModel == FrictionModelKind.DarcyWeisbach ? 1 : 0);
            _hazenC = Ui.TextBox(Format(ruleSet.HazenWilliamsC, 0), 120);
            _roughness = Ui.TextBox(Format(UnitConverter.RoughnessFromMm(ruleSet.RoughnessMm, RoughnessUnit), _units == UnitSystem.Imperial ? 5 : 3), 120);
            _systemFilter = Ui.TextBox(ruleSet.SystemFilter, 220);
            _pipeTypeFilter = Ui.TextBox(ruleSet.PipeTypeFilter, 220);
            _fallback = Ui.CheckBox("Use the built-in size table when the pipe type has none", ruleSet.UseFallbackSizeTable);

            _fluid.SelectionChanged += OnSelectionChanged;
            _friction.SelectionChanged += OnSelectionChanged;
            UpdateEnabled();
        }

        public UIElement Build()
        {
            var form = Ui.Form();

            Ui.AddRow(form, "Name", _name, null);
            Ui.AddRow(form, "Maximum velocity", _maxVelocity, UnitConverter.Symbol(VelocityUnit));
            Ui.AddRow(form, "Minimum velocity (optional)", _minVelocity, UnitConverter.Symbol(VelocityUnit));
            Ui.AddRow(form, "Maximum head loss per metre (optional)", _maxGradient, UnitConverter.Symbol(GradientUnit));
            Ui.AddRow(form, "Maximum total head loss (optional)", _maxTotal, UnitConverter.Symbol(PressureUnit));
            Ui.AddRow(form, "Allowance for items without loss data", _allowance, "%");
            Ui.AddRow(form, _typical);
            Ui.AddRow(form, Ui.Note("Fittings and valves are calculated one by one: with the K or Cv of their " +
                "family when it has one, otherwise with a typical value. The allowance is added to the pipe " +
                "friction of a run only when the run contains an item without loss data."));
            Ui.AddRow(form, _keep);
            Ui.AddRow(form, "Pipes on a loop", _loops, null);
            Ui.AddRow(form, "Fluid", _fluid, null);
            Ui.AddRow(form, "Water temperature", _temperature, UnitConverter.Symbol(TemperatureUnit));
            Ui.AddRow(form, "Density", _density, UnitConverter.Symbol(DensityUnit));
            Ui.AddRow(form, "Kinematic viscosity", _viscosity, UnitConverter.Symbol(ViscosityUnit));
            Ui.AddRow(form, "Friction model", _friction, null);
            Ui.AddRow(form, "Hazen-Williams C", _hazenC, null);
            Ui.AddRow(form, "Pipe roughness", _roughness, UnitConverter.Symbol(RoughnessUnit));
            Ui.AddRow(form, "System name contains", _systemFilter, null);
            Ui.AddRow(form, "Pipe type name contains", _pipeTypeFilter, null);
            Ui.AddRow(form, _fallback);

            return form;
        }

        /// <summary>
        /// Reads the form into the rule set. Returns the problems found; the rule set is
        /// only partly updated when the list is not empty.
        /// </summary>
        public IList<string> TryApply()
        {
            var problems = new List<string>();
            double density = _ruleSet.GetFluid().DensityKgPerM3;
            double value;

            string name = _name.Text == null ? string.Empty : _name.Text.Trim();
            if (name.Length == 0) problems.Add("The rule set needs a name.");
            else _ruleSet.Name = name;

            if (TryRead(_maxVelocity, "Maximum velocity", v => UnitConverter.VelocityToSi(v, VelocityUnit), out value, problems))
                _ruleSet.MaxVelocity = value;

            _ruleSet.MinVelocity = ReadOptional(_minVelocity, "Minimum velocity",
                v => UnitConverter.VelocityToSi(v, VelocityUnit), problems);

            _ruleSet.MaxGradientPaPerM = ReadOptional(_maxGradient, "Maximum head loss per metre",
                v => UnitConverter.GradientToSi(v, GradientUnit, density), problems);

            _ruleSet.MaxTotalHeadLossPa = ReadOptional(_maxTotal, "Maximum total head loss",
                v => UnitConverter.PressureToSi(v, PressureUnit, density), problems);

            if (TryRead(_allowance, "Allowance for items without loss data", v => v, out value, problems))
                _ruleSet.FittingAllowancePercent = value;

            _ruleSet.UseTypicalFittingLosses = _typical.IsChecked == true;

            _ruleSet.KeepCompliantSizes = _keep.IsChecked == true;
            _ruleSet.Loops = _loops.SelectedIndex == 1 ? LoopPolicy.Skip : LoopPolicy.SizeForFullFlow;
            _ruleSet.UseWater = _fluid.SelectedIndex != 1;

            if (TryRead(_temperature, "Water temperature",
                v => UnitConverter.TemperatureToCelsius(v, TemperatureUnit), out value, problems))
                _ruleSet.WaterTemperatureC = value;

            if (TryRead(_density, "Density", v => UnitConverter.DensityToSi(v, DensityUnit), out value, problems))
                _ruleSet.CustomDensityKgPerM3 = value;

            if (TryRead(_viscosity, "Kinematic viscosity",
                v => UnitConverter.ViscosityToSi(v, ViscosityUnit), out value, problems))
                _ruleSet.CustomKinematicViscosityM2PerS = value;

            _ruleSet.FrictionModel = _friction.SelectedIndex == 1
                ? FrictionModelKind.DarcyWeisbach
                : FrictionModelKind.HazenWilliams;

            if (TryRead(_hazenC, "Hazen-Williams C", v => v, out value, problems))
                _ruleSet.HazenWilliamsC = value;

            if (TryRead(_roughness, "Pipe roughness", v => UnitConverter.RoughnessToMm(v, RoughnessUnit), out value, problems))
                _ruleSet.RoughnessMm = value;

            _ruleSet.SystemFilter = _systemFilter.Text == null ? string.Empty : _systemFilter.Text.Trim();
            _ruleSet.PipeTypeFilter = _pipeTypeFilter.Text == null ? string.Empty : _pipeTypeFilter.Text.Trim();
            _ruleSet.UseFallbackSizeTable = _fallback.IsChecked == true;

            foreach (string problem in _ruleSet.Validate())
                problems.Add(problem);

            return problems;
        }

        // ---- units --------------------------------------------------------------------

        private VelocityUnit VelocityUnit { get { return UnitConverter.DefaultVelocityUnit(_units); } }

        private GradientUnit GradientUnit { get { return UnitConverter.DefaultGradientUnit(_units); } }

        private PressureUnit PressureUnit { get { return UnitConverter.DefaultPressureUnit(_units); } }

        private TemperatureUnit TemperatureUnit { get { return UnitConverter.DefaultTemperatureUnit(_units); } }

        private DensityUnit DensityUnit { get { return UnitConverter.DefaultDensityUnit(_units); } }

        private ViscosityUnit ViscosityUnit { get { return UnitConverter.DefaultViscosityUnit(_units); } }

        private RoughnessUnit RoughnessUnit { get { return UnitConverter.DefaultRoughnessUnit(_units); } }

        // ---- helpers ------------------------------------------------------------------

        private static string Format(double value, int decimals)
        {
            return UnitConverter.FormatNumber(value, decimals);
        }

        private static string FormatOptional(double? value, int decimals)
        {
            return value.HasValue ? Format(value.Value, decimals) : string.Empty;
        }

        private static bool TryRead(TextBox box, string label, Func<double, double> toSi, out double si, IList<string> problems)
        {
            si = 0.0;
            double value;
            if (!UnitConverter.TryParseNumber(box.Text, out value))
            {
                problems.Add(label + " is not a number.");
                return false;
            }

            si = toSi(value);
            return true;
        }

        private static double? ReadOptional(TextBox box, string label, Func<double, double> toSi, IList<string> problems)
        {
            if (string.IsNullOrWhiteSpace(box.Text)) return null;

            double si;
            return TryRead(box, label, toSi, out si, problems) ? (double?)si : null;
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateEnabled();
        }

        private void UpdateEnabled()
        {
            bool water = _fluid.SelectedIndex != 1;
            _temperature.IsEnabled = water;
            _density.IsEnabled = !water;
            _viscosity.IsEnabled = !water;

            bool hazenWilliams = _friction.SelectedIndex != 1;
            _hazenC.IsEnabled = hazenWilliams;
            _roughness.IsEnabled = !hazenWilliams;
        }
    }
}
