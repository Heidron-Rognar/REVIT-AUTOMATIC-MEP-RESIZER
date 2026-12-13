using System;
using Autodesk.Revit.DB;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Rules;

namespace MepResizer.Revit
{
    /// <summary>Where the design flow of a piece of equipment came from.</summary>
    internal sealed class FlowReading
    {
        /// <summary>Design flow in m3/s, or null when no value was found.</summary>
        public double? FlowM3s { get; set; }

        /// <summary>Human-readable description of the source.</summary>
        public string Source { get; set; }
    }

    /// <summary>Reads equipment design flow from configured parameters or connector calculations.</summary>
    internal static class FlowReader
    {
        public static FlowReading Read(Element element, ResizerSettings settings, Document doc)
        {
            return Read(element, settings, doc, Domain.DomainPiping);
        }

        /// <summary>
        /// Reads the design flow of a piece of equipment or an air terminal in the given
        /// discipline (piping or HVAC).
        /// </summary>
        public static FlowReading Read(Element element, ResizerSettings settings, Document doc, Domain domain)
        {
            if (element == null) throw new ArgumentNullException(nameof(element));
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            string name = settings.FlowParameterName;
            if (!string.IsNullOrWhiteSpace(name))
            {
                name = name.Trim();
                Parameter named = FindParameter(element, name, doc);
                if (named == null)
                {
                    return new FlowReading
                    {
                        FlowM3s = null,
                        Source = "Parameter \"" + name + "\" was not found"
                    };
                }

                return FromParameter(named, settings, "Parameter \"" + name + "\"");
            }

            // Built-in flow: what the connectors carry. The flow leaving the equipment is
            // the sum over its outlet connectors; a pump's supply and return connectors
            // therefore do not add up to twice the flow.
            double outFlow = 0.0;
            double inFlow = 0.0;
            double anyFlow = 0.0;
            ConnectorManager manager = ConnectorHelper.GetConnectorManager(element);
            if (manager != null)
            {
                foreach (Connector connector in manager.Connectors)
                {
                    if (connector == null || connector.Domain != domain) continue;
                    if (!connector.IsConnected) continue;

                    double flow = Math.Abs(connector.Flow);
                    if (flow > anyFlow) anyFlow = flow;

                    if (connector.Direction == FlowDirectionType.Out) outFlow += flow;
                    else if (connector.Direction == FlowDirectionType.In) inFlow += flow;
                }
            }

            double connectorFlow = Math.Max(outFlow, inFlow);
            if (!(connectorFlow > 0.0)) connectorFlow = anyFlow;

            if (connectorFlow > 0.0)
            {
                return new FlowReading
                {
                    FlowM3s = RevitUnits.FlowToSi(connectorFlow),
                    Source = "Calculated flow through the connectors"
                };
            }

            // A flow-type instance parameter, for example a family's own "Flow" parameter.
            Parameter best = null;
            foreach (Parameter parameter in element.Parameters)
            {
                if (parameter == null || parameter.Definition == null) continue;
                if (!IsFlow(parameter)) continue;
                if (!parameter.HasValue) continue;

                double value;
                if (parameter.StorageType != StorageType.Double) continue;
                value = parameter.AsDouble();
                if (!(value > 0.0)) continue;

                if (best == null || parameter.IsReadOnly == false)
                    best = parameter;
            }

            if (best != null)
                return FromParameter(best, settings, "Parameter \"" + best.Definition.Name + "\"");

            return new FlowReading { FlowM3s = null, Source = "No flow value was found" };
        }

        private static Parameter FindParameter(Element element, string name, Document doc)
        {
            Parameter parameter = element.LookupParameter(name);
            if (parameter != null) return parameter;

            // Fall back to the element's type (for example a flow defined on the family type).
            if (doc != null)
            {
                ElementId typeId = element.GetTypeId();
                if (typeId != null && typeId != ElementId.InvalidElementId)
                {
                    Element type = doc.GetElement(typeId);
                    if (type != null) return type.LookupParameter(name);
                }
            }

            return null;
        }

        private static FlowReading FromParameter(Parameter parameter, ResizerSettings settings, string source)
        {
            var reading = new FlowReading { Source = source, FlowM3s = null };

            if (!parameter.HasValue) return reading;

            double value;
            switch (parameter.StorageType)
            {
                case StorageType.Double:
                    value = parameter.AsDouble();
                    break;

                case StorageType.Integer:
                    value = parameter.AsInteger();
                    break;

                case StorageType.String:
                    if (!UnitConverter.TryParseNumber(parameter.AsString(), out value)) return reading;
                    break;

                default:
                    return reading;
            }

            if (parameter.StorageType == StorageType.Double)
            {
                if (IsFlow(parameter))
                {
                    reading.FlowM3s = RevitUnits.FlowToSi(value);
                    return reading;
                }

                // A plain number is interpreted in the flow unit shown in the dialog.
            }

            reading.FlowM3s = UnitConverter.FlowToSi(value, settings.FlowUnit);
            return reading;
        }

