using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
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
    /// </summary>
    internal sealed class FittingTypeMatcher : IFittingTypeProvider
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
        private readonly Dictionary<ElementId, IList<FamilySymbol>> _symbolsByFamily =
            new Dictionary<ElementId, IList<FamilySymbol>>();

        // Null means that the sizes of a family could not be read from the model.
        private readonly Dictionary<ElementId, IDictionary<ElementId, double>> _sizesByFamily =
            new Dictionary<ElementId, IDictionary<ElementId, double>>();

        private bool _levelLoaded;
        private Level _level;

        public FittingTypeMatcher(Document doc)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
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
            IList<FamilySymbol> symbols = GetSymbols(family);

            if (symbols.Count > 0 && symbols.Count <= MaxProbesPerFamily && CanProbe())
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

        private bool CanProbe()
        {
            try
            {
                return !_doc.IsModifiable && !_doc.IsReadOnly && !_doc.IsFamilyDocument;
            }
            catch (Exception)
            {
                return false;
            }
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

                    FamilyInstance probe = Create(symbol, instance);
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

        private FamilyInstance Create(FamilySymbol symbol, FamilyInstance instance)
        {
            FamilyInstance probe = null;

            try
            {
                probe = _doc.Create.NewFamilyInstance(XYZ.Zero, symbol, StructuralType.NonStructural);
            }
            catch (Exception)
            {
            }

            if (probe == null)
            {
                Level level = GetLevel(instance);
                if (level != null)
                {
                    try
                    {
                        probe = _doc.Create.NewFamilyInstance(XYZ.Zero, symbol, level, StructuralType.NonStructural);
                    }
                    catch (Exception)
                    {
                    }
                }
            }

            if (probe == null)
            {
                Reference face;
                XYZ point;
                XYZ direction;
                if (TryGetHostFace(instance, out face, out point, out direction))
                {
                    try
                    {
                        probe = _doc.Create.NewFamilyInstance(face, point, direction, symbol);
                    }
                    catch (Exception)
                    {
                    }
                }
            }

            return probe;
        }

        private Level GetLevel(FamilyInstance instance)
        {
            if (_levelLoaded) return _level;
            _levelLoaded = true;

            try
            {
                _level = _doc.GetElement(instance.LevelId) as Level;
                if (_level == null)
                    _level = new FilteredElementCollector(_doc).OfClass(typeof(Level)).FirstElement() as Level;
            }
            catch (Exception)
            {
                _level = null;
            }

            return _level;
        }

        /// <summary>
        /// A face a face-based family can be placed on: a face of a pipe connected to the
        /// item, or of any pipe in the model.
        /// </summary>
        private bool TryGetHostFace(FamilyInstance instance, out Reference face, out XYZ point, out XYZ direction)
        {
            face = null;
            point = null;
            direction = null;

            try
            {
                Element host = ConnectedPipe(instance);
                if (host == null)
                    host = new FilteredElementCollector(_doc).OfClass(typeof(Pipe)).FirstElement();
                if (host == null) return false;

                var options = new Options { ComputeReferences = true };
                GeometryElement geometry = host.get_Geometry(options);
                if (geometry == null) return false;

                Face other = null;
                UV otherPoint = null;

                foreach (GeometryObject item in geometry)
                {
                    var solid = item as Solid;
                    if (solid == null || solid.Faces.Size == 0) continue;

                    foreach (Face candidate in solid.Faces)
                    {
                        if (candidate.Reference == null) continue;

                        BoundingBoxUV box = candidate.GetBoundingBox();
                        if (box == null) continue;

                        UV middle = new UV((box.Min.U + box.Max.U) / 2.0, (box.Min.V + box.Max.V) / 2.0);

                        if (candidate is PlanarFace)
                        {
                            if (SetFace(candidate, middle, out face, out point, out direction)) return true;
                        }
                        else if (other == null)
                        {
                            other = candidate;
                            otherPoint = middle;
                        }
                    }
                }

                if (other != null) return SetFace(other, otherPoint, out face, out point, out direction);
            }
            catch (Exception)
            {
            }

            face = null;
            point = null;
            direction = null;
            return false;
        }

        private static bool SetFace(Face candidate, UV at, out Reference face, out XYZ point, out XYZ direction)
        {
            face = null;
            point = null;
            direction = null;

            XYZ location = candidate.Evaluate(at);
            XYZ normal = candidate.ComputeNormal(at);
            if (location == null || normal == null) return false;

            // The direction defines the rotation on the face and cannot be parallel to its normal.
            XYZ vector = normal.CrossProduct(XYZ.BasisZ);
            if (vector.GetLength() < 1e-6) vector = XYZ.BasisX;

            face = candidate.Reference;
            point = location;
            direction = vector;
            return true;
        }

        private static Element ConnectedPipe(FamilyInstance instance)
        {
            MEPModel model = instance.MEPModel;
            if (model == null || model.ConnectorManager == null) return null;

            foreach (Connector connector in model.ConnectorManager.Connectors)
            {
                if (connector == null || connector.Domain != Domain.DomainPiping) continue;

                ConnectorSet linked = connector.AllRefs;
                if (linked == null) continue;

                foreach (Connector other in linked)
                {
                    if (other == null) continue;
                    if (other.Owner is MEPCurve) return other.Owner;
                }
            }

            return null;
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

            foreach (FamilySymbol symbol in GetSymbols(family))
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
            foreach (FamilySymbol symbol in GetSymbols(family))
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

        private IList<FamilySymbol> GetSymbols(Family family)
        {
            IList<FamilySymbol> symbols;
            if (_symbolsByFamily.TryGetValue(family.Id, out symbols)) return symbols;

            symbols = new List<FamilySymbol>();
            IList<Element> elements = new FilteredElementCollector(_doc)
                .WherePasses(new FamilySymbolFilter(family.Id))
                .ToElements();

            foreach (Element element in elements)
            {
                var symbol = element as FamilySymbol;
                if (symbol != null) symbols.Add(symbol);
            }

            _symbolsByFamily[family.Id] = symbols;
            return symbols;
        }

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
