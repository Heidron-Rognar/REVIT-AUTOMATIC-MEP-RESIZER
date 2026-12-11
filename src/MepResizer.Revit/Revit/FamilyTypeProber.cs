using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace MepResizer.Revit
{
    /// <summary>
    /// Lists the types of a family and creates temporary instances of them, so that the
    /// size of a type's connectors can be read from the model. Shared by the pipe and the
    /// duct type matchers.
    /// </summary>
    internal sealed class FamilyTypeProber
    {
        private readonly Document _doc;
        private readonly Type _fallbackCurveType;
        private readonly Dictionary<ElementId, IList<FamilySymbol>> _symbolsByFamily =
            new Dictionary<ElementId, IList<FamilySymbol>>();

        private bool _levelLoaded;
        private Level _level;

        /// <param name="doc">The model.</param>
        /// <param name="fallbackCurveType">
        /// The kind of curve a face-based family can be placed on when the item is not
        /// connected to one: <c>typeof(Pipe)</c> or <c>typeof(Duct)</c>.
        /// </param>
        public FamilyTypeProber(Document doc, Type fallbackCurveType)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            _fallbackCurveType = fallbackCurveType;
        }

        /// <summary>The types of a family, loaded once per family.</summary>
        public IList<FamilySymbol> GetSymbols(Family family)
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

        /// <summary>True when temporary instances may be created in the model.</summary>
        public bool CanProbe()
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
        /// Creates an instance of a type the way the given item is placed. Returns null when
        /// no instance could be created.
        /// </summary>
        public FamilyInstance Create(FamilySymbol symbol, FamilyInstance like)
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
                Level level = GetLevel(like);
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
                if (TryGetHostFace(like, out face, out point, out direction))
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
        /// A face a face-based family can be placed on: a face of the curve connected to the
        /// item, or of any curve of the kind this prober was made for.
        /// </summary>
        private bool TryGetHostFace(FamilyInstance instance, out Reference face, out XYZ point, out XYZ direction)
        {
            face = null;
            point = null;
            direction = null;

            try
            {
                Element host = ConnectedCurve(instance);
                if (host == null && _fallbackCurveType != null)
                    host = new FilteredElementCollector(_doc).OfClass(_fallbackCurveType).FirstElement();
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

        private static Element ConnectedCurve(FamilyInstance instance)
        {
            MEPModel model = instance.MEPModel;
            if (model == null || model.ConnectorManager == null) return null;

            foreach (Connector connector in model.ConnectorManager.Connectors)
            {
                if (connector == null) continue;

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
    }
}
