using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using MepResizer.Core.Hydraulics;

namespace MepResizer.Revit
{
    /// <summary>
    /// Reads the pressure-loss data a fitting or valve family defines: the loss method and
    /// the K or Cv coefficient. The values are taken from the item's connectors when they
    /// expose them, otherwise from the built-in loss parameters of the instance and its
    /// type.
    /// </summary>
    internal static class FittingLossReader
    {
        private const string FamilyLabel = "family";

        /// <summary>Loss data of an item as it is in the model.</summary>
        public static FittingLossData Read(FamilyInstance instance, Element type, bool accessory)
        {
            FittingLossMethod unsupported = FittingLossMethod.None;
            FittingLossMethod method = FittingLossMethod.None;

            ConnectorManager manager = instance != null && instance.MEPModel != null
                ? instance.MEPModel.ConnectorManager
                : null;

            if (manager != null)
            {
                foreach (Connector connector in manager.Connectors)
                {
                    if (connector == null || connector.Domain != Domain.DomainPiping) continue;
                    if (connector.ConnectorType == ConnectorType.Logical) continue;

                    PipeLossMethodType connectorMethod;
                    try
                    {
                        connectorMethod = connector.AssignedPipeLossMethod;
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (connectorMethod == PipeLossMethodType.Coefficient)
                    {
                        double k;
                        if (TryAssignedK(connector, out k) && k > 0.0)
                            return FittingLossData.FromCoefficient(k, FamilyLabel);
                    }
                    else if (connectorMethod == PipeLossMethodType.Table)
                    {
                        unsupported = FittingLossMethod.Table;
                    }
                    else if (connectorMethod == PipeLossMethodType.SpecificLoss)
                    {
                        unsupported = FittingLossMethod.SpecificLoss;
                    }
                }
            }

            if (unsupported == FittingLossMethod.None)
            {
                int methodValue = ReadInteger(instance, BuiltInParameter.RBS_PIPE_FITTING_LOSS_METHOD_PARAM);
                if (methodValue == 0) methodValue = ReadInteger(type, BuiltInParameter.RBS_PIPE_TYPE_FITTING_LOSS_METHOD_PARAM);

                if (methodValue == (int)PipeLossMethodType.Coefficient) method = FittingLossMethod.Coefficient;
                else if (methodValue == (int)PipeLossMethodType.Table) method = FittingLossMethod.Table;
                else if (methodValue == (int)PipeLossMethodType.SpecificLoss) method = FittingLossMethod.SpecificLoss;
            }
            else
            {
                method = unsupported;
            }

            // A table or a specific loss cannot be evaluated here.
            if (method == FittingLossMethod.Table || method == FittingLossMethod.SpecificLoss)
                return new FittingLossData { Method = method };

            double kParameter = ReadDouble(instance, BuiltInParameter.RBS_PIPE_FITTING_LOSS_KFACTOR_PARAM);
            if (!(kParameter > 0.0)) kParameter = ReadDouble(type, BuiltInParameter.RBS_PIPE_TYPE_FITTING_LOSS_KFACTOR_PARAM);

            if (method == FittingLossMethod.Coefficient)
                return kParameter > 0.0 ? FittingLossData.FromCoefficient(kParameter, FamilyLabel) : null;

            double cv = ReadDouble(instance, BuiltInParameter.RBS_PIPE_VALVE_LOSS_CVFACTOR_PARAM);
            if (!(cv > 0.0)) cv = ReadDouble(type, BuiltInParameter.RBS_PIPE_TYPE_VALVE_LOSS_CVFACTOR_PARAM);

            // Valves are normally sized by their Cv; fittings by their K.
            if (accessory && cv > 0.0) return FittingLossData.FromCv(cv, FamilyLabel);
            if (kParameter > 0.0) return FittingLossData.FromCoefficient(kParameter, FamilyLabel);
            if (cv > 0.0) return FittingLossData.FromCv(cv, FamilyLabel);

            return null;
        }

        /// <summary>Loss data defined on a type, for the type an item will switch to.</summary>
        public static FittingLossData ReadType(ElementType type, bool accessory)
        {
            return Read(null, type, accessory);
        }

        private static bool TryAssignedK(Connector connector, out double k)
        {
            k = 0.0;
            try
            {
                double value = connector.AssignedKCoefficient;
                if (double.IsNaN(value) || double.IsInfinity(value)) return false;
                k = value;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static double ReadDouble(Element element, BuiltInParameter parameter)
        {
            if (element == null) return 0.0;

            try
            {
                Parameter value = element.get_Parameter(parameter);
                if (value == null || !value.HasValue || value.StorageType != StorageType.Double) return 0.0;

                double number = value.AsDouble();
                return double.IsNaN(number) || double.IsInfinity(number) ? 0.0 : number;
            }
            catch (Exception)
            {
                return 0.0;
            }
        }

        private static int ReadInteger(Element element, BuiltInParameter parameter)
        {
            if (element == null) return 0;

            try
            {
                Parameter value = element.get_Parameter(parameter);
                if (value == null || !value.HasValue || value.StorageType != StorageType.Integer) return 0;
                return value.AsInteger();
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }
}
