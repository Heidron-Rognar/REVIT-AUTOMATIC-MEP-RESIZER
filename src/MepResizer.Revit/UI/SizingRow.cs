using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit.UI
{
    /// <summary>
    /// One pipe or duct in the results grid, with its values formatted in the units the user
    /// chose.
    /// </summary>
    internal sealed class SizingRow
    {
        private readonly PipeSizingResult _result;
        private readonly ResizerSettings _settings;
        private readonly double _fluidDensityKgPerM3;
        private readonly bool _ducts;

        public SizingRow(PipeSizingResult result, ResizerSettings settings, double fluidDensityKgPerM3)
            : this(result, settings, fluidDensityKgPerM3, MepDomain.Piping)
        {
        }

        public SizingRow(PipeSizingResult result, ResizerSettings settings, double fluidDensityKgPerM3, MepDomain domain)
        {
            _result = result;
            _settings = settings;
            _fluidDensityKgPerM3 = fluidDensityKgPerM3;
            _ducts = domain == MepDomain.Hvac;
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

        /// <summary>False for elements that are unchanged, not resizable or without a size.</summary>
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
            get
            {
                if (_ducts)
                    return _result.CurrentDuctSize != null ? _result.CurrentDuctSize.Format(SizeUnit) : "-";

                return _result.HasCurrentSize ? FormatLength(_result.CurrentNominalM, 1, false) : "-";
            }
        }

        public string NewSize
        {
            get
            {
                if (_ducts)
                    return _result.HasNewSize && _result.NewDuctSize != null ? _result.NewDuctSize.Format(SizeUnit) : "-";

                return _result.HasNewSize ? FormatLength(_result.NewNominalM, 1, false) : "-";
            }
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

        /// <summary>
        /// Head loss along the pipe, or the pressure loss per metre of a duct.
        /// </summary>
        public string HeadLoss
        {
            get
            {
                if (!_result.HasNewSize) return "-";

                if (_ducts)
                {
                    GradientUnit gradientUnit = UnitConverter.DefaultDuctGradientUnit(_settings.UnitSystem);
                    return UnitConverter.FormatWithUnit(
                        UnitConverter.GradientFromSi(_result.GradientPaPerM, gradientUnit, _fluidDensityKgPerM3),
                        3,
                        UnitConverter.Symbol(gradientUnit));
                }

                PressureUnit unit = UnitConverter.DefaultPressureUnit(_settings.UnitSystem);
                return UnitConverter.FormatWithUnit(
                    UnitConverter.PressureFromSi(_result.HeadLossPa, unit, _fluidDensityKgPerM3), 2, UnitConverter.Symbol(unit));
            }
        }

        public string Status { get { return CsvExporter.DescribeStatus(_result.Status); } }

        public string Notes { get { return _result.Notes; } }

        private LengthUnit SizeUnit
        {
            get { return UnitConverter.DefaultLengthUnit(_settings.UnitSystem); }
        }

        private string FormatLength(double meters, int decimals, bool withUnit)
        {
            LengthUnit unit = SizeUnit;
            double value = UnitConverter.LengthFromSi(meters, unit);
            return withUnit
                ? UnitConverter.FormatWithUnit(value, decimals, UnitConverter.Symbol(unit))
                : UnitConverter.FormatNumber(value, decimals);
        }
    }
}
