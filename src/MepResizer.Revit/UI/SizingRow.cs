using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit.UI
{
    /// <summary>
    /// One pipe in the results grid, with its values formatted in the units the user chose.
    /// </summary>
    internal sealed class SizingRow
    {
        private readonly PipeSizingResult _result;
        private readonly ResizerSettings _settings;
        private readonly double _fluidDensityKgPerM3;

        public SizingRow(PipeSizingResult result, ResizerSettings settings, double fluidDensityKgPerM3)
        {
            _result = result;
            _settings = settings;
            _fluidDensityKgPerM3 = fluidDensityKgPerM3;
        }

        public PipeSizingResult Result
        {
            get { return _result; }
        }

        public bool Apply
        {
            get { return _result.Apply; }
            set { _result.Apply = value; }
        }

        /// <summary>False for pipes that are unchanged, not resizable or without a size.</summary>
        public bool CanApply
        {
            get
            {
                return _result.HasNewSize &&
                       _result.Changed &&
                       (_result.Status & SizingStatus.NotResizable) == 0;
            }
        }

        public string Equipment { get { return _result.EquipmentName; } }

        public string Pipe { get { return _result.PipeName; } }

        public string PipeType { get { return _result.PipeTypeName; } }

        public string System { get { return _result.SystemName; } }

        public string Length { get { return FormatLength(_result.LengthM, 2, true); } }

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

        public string CurrentSize
        {
            get { return _result.HasCurrentSize ? FormatLength(_result.CurrentNominalM, 1, false) : "-"; }
        }

        public string NewSize
        {
            get { return _result.HasNewSize ? FormatLength(_result.NewNominalM, 1, false) : "-"; }
        }

        public string Velocity
        {
            get
            {
                if (!_result.HasNewSize) return "-";
                VelocityUnit unit = UnitConverter.DefaultVelocityUnit(_settings.UnitSystem);
                return UnitConverter.FormatWithUnit(
                    UnitConverter.VelocityFromSi(_result.Velocity, unit), 2, UnitConverter.Symbol(unit));
            }
        }

        public string HeadLoss
        {
            get
            {
                if (!_result.HasNewSize) return "-";
                PressureUnit unit = UnitConverter.DefaultPressureUnit(_settings.UnitSystem);
                return UnitConverter.FormatWithUnit(
                    UnitConverter.PressureFromSi(_result.HeadLossPa, unit, _fluidDensityKgPerM3), 2, UnitConverter.Symbol(unit));
            }
        }

        public string Status { get { return CsvExporter.DescribeStatus(_result.Status); } }

        public string Notes { get { return _result.Notes; } }

        private string FormatLength(double meters, int decimals, bool withUnit)
        {
            LengthUnit unit = UnitConverter.DefaultLengthUnit(_settings.UnitSystem);
            double value = UnitConverter.LengthFromSi(meters, unit);
            return withUnit
                ? UnitConverter.FormatWithUnit(value, decimals, UnitConverter.Symbol(unit))
                : UnitConverter.FormatNumber(value, decimals);
        }
    }
}
