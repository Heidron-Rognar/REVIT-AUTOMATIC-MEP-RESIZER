using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MepResizer.Core.Rules;
using MepResizer.Revit.UI;

namespace MepResizer.Revit.Commands
{
    /// <summary>
    /// Sizes the pipes connected to the selected equipment from the equipment's flow.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class SizePipesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                return Run(commandData, ref message);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("MEP Resizer", "The command failed.\n\n" + ex);
                return Result.Failed;
            }
        }

        private static Result Run(ExternalCommandData commandData, ref string message)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            if (uidoc == null)
            {
                message = "Open a project before running this command.";
                return Result.Failed;
            }

            Document doc = uidoc.Document;
            if (doc.IsFamilyDocument)
            {
                message = "Run this command in a project, not in a family.";
                return Result.Failed;
            }

            string warning;
            ResizerSettings settings = SettingsStore.Load(SettingsStore.DefaultFilePath, out warning);

            List<Element> equipment = SelectEquipment(uidoc, doc);
            if (equipment.Count == 0) return Result.Cancelled;

            var service = new ResizerService(doc, settings);
            var items = new List<EquipmentItem>();
            foreach (Element element in equipment) items.Add(service.Describe(element));

            var window = new MainWindow(commandData.Application, service, settings, items, warning);
            window.ShowDialog();

            return window.Applied ? Result.Succeeded : Result.Cancelled;
        }

        private static List<Element> SelectEquipment(UIDocument uidoc, Document doc)
        {
            var filter = new EquipmentSelectionFilter();
            var selected = new List<Element>();

            // Use the current selection when it already contains equipment.
            ICollection<ElementId> ids = uidoc.Selection.GetElementIds();
            if (ids != null)
            {
                foreach (ElementId id in ids)
                {
                    Element element = doc.GetElement(id);
                    if (element != null && filter.AllowElement(element)) selected.Add(element);
                }

                if (selected.Count > 0) return selected;
            }

            IList<Reference> references = uidoc.Selection.PickObjects(
                ObjectType.Element,
                filter,
                "Select the equipment whose flow drives the pipe sizing");

            foreach (Reference reference in references)
            {
                Element element = doc.GetElement(reference.ElementId);
                if (element != null) selected.Add(element);
            }

            return selected;
        }
    }
}
