using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit.UI
{
    /// <summary>
    /// One fitting or valve in the results grid, with its values formatted in the units the
    /// user chose.
    /// </summary>
    internal sealed class FittingRow
    {
        private readonly FittingResult _result;
        private readonly ResizerSettings _settings;
        private readonly double _fluidDensityKgPerM3;

        public FittingRow(FittingResult result, ResizerSettings settings, double fluidDensityKgPerM3)
        {
            _result = result;
            _settings = settings;
            _fluidDensityKgPerM3 = fluidDensityKgPerM3;
        }

        public FittingResult Result
        {
            get { return _result; }
        }

        public bool Apply
        {
            get { return _result.Apply; }
            set { _result.Apply = value; }
        }

        /// <summary>False for items that stay as they are.</summary>
        public bool CanApply
        {
            get { return _result.Changed && !string.IsNullOrEmpty(_result.NewTypeKey); }
        }

        public string Equipment { get { return _result.EquipmentName; } }

        public string Name { get { return SizingEngine.DescribeFitting(_result); } }

        public string System { get { return _result.SystemName; } }

        public string CurrentSize
        {
            get { return _result.HasCurrentSize ? FormatSize(_result.CurrentSizeM) : "-"; }
        }

        public string NewSize
        {
            get { return _result.Changed && _result.HasTargetSize ? FormatSize(_result.TargetSizeM) : "-"; }
        }

        public string NewType
        {
            get { return _result.NewTypeName ?? string.Empty; }
        }

        public string Flow
        {
            get
            {
                return UnitConverter.FormatWithUnit(
                    UnitConverter.FlowFromSi(_result.FlowM3s, _settings.FlowUnit),
                    3,
                    UnitConverter.Symbol(_settings.FlowUnit));
            }
        }

        public string Velocity
        {
            get
            {
                if (!(_result.FlowM3s > 0.0)) return "-";
                VelocityUnit unit = UnitConverter.DefaultVelocityUnit(_settings.UnitSystem);
                return UnitConverter.FormatWithUnit(
                    UnitConverter.VelocityFromSi(_result.Velocity, unit), 2, UnitConverter.Symbol(unit));
            }
        }

        public string Loss
        {
            get
            {
                if (!(_result.FlowM3s > 0.0)) return "-";
                PressureUnit unit = UnitConverter.DefaultPressureUnit(_settings.UnitSystem);
                return UnitConverter.FormatWithUnit(
                    UnitConverter.PressureFromSi(_result.LossPa, unit, _fluidDensityKgPerM3), 3, UnitConverter.Symbol(unit));
            }
        }

        public string LossBasis
        {
            get { return SizingEngine.DescribeLoss(_result); }
        }

        public string Status
        {
            get { return CsvExporter.DescribeFittingStatus(_result.Status); }
        }

        public string Notes
        {
            get { return _result.Notes; }
        }

        private string FormatSize(double meters)
        {
            LengthUnit unit = UnitConverter.DefaultLengthUnit(_settings.UnitSystem);
            return UnitConverter.FormatWithUnit(
                UnitConverter.LengthFromSi(meters, unit), 1, UnitConverter.Symbol(unit));
        }
    }
}
