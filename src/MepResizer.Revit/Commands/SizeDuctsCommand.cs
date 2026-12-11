using Autodesk.Revit.Attributes;
using MepResizer.Core.Network;

namespace MepResizer.Revit.Commands
{
    /// <summary>
    /// Sizes the ducts connected to the selected equipment from the equipment's air flow.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class SizeDuctsCommand : SizeEquipmentCommand
    {
        protected override MepDomain Discipline
        {
            get { return MepDomain.Hvac; }
        }

        protected override string Prompt
        {
            get { return "Select the equipment whose flow drives the duct sizing"; }
        }
    }
}
