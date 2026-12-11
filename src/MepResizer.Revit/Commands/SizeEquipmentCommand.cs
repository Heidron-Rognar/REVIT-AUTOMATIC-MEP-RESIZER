using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MepResizer.Core.Network;
using MepResizer.Core.Rules;
using MepResizer.Revit.UI;

namespace MepResizer.Revit.Commands
{
    /// <summary>
    /// Shared by the pipe and the duct sizing commands: picks the equipment, reads its
    /// design flow and opens the sizing dialog for the pipework or ductwork connected to it.
    /// </summary>
    public abstract class SizeEquipmentCommand : IExternalCommand
    {
        /// <summary>Whether the command sizes pipes or ducts.</summary>
        protected abstract MepDomain Discipline { get; }

        /// <summary>What the user is asked to pick.</summary>
        protected abstract string Prompt { get; }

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

        private Result Run(ExternalCommandData commandData, ref string message)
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

            var filter = new EquipmentSelectionFilter(
                Discipline == MepDomain.Hvac ? Domain.DomainHvac : Domain.DomainPiping)
            {
                Prompt = Prompt
            };

            List<Element> equipment = SelectEquipment(uidoc, doc, filter);
            if (equipment.Count == 0) return Result.Cancelled;

            var service = new ResizerService(doc, settings, Discipline);
            var items = new List<EquipmentItem>();
            foreach (Element element in equipment) items.Add(service.Describe(element));

            var window = new MainWindow(commandData.Application, service, settings, items, warning);
            window.ShowDialog();

            return window.Applied ? Result.Succeeded : Result.Cancelled;
        }

        private static List<Element> SelectEquipment(UIDocument uidoc, Document doc, EquipmentSelectionFilter filter)
        {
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

            IList<Reference> references = uidoc.Selection.PickObjects(ObjectType.Element, filter, filter.Prompt);

            foreach (Reference reference in references)
            {
                Element element = doc.GetElement(reference.ElementId);
                if (element != null) selected.Add(element);
            }

            return selected;
        }
    }
}
