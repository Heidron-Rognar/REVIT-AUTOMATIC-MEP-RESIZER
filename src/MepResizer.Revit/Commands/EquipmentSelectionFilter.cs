using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;

namespace MepResizer.Revit.Commands
{
    /// <summary>
    /// Only lets the user pick family instances that have a connector of the discipline:
    /// piping connectors for pipe sizing, HVAC connectors for duct sizing.
    /// </summary>
    public sealed class EquipmentSelectionFilter : ISelectionFilter
    {
        private readonly Domain _domain;

        public EquipmentSelectionFilter()
            : this(Domain.DomainPiping)
        {
        }

        public EquipmentSelectionFilter(Domain domain)
        {
            _domain = domain;
        }

        /// <summary>What the user is asked to pick.</summary>
        public string Prompt { get; set; } = "Select the equipment whose flow drives the sizing";

        public bool AllowElement(Element elem)
        {
            return ElementHelper.IsEquipment(elem, _domain);
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            return true;
        }
    }
}
