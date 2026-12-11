using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit
{
    /// <summary>
    /// Finds the type a duct fitting, damper or air terminal must switch to when the ducts
    /// around it change size.
    ///
    /// The size of a type is the size of its HVAC connectors, which has to equal the size of
    /// the ducts. It is read from temporary instances of the types, created and removed
    /// again inside a transaction that is rolled back. When a family cannot be instantiated
    /// that way, the size is predicted from the names of its types ("600x400", "\u00D8400",
    /// "400 mm", "16"), calibrated on the item as it is now; such a proposal is marked as
    /// not verified, and ResizerService checks the connectors after the type change and
    /// restores the original type when they do not fit.
    /// </summary>
    internal sealed class DuctFittingTypeMatcher : IDuctFittingTypeProvider
    {
        private const int MaxProbesPerFamily = 120;

        /// <summary>A predicted size is accepted up to this relative difference from the target.</summary>
        private const double PredictionTolerance = 0.10;

        /// <summary>A size read from the model must match the target within this relative difference.</summary>
        private const double MatchTolerance = 0.02;

        private readonly Document _doc;
        private readonly FamilyTypeProber _prober;

        // Null means that the sizes of a family could not be read from the model.
        private readonly Dictionary<ElementId, IDictionary<ElementId, DuctSize>> _sizesByFamily =
            new Dictionary<ElementId, IDictionary<ElementId, DuctSize>>();

        public DuctFittingTypeMatcher(Document doc)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            _prober = new FamilyTypeProber(_doc, typeof(Duct));
        }

        public FittingTypeProposal ProposeDuct(NetworkNode node, DuctSize targetSize)
        {
            if (node == null || targetSize == null) return null;

            var instance = _doc.GetElement(node.Key) as FamilyInstance;
            if (instance == null) return null;

            FamilySymbol current = instance.Symbol;
            Family family = current != null ? current.Family : null;
            if (family == null) return null;

            IDictionary<ElementId, DuctSize> sizes = GetProbedSizes(family, instance, current, node.CurrentDuctSize);
            if (sizes != null)
            {
                // The sizes of the family's types are known: only a type that fits is proposed.
                FamilySymbol exact = Best(sizes, current, targetSize);
                return exact != null ? Proposal(exact, true) : null;
            }

            return Predict(family, current, node.CurrentDuctSize, targetSize);
        }

        /// <summary>
        /// True when every HVAC connector of the element has the given size. Used to check a
        /// type change.
        /// </summary>
        public static bool MatchesSize(Element element, DuctSize targetSize)
        {
            DuctSize size = ConnectorHelper.GetDuctSize(element);
            return size != null && targetSize != null && Fits(size, targetSize);
        }

        // ---- sizes read from the model ------------------------------------------------

        /// <summary>
        /// Connector size of every type of a family, read from temporary instances. Returns
        /// null when the family cannot be instantiated, or when the instance as it is now
        /// shows that the size of an item does not follow its type.
        /// </summary>
        private IDictionary<ElementId, DuctSize> GetProbedSizes(
            Family family, FamilyInstance instance, FamilySymbol current, DuctSize currentSize)
        {
            IDictionary<ElementId, DuctSize> sizes;
            if (_sizesByFamily.TryGetValue(family.Id, out sizes)) return sizes;

            sizes = null;
            IList<FamilySymbol> symbols = _prober.GetSymbols(family);

            if (symbols.Count > 0 && symbols.Count <= MaxProbesPerFamily && _prober.CanProbe())
            {
                try
                {
                    var measured = new Dictionary<ElementId, DuctSize>();
                    foreach (FamilySymbol symbol in symbols)
                    {
                        DuctSize size = ProbeSize(symbol, instance);
                        if (size != null) measured[symbol.Id] = size;
                    }

                    DuctSize currentProbed;
                    if (currentSize != null &&
                        measured.TryGetValue(current.Id, out currentProbed) &&
                        Fits(currentProbed, currentSize))
                    {
                        sizes = measured;
                    }
                }
                catch (Exception)
                {
                    sizes = null;
                }
            }

            _sizesByFamily[family.Id] = sizes;
            return sizes;
        }

        /// <summary>
        /// Creates a temporary instance of a type, reads its connector size and removes it
        /// again. Returns null when no instance could be created or the connectors differ.
        /// </summary>
        private DuctSize ProbeSize(FamilySymbol symbol, FamilyInstance instance)
        {
            DuctSize size = null;
            bool started = false;

            using (var transaction = new Transaction(_doc, "MEP Resizer: read duct fitting size"))
            {
                try
                {
                    transaction.Start();
                    started = true;

                    if (!symbol.IsActive) symbol.Activate();

                    FamilyInstance probe = _prober.Create(symbol, instance);
                    if (probe != null)
                    {
                        _doc.Regenerate();
                        size = ConnectorHelper.GetDuctSize(probe);
                    }
                }
                catch (Exception)
                {
                    size = null;
                }
                finally
                {
                    if (started)
                    {
                        try
                        {
                            transaction.RollBack();
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
            }

            return size;
        }

        private FamilySymbol Best(IDictionary<ElementId, DuctSize> sizes, FamilySymbol current, DuctSize targetSize)
        {
            FamilySymbol best = null;
            double bestDifference = double.MaxValue;

            foreach (KeyValuePair<ElementId, DuctSize> entry in sizes)
            {
                if (entry.Key == current.Id) continue;
                if (!Fits(entry.Value, targetSize)) continue;

                double difference = Difference(entry.Value, targetSize);
                if (difference >= bestDifference) continue;

                var symbol = _doc.GetElement(entry.Key) as FamilySymbol;
                if (symbol == null) continue;

                best = symbol;
                bestDifference = difference;
            }

            return best;
        }

        /// <summary>True when two sizes have the same shape and sides within the tolerance.</summary>
        private static bool Fits(DuctSize size, DuctSize target)
        {
            if (size == null || target == null || size.Shape != target.Shape) return false;

            double longTolerance = Math.Max(1e-4, Math.Max(size.LongSideM, target.LongSideM) * MatchTolerance);
            double shortTolerance = Math.Max(1e-4, Math.Max(size.ShortSideM, target.ShortSideM) * MatchTolerance);

            return Math.Abs(size.LongSideM - target.LongSideM) <= longTolerance &&
                   Math.Abs(size.ShortSideM - target.ShortSideM) <= shortTolerance;
        }

        /// <summary>Relative difference of two sizes of the same shape; zero when equal.</summary>
        private static double Difference(DuctSize size, DuctSize target)
        {
            double longer = Math.Abs(size.LongSideM - target.LongSideM) / target.LongSideM;
            double shorter = Math.Abs(size.ShortSideM - target.ShortSideM) / target.ShortSideM;
            return Math.Max(longer, shorter);
        }

        // ---- sizes predicted from the type names ----------------------------------------

        private FittingTypeProposal Predict(Family family, FamilySymbol current, DuctSize currentSize, DuctSize targetSize)
        {
            double? unitScale = BareNumberScale(family, current, currentSize);

            FamilySymbol best = null;
            double bestDifference = double.MaxValue;

            foreach (FamilySymbol symbol in _prober.GetSymbols(family))
            {
                if (symbol.Id == current.Id) continue;

                DuctSize predicted;
                if (!DuctSizeText.TryParse(symbol.Name, unitScale, out predicted)) continue;
                if (predicted.Shape != targetSize.Shape) continue;

                double difference = Difference(predicted, targetSize);
                if (difference > PredictionTolerance || difference >= bestDifference) continue;

                best = symbol;
                bestDifference = difference;
            }

            return best != null ? Proposal(best, false) : null;
        }

        /// <summary>
        /// Metres per unit of the bare numbers in the type names of a family: millimetres or
        /// inches. Taken from the item as it is now, else from the numbers used in the family.
        /// </summary>
        private double? BareNumberScale(Family family, FamilySymbol current, DuctSize currentSize)
        {
            double first;
            double second;
            bool pair;

            if (current != null && currentSize != null &&
                DuctSizeText.TryParseBareNumbers(current.Name, out first, out second, out pair))
            {
                double number = Math.Max(first, second);
                if (number > 0.0) return currentSize.LongSideM / number < 0.005 ? (double?)0.001 : 0.0254;
            }

            // A duct is never smaller than 50 mm, and an inch size is rarely above 60.
            double smallest = double.MaxValue;
            foreach (FamilySymbol symbol in _prober.GetSymbols(family))
            {
                if (!DuctSizeText.TryParseBareNumbers(symbol.Name, out first, out second, out pair)) continue;

                double number = Math.Min(first, second);
                if (number < smallest) smallest = number;
            }

            if (smallest == double.MaxValue) return null;
            return smallest <= 12.0 ? (double?)0.0254 : 0.001;
        }

        private static FittingTypeProposal Proposal(FamilySymbol symbol, bool sizeVerified)
        {
            // The loss of a duct item is defined on the connectors of its instance, so the
            // loss of the type it switches to is only known once the change is applied.
            return new FittingTypeProposal
            {
                TypeKey = symbol.UniqueId,
                TypeName = symbol.Name,
                Loss = null,
                SizeVerified = sizeVerified
            };
        }
    }
}
