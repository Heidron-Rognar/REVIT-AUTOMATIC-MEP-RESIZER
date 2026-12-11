using Autodesk.Revit.Attributes;
using MepResizer.Core.Network;

namespace MepResizer.Revit.Commands
{
    /// <summary>
    /// Sizes the pipes connected to the selected equipment from the equipment's flow.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class SizePipesCommand : SizeEquipmentCommand
    {
        protected override MepDomain Discipline
        {
            get { return MepDomain.Piping; }
        }

        protected override string Prompt
        {
            get { return "Select the equipment whose flow drives the pipe sizing"; }
        }
    }
}
