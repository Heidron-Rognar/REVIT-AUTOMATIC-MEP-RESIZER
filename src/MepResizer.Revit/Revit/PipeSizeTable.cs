using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using MepResizer.Core.Hydraulics;

namespace MepResizer.Revit
{
    /// <summary>
    /// The sizes a pipe type can be built in, read from the pipe segments of its routing
    /// preferences. Results are cached per pipe type.
    /// </summary>
    internal sealed class PipeSizeTable
    {
        private sealed class Entry
        {
            public IList<PipeSize> Sizes;
            public string Source;
        }

        private readonly Document _doc;
        private readonly Dictionary<ElementId, Entry> _cache = new Dictionary<ElementId, Entry>();

        public PipeSizeTable(Document doc)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        }

        /// <summary>
        /// Returns the sizes of the given pipe type (smallest first), or null when the type
        /// has no pipe segment with sizes.
        /// </summary>
        public IList<PipeSize> GetSizes(ElementType pipeType, out string source)
        {
            source = string.Empty;
            if (pipeType == null) return null;

            Entry entry;
            if (_cache.TryGetValue(pipeType.Id, out entry))
            {
                source = entry.Source;
                return entry.Sizes;
            }

            entry = Read(pipeType);
            _cache[pipeType.Id] = entry;
            source = entry.Source;
            return entry.Sizes;
        }

        private Entry Read(ElementType pipeType)
        {
            var entry = new Entry { Sizes = null, Source = string.Empty };

            var curveType = pipeType as MEPCurveType;
            if (curveType == null) return entry;

            RoutingPreferenceManager manager;
            try
            {
                manager = curveType.RoutingPreferenceManager;
            }
            catch (Exception)
            {
                return entry;
            }

            if (manager == null) return entry;

            var sizes = new List<PipeSize>();
            var seen = new HashSet<long>();
            int rules;

            try
            {
                rules = manager.GetNumberOfRules(RoutingPreferenceRuleGroupType.Segments);
            }
            catch (Exception)
            {
                return entry;
            }

            for (int i = 0; i < rules; i++)
            {
                RoutingPreferenceRule rule;
                try
                {
                    rule = manager.GetRule(RoutingPreferenceRuleGroupType.Segments, i);
                }
                catch (Exception)
                {
                    continue;
                }

                if (rule == null) continue;

                var segment = _doc.GetElement(rule.MEPPartId) as Segment;
                if (segment == null) continue;

                ICollection<MEPSize> segmentSizes;
                try
                {
                    segmentSizes = segment.GetSizes();
                }
                catch (Exception)
                {
                    continue;
                }

                if (segmentSizes == null) continue;

                foreach (MEPSize size in segmentSizes)
                {
                    if (size == null) continue;

                    double nominal = RevitUnits.ToMeters(size.NominalDiameter);
                    double inner = RevitUnits.ToMeters(size.InnerDiameter);
                    double outer = RevitUnits.ToMeters(size.OuterDiameter);
                    if (!(nominal > 0.0) || !(inner > 0.0)) continue;

                    // The same nominal size can appear in more than one segment rule.
                    long key = (long)Math.Round(nominal * 1e6);
                    if (!seen.Add(key)) continue;

                    sizes.Add(new PipeSize(nominal, inner, outer) { UsedInSizing = size.UsedInSizing });
                }
            }

            if (sizes.Count == 0) return entry;

            sizes.Sort((a, b) =>
            {
                int byInner = a.InnerDiameterM.CompareTo(b.InnerDiameterM);
                return byInner != 0 ? byInner : a.NominalDiameterM.CompareTo(b.NominalDiameterM);
            });

            entry.Sizes = sizes;
            entry.Source = "Pipe type \"" + pipeType.Name + "\"";
            return entry;
        }
    }
}