        private static bool IsFlow(Parameter parameter)
        {
            Definition definition = parameter.Definition;
            if (definition == null) return false;
            ForgeTypeId dataType = definition.GetDataType();
            return dataType != null && (dataType.Equals(SpecTypeId.Flow) || dataType.Equals(SpecTypeId.AirFlow));
        }
    }

    /// <summary>Connector access that works for every element type the add-in traverses.</summary>
    internal static class ConnectorHelper
    {
        public static ConnectorManager GetConnectorManager(Element element)
        {
            var pipe = element as Autodesk.Revit.DB.Plumbing.Pipe;
            if (pipe != null) return pipe.ConnectorManager;

            var flexPipe = element as Autodesk.Revit.DB.Plumbing.FlexPipe;
            if (flexPipe != null) return flexPipe.ConnectorManager;

            var duct = element as Autodesk.Revit.DB.Mechanical.Duct;
            if (duct != null) return duct.ConnectorManager;

            var flexDuct = element as Autodesk.Revit.DB.Mechanical.FlexDuct;
            if (flexDuct != null) return flexDuct.ConnectorManager;

            var instance = element as FamilyInstance;
            if (instance != null && instance.MEPModel != null) return instance.MEPModel.ConnectorManager;

            return null;
        }

        /// <summary>Diameter of one round piping connector in metres; zero when unknown.</summary>
        public static double GetPipingConnectorSize(Connector connector)
        {
            if (connector == null || connector.Domain != Domain.DomainPiping) return 0.0;
            if (connector.ConnectorType == ConnectorType.Logical) return 0.0;

            try
            {
                if (connector.Shape != ConnectorProfileType.Round) return 0.0;
                double diameter = RevitUnits.ToMeters(connector.Radius * 2.0);
                return diameter > 0.0 ? diameter : 0.0;
            }
            catch (Exception)
            {
                return 0.0;
            }
        }

        /// <summary>
        /// Size of an element's piping connectors in metres: the diameter when every
        /// connector is round and of the same size. Zero when the element has no piping
        /// connector, a connector of another shape, or connectors of different sizes.
        /// </summary>
        public static double GetPipingSize(Element element)
        {
            ConnectorManager manager = GetConnectorManager(element);
            if (manager == null) return 0.0;

            double size = 0.0;

            foreach (Connector connector in manager.Connectors)
            {
                if (connector == null || connector.Domain != Domain.DomainPiping) continue;
                if (connector.ConnectorType == ConnectorType.Logical) continue;

                double diameter = GetPipingConnectorSize(connector);
                if (!(diameter > 0.0)) return 0.0;

                if (!(size > 0.0)) size = diameter;
                else if (Math.Abs(diameter - size) > Math.Max(1e-4, 0.005 * Math.Max(diameter, size))) return 0.0;
            }

            return size;
        }

        /// <summary>
        /// Size of an element's HVAC connectors: the diameter when every connector is round
        /// and of the same size, the width and height when every connector is rectangular
        /// or oval and of the same size. Null when the element has no HVAC connector, a
        /// connector of another shape, or connectors of different sizes (a transition).
        /// </summary>
        public static DuctSize GetDuctSize(Element element)
        {
            ConnectorManager manager = GetConnectorManager(element);
            if (manager == null) return null;

            DuctSize size = null;

            foreach (Connector connector in manager.Connectors)
            {
                if (connector == null || connector.Domain != Domain.DomainHvac) continue;
                if (connector.ConnectorType == ConnectorType.Logical) continue;

                DuctSize current = SizeOf(connector);
                if (current == null) return null;

                if (size == null) size = current;
                else if (!size.IsSameSize(current)) return null;
            }

            return size;
        }

        private static DuctSize SizeOf(Connector connector)
        {
            try
            {
                switch (connector.Shape)
                {
                    case ConnectorProfileType.Round:
                    {
                        double diameter = RevitUnits.ToMeters(connector.Radius * 2.0);
                        return diameter > 0.0 ? DuctSize.Round(diameter) : null;
                    }

                    case ConnectorProfileType.Rectangular:
                    {
                        double width = RevitUnits.ToMeters(connector.Width);
                        double height = RevitUnits.ToMeters(connector.Height);
                        return width > 0.0 && height > 0.0 ? DuctSize.Rectangular(width, height) : null;
                    }

                    case ConnectorProfileType.Oval:
                    {
                        double width = RevitUnits.ToMeters(connector.Width);
                        double height = RevitUnits.ToMeters(connector.Height);
                        return width > 0.0 && height > 0.0 ? DuctSize.Oval(width, height) : null;
                    }

                    default:
                        return null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
