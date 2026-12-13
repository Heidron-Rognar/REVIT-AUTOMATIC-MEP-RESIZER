using System;
using System.Collections.Generic;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit.UI
{
    /// <summary>
    /// One fitting, valve, damper or air terminal in the results grid, with its values
    /// formatted in the units the user chose.
    /// </summary>
    internal sealed class FittingRow
    {
        private readonly FittingResult _result;
        private readonly ResizerSettings _settings;
        private readonly double _fluidDensityKgPerM3;
        private readonly bool _ducts;

        public FittingRow(FittingResult result, ResizerSettings settings, double fluidDensityKgPerM3)
            : this(result, settings, fluidDensityKgPerM3, MepDomain.Piping)
        {
        }

        public FittingRow(FittingResult result, ResizerSettings settings, double fluidDensityKgPerM3, MepDomain domain)
        {
            _result = result;
            _settings = settings;
            _fluidDensityKgPerM3 = fluidDensityKgPerM3;
            _ducts = domain == MepDomain.Hvac;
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
            get { return _result.HasProposal; }
        }

        public string Equipment { get { return _result.EquipmentName; } }

        public string Name { get { return SizingEngine.DescribeFitting(_result); } }

        public string System { get { return _result.SystemName; } }

        /// <summary>Fitting, valve, damper or air terminal.</summary>
        public string Kind { get { return CsvExporter.DescribeFittingKind(_result); } }

        public string CurrentSize
        {
            get
            {
                if (_result.CurrentDuctSize != null) return _result.CurrentDuctSize.Format(SizeUnit);
                if (_result.CurrentConnectorSizes != null && _result.CurrentConnectorSizes.Count > 0)
                    return FormatConnectorSizes(_result.CurrentConnectorSizes);
                return _result.HasCurrentSize ? FormatSize(_result.CurrentSizeM) : "-";
            }
        }

        public string NewSize
        {
            get
            {
                if (!_result.Changed || !_result.HasTargetSize) return "-";
                if (_result.TargetDuctSize != null) return _result.TargetDuctSize.Format(SizeUnit);
                if ((_result.Status & FittingStatus.ConnectorResize) != 0 &&
                    _result.ConnectorTargets != null && _result.ConnectorTargets.Count > 0)
                {
                    return FormatConnectorSizes(_result.ConnectorTargets);
                }

                return FormatSize(_result.TargetSizeM);
            }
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
                PressureUnit unit = _ducts
                    ? UnitConverter.DefaultDuctPressureUnit(_settings.UnitSystem)
                    : UnitConverter.DefaultPressureUnit(_settings.UnitSystem);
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

        private LengthUnit SizeUnit
        {
            get { return UnitConverter.DefaultLengthUnit(_settings.UnitSystem); }
        }

        private string FormatSize(double meters)
        {
            LengthUnit unit = SizeUnit;
            return UnitConverter.FormatWithUnit(
                UnitConverter.LengthFromSi(meters, unit), 1, UnitConverter.Symbol(unit));
        }

        /// <summary>Shows the distinct connector diameters of a reducer or transition.</summary>
        private string FormatConnectorSizes(IDictionary<string, double> sizes)
        {
            if (sizes == null || sizes.Count == 0) return "-";

            var values = new List<double>();
            foreach (double value in sizes.Values)
            {
                if (!(value > 0.0)) continue;
                bool duplicate = false;
                foreach (double existing in values)
                {
                    if (Math.Abs(existing - value) <= Math.Max(1e-4, 0.005 * Math.Max(existing, value)))
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (!duplicate) values.Add(value);
            }

            if (values.Count == 0) return "-";
            values.Sort();

            var parts = new List<string>();
            foreach (double value in values) parts.Add(FormatSize(value));
            return string.Join(" / ", parts.ToArray());
        }
    }
}
