using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;

namespace MepResizer.Revit.Commands
{
    /// <summary>Only lets the user pick family instances that have piping connectors.</summary>
    public sealed class EquipmentSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem)
        {
            return ElementHelper.IsPipingEquipment(elem);
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            return true;
        }
    }
}
