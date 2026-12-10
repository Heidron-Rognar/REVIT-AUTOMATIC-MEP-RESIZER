using System;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MepResizer.Core.Rules;
using MepResizer.Revit.UI;

namespace MepResizer.Revit.Commands
{
    /// <summary>Opens the editor for the sizing rules and the general options.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class RuleSetsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                string warning;
                ResizerSettings settings = SettingsStore.Load(SettingsStore.DefaultFilePath, out warning);
                if (!string.IsNullOrEmpty(warning)) TaskDialog.Show("MEP Resizer", warning);

                var window = new SettingsWindow(settings, settings.LastRuleSetName);

                IntPtr handle = commandData.Application.MainWindowHandle;
                if (handle != IntPtr.Zero) new WindowInteropHelper(window).Owner = handle;

                return window.ShowDialog() == true ? Result.Succeeded : Result.Cancelled;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("MEP Resizer", "The command failed.\n\n" + ex);
                return Result.Failed;
            }
        }
    }
}
