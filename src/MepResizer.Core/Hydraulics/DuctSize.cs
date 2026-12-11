using System;
using System.Collections.Generic;
using System.Globalization;
using MepResizer.Core.Rules;

namespace MepResizer.Core.Hydraulics
{
    /// <summary>Cross-section shape of a duct.</summary>
    public enum DuctShape
    {
        Round = 0,
        Rectangular = 1,

        /// <summary>Flat oval: two straight sides joined by semicircles.</summary>
        Oval = 2
    }

    /// <summary>
    /// One duct size, in metres. For a round duct the width and the height are both the
    /// diameter. For a rectangular or oval duct they are the horizontal side (width) and
    /// the vertical side (height), as Revit stores them.
    /// </summary>
    public sealed class DuctSize
    {
        /// <summary>Two sizes count as the same when their sides differ by less than this fraction.</summary>
        private const double SameSizeFraction = 0.005;

        public DuctSize(DuctShape shape, double widthM, double heightM)
        {
            if (!(widthM > 0.0)) throw new ArgumentOutOfRangeException(nameof(widthM), "The width must be positive.");
            if (!(heightM > 0.0)) throw new ArgumentOutOfRangeException(nameof(heightM), "The height must be positive.");

            Shape = shape;
            WidthM = widthM;
            HeightM = heightM;
        }

        public static DuctSize Round(double diameterM)
        {
            return new DuctSize(DuctShape.Round, diameterM, diameterM);
        }

        public static DuctSize Rectangular(double widthM, double heightM)
        {
            return new DuctSize(DuctShape.Rectangular, widthM, heightM);
        }

        public static DuctSize Oval(double widthM, double heightM)
        {
            return new DuctSize(DuctShape.Oval, widthM, heightM);
        }

        public DuctShape Shape { get; private set; }

        /// <summary>Horizontal side in metres; the diameter of a round duct.</summary>
        public double WidthM { get; private set; }

        /// <summary>Vertical side in metres; the diameter of a round duct.</summary>
        public double HeightM { get; private set; }

        /// <summary>Diameter of a round duct; zero for the other shapes.</summary>
        public double DiameterM
        {
            get { return Shape == DuctShape.Round ? WidthM : 0.0; }
        }

        public double LongSideM
        {
            get { return Math.Max(WidthM, HeightM); }
        }

        public double ShortSideM
        {
            get { return Math.Min(WidthM, HeightM); }
        }

        /// <summary>Longer side divided by the shorter side; 1 for a round or square duct.</summary>
        public double AspectRatio
        {
            get { return LongSideM / ShortSideM; }
        }

        /// <summary>Internal flow area in m2.</summary>
        public double AreaM2
        {
            get
            {
                switch (Shape)
                {
                    case DuctShape.Round:
                        return Math.PI * WidthM * WidthM / 4.0;

                    case DuctShape.Oval:
                    {
                        double major = LongSideM;
                        double minor = ShortSideM;
                        return (major - minor) * minor + Math.PI * minor * minor / 4.0;
                    }

                    default:
                        return WidthM * HeightM;
                }
            }
        }

        /// <summary>Wetted perimeter in metres.</summary>
        public double PerimeterM
        {
            get
            {
                switch (Shape)
                {
                    case DuctShape.Round:
                        return Math.PI * WidthM;

                    case DuctShape.Oval:
                    {
                        double major = LongSideM;
                        double minor = ShortSideM;
                        return 2.0 * (major - minor) + Math.PI * minor;
                    }

                    default:
                        return 2.0 * (WidthM + HeightM);
                }
            }
        }

        /// <summary>Hydraulic diameter (4 x area / perimeter) in metres.</summary>
        public double HydraulicDiameterM
        {
            get { return 4.0 * AreaM2 / PerimeterM; }
        }

        /// <summary>
        /// True when both sizes have the same shape and the same sides, whichever way round
        /// the sides are. The tolerance absorbs the rounding of a model's dimensions.
        /// </summary>
        public bool IsSameSize(DuctSize other)
        {
            if (other == null || other.Shape != Shape) return false;

            double tolerance = Math.Max(1e-4, SameSizeFraction * Math.Max(LongSideM, other.LongSideM));
            return Math.Abs(LongSideM - other.LongSideM) <= tolerance &&
                   Math.Abs(ShortSideM - other.ShortSideM) <= tolerance;
        }

