using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit
{
    /// <summary>
    /// Finds the type a fitting or valve must switch to when the pipes around it change size.
    ///
    /// The size of a type is the diameter of its piping connectors, which has to equal the
    /// diameter of the pipes. It is read from temporary instances of the types, created and
    /// removed again inside a transaction that is rolled back. When a family cannot be
    /// instantiated that way, the size is predicted from the size parameters and the names of
    /// its types ("DN80", "80 mm", "3\"", "80"), calibrated on the item as it is now; such a
    /// proposal is marked as not verified, and ResizerService checks the connectors after the
    /// type change and restores the original type when they do not fit.
    ///
    /// Most stock pipe fittings have one connector-driven type instead of a type per size.
    /// Those are recognised separately and their round connectors are resized in place.
    /// </summary>
    internal sealed class FittingTypeMatcher : IFittingTypeProvider, IFittingConnectorProvider
    {
        private const int MaxProbesPerFamily = 120;

        /// <summary>A predicted size is accepted up to this relative difference from the target.</summary>
        private const double PredictionTolerance = 0.10;

        /// <summary>A size read from the model must match the target within this relative difference.</summary>
        private const double MatchTolerance = 0.02;

        private static readonly string[] DesignationParameterNames =
        {
            "Size",
            "Pipe Size",
            "Nominal Size",
            "Trade Size",
            "Valve Size",
            "Nominal Diameter",
            "Diameter"
        };

        private static readonly string[] DiameterParameterFragments =
        {
            "outerdiameter",
            "outsidediameter",
            "connectordiameter"
        };

        private readonly Document _doc;
        private readonly FamilyTypeProber _prober;

        // Null means that the sizes of a family could not be read from the model.
        private readonly Dictionary<ElementId, IDictionary<ElementId, double>> _sizesByFamily =
            new Dictionary<ElementId, IDictionary<ElementId, double>>();

        public FittingTypeMatcher(Document doc)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            _prober = new FamilyTypeProber(_doc, typeof(Pipe));
        }

        public FittingTypeProposal Propose(NetworkNode node, double targetSizeM)
        {
            if (node == null || !(targetSizeM > 0.0)) return null;

            var instance = _doc.GetElement(node.Key) as FamilyInstance;
            if (instance == null) return null;

            FamilySymbol current = instance.Symbol;
            Family family = current != null ? current.Family : null;
            if (family == null) return null;

            IDictionary<ElementId, double> sizes = GetProbedSizes(family, instance, current, node.SizeM);
            if (sizes != null)
            {
                // The sizes of the family's types are known: only a type that fits is proposed.
                FamilySymbol exact = Best(sizes, current, targetSizeM);
                return exact != null ? Proposal(exact, node, true) : null;
            }

            return Predict(family, current, node.SizeM, targetSizeM, node);
        }

        /// <summary>
        /// True when every piping connector of the element is round and has the given size.
        /// Used to check a type change.
        /// </summary>
        public static bool MatchesSize(Element element, double targetSizeM)
        {
            double size = ConnectorHelper.GetPipingSize(element);
            return size > 0.0 && Math.Abs(size - targetSizeM) <= Math.Max(1e-4, targetSizeM * MatchTolerance);
        }

        /// <summary>
        /// Stock pipe fittings normally carry their diameter on each connector rather than
        /// in a family type. Those items can follow the connected pipes directly. Families
        /// with several size-coded types are left to the normal type-change path.
        /// </summary>
        public FittingTypeProposal ProposeConnectorResize(
            NetworkNode node,
            IDictionary<string, double> targetSizesByPort)
        {
            if (node == null || targetSizesByPort == null || targetSizesByPort.Count == 0) return null;

            var instance = _doc.GetElement(node.Key) as FamilyInstance;
            if (instance == null || instance.MEPModel == null) return null;

            FamilySymbol current = instance.Symbol;
            Family family = current != null ? current.Family : null;
            if (family == null || HasSizeCodedTypes(family, instance, current, node)) return null;

            // Do not require a readable *current* radius here. In some Revit families the
            // connector is round and can be resized through its associated family parameter,
            // but Connector.Radius reports zero before that parameter is written. The pipe
            // targets are still sufficient; verify that each target key resolves to a real
            // round connector on this instance instead.
            var roundConnectorKeys = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (Connector connector in instance.MEPModel.ConnectorManager.Connectors)
                {
                    if (connector == null || connector.Domain != Domain.DomainPiping ||
                        connector.ConnectorType == ConnectorType.Logical ||
                        connector.Shape != ConnectorProfileType.Round)
                        continue;

                    roundConnectorKeys.Add(NetworkBuilder.PortKey(instance, connector));
                }
            }
            catch (Exception)
            {
                return null;
            }

            if (roundConnectorKeys.Count == 0) return null;
            foreach (KeyValuePair<string, double> target in targetSizesByPort)
            {
                if (!(target.Value > 0.0) || !roundConnectorKeys.Contains(target.Key)) return null;
            }

            return new FittingTypeProposal
            {
                ResizeConnectors = true,
                SizeVerified = true
            };
        }

        /// <summary>
        /// True when the family exposes several distinct size designations or probed
        /// connector sizes. Such families need a type switch rather than a connector edit.
        /// </summary>
        private bool HasSizeCodedTypes(
            Family family,
            FamilyInstance instance,
            FamilySymbol current,
            NetworkNode node)
        {
            IList<FamilySymbol> symbols = _prober.GetSymbols(family);
            if (symbols.Count < 2) return false;

            double first = 0.0;
            bool distinct = false;
            foreach (FamilySymbol symbol in symbols)
            {
                double value = SizeCodedValue(symbol);
                if (!(value > 0.0)) continue;
                if (!(first > 0.0)) first = value;
                else if (Math.Abs(value - first) > Math.Max(1e-6, 0.01 * Math.Max(value, first))) distinct = true;
            }

            if (distinct) return true;
            if (!(node.SizeM > 0.0)) return false;

            IDictionary<ElementId, double> probed = GetProbedSizes(family, instance, current, node.SizeM);
            if (probed == null) return false;

            double smallest = 0.0;
            double largest = 0.0;
            foreach (double size in probed.Values)
            {
                if (!(size > 0.0)) continue;
                if (!(smallest > 0.0) || size < smallest) smallest = size;
                if (size > largest) largest = size;
            }

            return smallest > 0.0 &&
                   Math.Abs(largest - smallest) > Math.Max(1e-4, smallest * MatchTolerance);
        }

        /// <summary>A size designation encoded in a type's name or parameters, or zero.</summary>
        private static double SizeCodedValue(FamilySymbol symbol)
        {
            if (symbol == null) return 0.0;

            double meters;
            if (PipeSizeText.TryParse(symbol.Name, out meters)) return meters;

            double bare;
            if (double.TryParse(symbol.Name.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out bare) && bare > 0.0)
                return bare;

            double diameter = ReadDiameter(symbol);
            if (diameter > 0.0) return diameter;

            foreach (string name in DesignationParameterNames)
            {
                Parameter parameter = Lookup(symbol, name);
                if (parameter == null || !parameter.HasValue) continue;

                if (parameter.StorageType == StorageType.String &&
                    PipeSizeText.TryParse(parameter.AsString(), out meters)) return meters;

                if (parameter.StorageType != StorageType.Double) continue;
                double value = parameter.AsDouble();
                ForgeTypeId dataType = parameter.Definition != null ? parameter.Definition.GetDataType() : null;
                if (value > 0.0 && dataType != null && UnitUtils.IsMeasurableSpec(dataType))
                    return RevitUnits.ToMeters(value);
            }

            return 0.0;
        }

        // ---- sizes read from the model ------------------------------------------------

        /// <summary>
        /// Connector size of every type of a family, read from temporary instances. Returns
        /// null when the family cannot be instantiated, or when the instance as it is now
        /// shows that the size of an item does not follow its type.
        /// </summary>
        private IDictionary<ElementId, double> GetProbedSizes(
            Family family, FamilyInstance instance, FamilySymbol current, double currentSizeM)
        {
            IDictionary<ElementId, double> sizes;
            if (_sizesByFamily.TryGetValue(family.Id, out sizes)) return sizes;

            sizes = null;
            IList<FamilySymbol> symbols = _prober.GetSymbols(family);

            if (symbols.Count > 0 && symbols.Count <= MaxProbesPerFamily && _prober.CanProbe())
            {
                try
                {
                    var measured = new Dictionary<ElementId, double>();
                    foreach (FamilySymbol symbol in symbols)
                    {
                        double size = ProbeSize(symbol, instance);
                        if (size > 0.0) measured[symbol.Id] = size;
                    }

                    double currentProbed;
                    if (currentSizeM > 0.0 &&
                        measured.TryGetValue(current.Id, out currentProbed) &&
                        Math.Abs(currentProbed - currentSizeM) <= Math.Max(1e-4, currentSizeM * MatchTolerance))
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
        /// again. Returns zero when no instance could be created or the connectors differ.
        /// </summary>
        private double ProbeSize(FamilySymbol symbol, FamilyInstance instance)
        {
            double size = 0.0;
            bool started = false;

            using (var transaction = new Transaction(_doc, "MEP Resizer: read fitting size"))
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
                        size = ConnectorHelper.GetPipingSize(probe);
                    }
                }
                catch (Exception)
                {
                    size = 0.0;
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

        private FamilySymbol Best(IDictionary<ElementId, double> sizes, FamilySymbol current, double targetSizeM)
        {
            double tolerance = Math.Max(1e-4, targetSizeM * MatchTolerance);

            FamilySymbol best = null;
            double bestDifference = double.MaxValue;

            foreach (KeyValuePair<ElementId, double> entry in sizes)
            {
                if (entry.Key == current.Id) continue;

                double difference = Math.Abs(entry.Value - targetSizeM);
                if (difference > tolerance || difference >= bestDifference) continue;

                var symbol = _doc.GetElement(entry.Key) as FamilySymbol;
                if (symbol == null) continue;

                best = symbol;
                bestDifference = difference;
            }

            return best;
        }

        // ---- sizes predicted from parameters and names ----------------------------------

        private FittingTypeProposal Predict(
            Family family, FamilySymbol current, double currentSizeM, double targetSizeM, NetworkNode node)
        {
            double? unitScale = BareNumberScale(family, current, currentSizeM);

            // How much larger a connector is than the size its type is named after.
            double currentDesignation = ReadDesignation(current, unitScale);
            double scale = currentDesignation > 0.0 && currentSizeM > 0.0 ? currentSizeM / currentDesignation : 1.0;

            FamilySymbol best = null;
            double bestDifference = double.MaxValue;
            bool bestIsDiameter = false;

            foreach (FamilySymbol symbol in _prober.GetSymbols(family))
            {
                if (symbol.Id == current.Id) continue;

                double diameter = ReadDiameter(symbol);
                double predicted = diameter > 0.0 ? diameter : ReadDesignation(symbol, unitScale) * scale;
                if (!(predicted > 0.0)) continue;

                double difference = Math.Abs(predicted - targetSizeM) / targetSizeM;
                if (difference > PredictionTolerance || difference >= bestDifference) continue;

                best = symbol;
                bestDifference = difference;
                bestIsDiameter = diameter > 0.0;
            }

            if (best == null) return null;

            bool verified = bestIsDiameter && bestDifference <= MatchTolerance;
            return Proposal(best, node, verified);
        }

        /// <summary>
        /// Metres per unit of the bare numbers in the type names of a family: millimetres or
        /// inches. Taken from the item as it is now, else from the numbers used in the family.
        /// </summary>
        private double? BareNumberScale(Family family, FamilySymbol current, double currentSizeM)
        {
            double number;
            if (current != null && currentSizeM > 0.0 && PipeSizeText.TryParseBareNumber(current.Name, out number))
                return currentSizeM / number < 0.005 ? (double?)0.001 : 0.0254;

            double largest = 0.0;
            foreach (FamilySymbol symbol in _prober.GetSymbols(family))
            {
                if (PipeSizeText.TryParseBareNumber(symbol.Name, out number) && number > largest) largest = number;
            }

            if (!(largest > 0.0)) return null;
            return largest <= 12.0 ? (double?)0.0254 : 0.001;
        }

        /// <summary>The size a type is named after, in metres; zero when it cannot be read.</summary>
        private static double ReadDesignation(FamilySymbol symbol, double? unitScale)
        {
            if (symbol == null) return 0.0;

            foreach (string name in DesignationParameterNames)
            {
                Parameter parameter = Lookup(symbol, name);
                if (parameter == null || !parameter.HasValue) continue;

                if (parameter.StorageType == StorageType.String)
                {
                    double meters = Parse(parameter.AsString(), unitScale);
                    if (meters > 0.0) return meters;
                }
                else if (parameter.StorageType == StorageType.Double)
                {
                    double value = parameter.AsDouble();
                    if (double.IsNaN(value) || double.IsInfinity(value) || !(value > 0.0)) continue;

                    ForgeTypeId dataType = parameter.Definition != null ? parameter.Definition.GetDataType() : null;
                    if (dataType != null && UnitUtils.IsMeasurableSpec(dataType)) return RevitUnits.ToMeters(value);

                    double meters = Parse(value.ToString(System.Globalization.CultureInfo.InvariantCulture), unitScale);
                    if (meters > 0.0) return meters;
                }
            }

            return Parse(symbol.Name, unitScale);
        }

        private static double Parse(string text, double? unitScale)
        {
            double meters;
            if (PipeSizeText.TryParse(text, out meters)) return meters;

            double number;
            if (unitScale.HasValue && PipeSizeText.TryParseBareNumber(text, out number)) return number * unitScale.Value;

            return 0.0;
        }

        /// <summary>
        /// Connector diameter of a type, when a type parameter holds it; zero otherwise.
        /// </summary>
        private static double ReadDiameter(FamilySymbol symbol)
        {
            foreach (Parameter parameter in symbol.Parameters)
            {
                if (parameter == null || !parameter.HasValue || parameter.StorageType != StorageType.Double) continue;
                if (parameter.Definition == null) continue;

                string name = Normalise(parameter.Definition.Name);
                if (!Contains(name, DiameterParameterFragments)) continue;
                if (!UnitUtils.IsMeasurableSpec(parameter.Definition.GetDataType())) continue;

                double value = parameter.AsDouble();
                if (double.IsNaN(value) || double.IsInfinity(value) || !(value > 0.0)) continue;

                return RevitUnits.ToMeters(value);
            }

            return 0.0;
        }

        private static bool Contains(string name, string[] fragments)
        {
            foreach (string fragment in fragments)
            {
                if (name.IndexOf(fragment, StringComparison.Ordinal) >= 0) return true;
            }

            return false;
        }

        private static string Normalise(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;

            var text = new System.Text.StringBuilder(name.Length);
            foreach (char character in name)
            {
                if (char.IsLetterOrDigit(character)) text.Append(char.ToLowerInvariant(character));
            }

            return text.ToString();
        }

        private static Parameter Lookup(FamilySymbol symbol, string name)
        {
            try
            {
                return symbol.LookupParameter(name);
            }
            catch (Exception)
            {
                return null;
            }
        }

        // ---- types of a family ----------------------------------------------------------

        private FittingTypeProposal Proposal(FamilySymbol symbol, NetworkNode node, bool sizeVerified)
        {
            return new FittingTypeProposal
            {
                TypeKey = symbol.UniqueId,
                TypeName = symbol.Name,
                Loss = FittingLossReader.ReadType(symbol, node.IsAccessory),
                SizeVerified = sizeVerified
            };
        }
    }
}
