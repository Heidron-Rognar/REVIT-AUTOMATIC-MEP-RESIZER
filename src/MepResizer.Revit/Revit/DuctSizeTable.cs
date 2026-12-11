using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using MepResizer.Core.Hydraulics;
using CoreDuctShape = MepResizer.Core.Hydraulics.DuctShape;
using RevitDuctShape = Autodesk.Revit.DB.Mechanical.DuctShape;

namespace MepResizer.Revit
{
    /// <summary>
    /// The standard duct sizes of the project, read from its duct size settings (Mechanical
    /// Settings, Duct Settings). The table lists one value per entry: a diameter for round
    /// ducts, a side length for rectangular and oval ducts. Results are cached.
    /// </summary>
    internal sealed class DuctSizeTable
    {
        private readonly Document _doc;
        private readonly Dictionary<CoreDuctShape, DuctSizeCatalog> _catalogs =
            new Dictionary<CoreDuctShape, DuctSizeCatalog>();
        private bool _loaded;

        public DuctSizeTable(Document doc)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        }

        /// <summary>
        /// Returns the size table of one shape, or null when the project has none for it.
        /// </summary>
        public DuctSizeCatalog GetSizes(CoreDuctShape shape)
        {
            if (!_loaded)
            {
                Load();
                _loaded = true;
            }

            DuctSizeCatalog catalog;
            return _catalogs.TryGetValue(shape, out catalog) ? catalog : null;
        }

        private void Load()
        {
            DuctSizeSettings settings;
            try
            {
                settings = DuctSizeSettings.GetDuctSizeSettings(_doc);
            }
            catch (Exception)
            {
                return;
            }

            if (settings == null) return;

            DuctSizeSettingIterator iterator;
            try
            {
                iterator = settings.GetDuctSizeSettingIterator();
            }
            catch (Exception)
            {
                return;
            }

            if (iterator == null) return;

            while (iterator.MoveNext())
            {
                KeyValuePair<RevitDuctShape, DuctSizes> pair;
                try
                {
                    pair = iterator.Current;
                }
                catch (Exception)
                {
                    continue;
                }

                if (pair.Value == null) continue;

                CoreDuctShape shape;
                if (!TryConvert(pair.Key, out shape)) continue;

                _catalogs[shape] = Read(shape, pair.Value);
            }
        }

        private static DuctSizeCatalog Read(CoreDuctShape shape, DuctSizes sizes)
        {
            var catalog = new DuctSizeCatalog(shape, "Duct size table (" + shape.ToString().ToLowerInvariant() + ")");

            DuctSizeIterator iterator;
            try
            {
                iterator = sizes.GetDuctSizeIterator();
            }
            catch (Exception)
            {
                return catalog;
            }

            if (iterator == null) return catalog;

            while (iterator.MoveNext())
            {
                MEPSize size;
                try
                {
                    size = iterator.Current;
                }
                catch (Exception)
                {
                    continue;
                }

                if (size == null) continue;

                double meters;
                bool usedInSizing;
                try
                {
                    // Only the nominal value means anything for a duct; the inner and outer
                    // diameters of the table are placeholders.
                    meters = RevitUnits.ToMeters(size.NominalDiameter);
                    usedInSizing = size.UsedInSizing;
                }
                catch (Exception)
                {
                    continue;
                }

                catalog.Add(meters, usedInSizing);
            }

            return catalog;
        }

        private static bool TryConvert(RevitDuctShape shape, out CoreDuctShape result)
        {
            switch (shape)
            {
                case RevitDuctShape.Round:
                    result = CoreDuctShape.Round;
                    return true;
                case RevitDuctShape.Rectangular:
                    result = CoreDuctShape.Rectangular;
                    return true;
                case RevitDuctShape.Oval:
                    result = CoreDuctShape.Oval;
                    return true;
                default:
                    result = CoreDuctShape.Round;
                    return false;
            }
        }
    }
}