        /// <summary>
        /// The same size turned so that the longer side is the width, or the shorter side
        /// when <paramref name="widthIsLongSide"/> is false.
        /// </summary>
        public DuctSize Oriented(bool widthIsLongSide)
        {
            if (Shape == DuctShape.Round) return this;

            double width = widthIsLongSide ? LongSideM : ShortSideM;
            double height = widthIsLongSide ? ShortSideM : LongSideM;
            if (width == WidthM && height == HeightM) return this;

            return new DuctSize(Shape, width, height);
        }

        /// <summary>Formats the size in the given length unit, for example "600 x 400 mm".</summary>
        public string Format(LengthUnit unit)
        {
            string symbol = UnitConverter.Symbol(unit);
            double width = UnitConverter.LengthFromSi(WidthM, unit);
            double height = UnitConverter.LengthFromSi(HeightM, unit);

            if (Shape == DuctShape.Round)
                return "\u00D8 " + UnitConverter.FormatNumber(width, 1) + " " + symbol;

            string text = UnitConverter.FormatNumber(width, 1) + " x " + UnitConverter.FormatNumber(height, 1) + " " + symbol;
            return Shape == DuctShape.Oval ? text + " (oval)" : text;
        }

        public override string ToString()
        {
            if (Shape == DuctShape.Round)
                return "\u00D8" + (WidthM * 1000.0).ToString("0.##", CultureInfo.InvariantCulture);

            string text = (WidthM * 1000.0).ToString("0.##", CultureInfo.InvariantCulture) + "x" +
                          (HeightM * 1000.0).ToString("0.##", CultureInfo.InvariantCulture);
            return Shape == DuctShape.Oval ? text + " (oval)" : text;
        }
    }

    /// <summary>One entry of a duct size table: a diameter or a side length.</summary>
    public sealed class DuctCatalogEntry
    {
        public DuctCatalogEntry(double sizeM, bool usedInSizing)
        {
            SizeM = sizeM;
            UsedInSizing = usedInSizing;
        }

        /// <summary>Diameter (round) or side length (rectangular, oval) in metres.</summary>
        public double SizeM { get; private set; }

        /// <summary>False for sizes the table excludes from automatic sizing.</summary>
        public bool UsedInSizing { get; private set; }
    }

    /// <summary>
    /// The standard sizes of one duct shape, as the project's duct size table lists them:
    /// diameters for round ducts, side lengths for rectangular and oval ducts. A rectangular
    /// or oval duct is built from two side lengths of the table, so its standard sizes are
    /// every pair of them.
    /// </summary>
    public sealed class DuctSizeCatalog
    {
        private readonly List<DuctCatalogEntry> _entries = new List<DuctCatalogEntry>();

        public DuctSizeCatalog(DuctShape shape, string source)
        {
            Shape = shape;
            Source = source ?? string.Empty;
        }

        public DuctShape Shape { get; private set; }

        /// <summary>Where the sizes came from, shown in the report.</summary>
        public string Source { get; set; }

        /// <summary>The entries of the table, smallest first.</summary>
        public IList<DuctCatalogEntry> Entries
        {
            get { return _entries; }
        }

        public int Count
        {
            get { return _entries.Count; }
        }

        /// <summary>Adds a size. Non-positive values and duplicates are ignored.</summary>
        public void Add(double sizeM, bool usedInSizing)
        {
            if (!(sizeM > 0.0) || double.IsNaN(sizeM) || double.IsInfinity(sizeM)) return;

            int index = 0;
            while (index < _entries.Count && _entries[index].SizeM < sizeM - 1e-6) index++;

            if (index < _entries.Count && Math.Abs(_entries[index].SizeM - sizeM) <= 1e-6)
            {
                // The same size twice: keep it for sizing when either entry is.
                if (usedInSizing && !_entries[index].UsedInSizing)
                    _entries[index] = new DuctCatalogEntry(_entries[index].SizeM, true);
                return;
            }

            _entries.Insert(index, new DuctCatalogEntry(sizeM, usedInSizing));
        }

        /// <summary>True when the size can be built from the table.</summary>
        public bool Contains(DuctSize size)
        {
            if (size == null || size.Shape != Shape) return false;

            if (Shape == DuctShape.Round) return Find(size.WidthM) != null;
            return Find(size.WidthM) != null && Find(size.HeightM) != null;
        }

        private DuctCatalogEntry Find(double sizeM)
        {
            foreach (DuctCatalogEntry entry in _entries)
            {
                if (Math.Abs(entry.SizeM - sizeM) <= 1e-5) return entry;
            }

            return null;
        }
    }
}
