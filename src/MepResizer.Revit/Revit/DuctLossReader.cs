using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using MepResizer.Core.Hydraulics;

namespace MepResizer.Revit
{
    /// <summary>
    /// Reads the pressure-loss data a duct fitting, damper or air terminal family defines on
    /// its connectors: the loss method and the loss coefficient.
    /// </summary>
    internal static class DuctLossReader
    {
        private const string FamilyLabel = "family";

        /// <summary>Loss data of an item as it is in the model; null when it has none.</summary>
        public static FittingLossData Read(FamilyInstance instance)
        {
            if (instance == null || instance.MEPModel == null) return null;

            ConnectorManager manager = instance.MEPModel.ConnectorManager;
            if (manager == null) return null;

            bool specificLoss = false;

            foreach (Connector connector in manager.Connectors)
            {
                if (connector == null || connector.Domain != Domain.DomainHvac) continue;
                if (connector.ConnectorType == ConnectorType.Logical) continue;

                DuctLossMethodType method;
                try
                {
                    method = connector.AssignedDuctLossMethod;
                }
                catch (Exception)
                {
                    continue;
                }

                if (method == DuctLossMethodType.Coefficient)
                {
                    double k;
                    if (TryAssignedK(connector, out k) && k > 0.0)
                        return FittingLossData.FromCoefficient(k, FamilyLabel);
                }
                else if (method == DuctLossMethodType.SpecificLoss)
                {
                    specificLoss = true;
                }
            }

            // A specific loss cannot be evaluated here; a typical value is used instead and
            // the run is marked.
            if (specificLoss) return new FittingLossData { Method = FittingLossMethod.SpecificLoss };

            return null;
        }

        private static bool TryAssignedK(Connector connector, out double k)
        {
            k = 0.0;
            try
            {
                double value = connector.AssignedLossCoefficient;
                if (double.IsNaN(value) || double.IsInfinity(value)) return false;
                k = value;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
