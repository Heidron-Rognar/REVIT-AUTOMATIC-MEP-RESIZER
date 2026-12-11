using System;
using System.IO;
using Autodesk.Revit.UI;
using MepResizer.Revit.Commands;
#if !MEP_RESIZER_NO_ICONS
using System.Windows.Media;
using System.Windows.Media.Imaging;
#endif

namespace MepResizer.Revit
{
    /// <summary>Creates the add-in's ribbon tab.</summary>
    public sealed class App : IExternalApplication
    {
        private const string TabName = "MEP Resizer";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                try
                {
                    application.CreateRibbonTab(TabName);
                }
                catch (Autodesk.Revit.Exceptions.ArgumentException)
                {
                    // The tab already exists (for example after reloading the add-in).
                }

                RibbonPanel panel = application.CreateRibbonPanel(TabName, "Pipe sizing");

                AddButton(panel, "SizePipes", "Size Pipes", typeof(SizePipesCommand).FullName, "SizePipes32.png",
                    "Size the pipes connected to the selected equipment from its flow.");

                AddButton(panel, "RuleSets", "Rule Sets", typeof(RuleSetsCommand).FullName, "RuleSets32.png",
                    "Define the sizing rules: maximum velocity, maximum head loss and more.");

                RibbonPanel ductPanel = application.CreateRibbonPanel(TabName, "Duct sizing");

                AddButton(ductPanel, "SizeDucts", "Size Ducts", typeof(SizeDuctsCommand).FullName, "SizeDucts32.png",
                    "Size the ducts connected to the selected equipment from its air flow.");
            }
            catch (Exception ex)
            {
                TaskDialog.Show(TabName, "The ribbon could not be created.\n\n" + ex);
                return Result.Failed;
            }

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }

        private static void AddButton(RibbonPanel panel, string name, string text, string className, string icon, string tooltip)
        {
            var data = new PushButtonData(name, text, typeof(App).Assembly.Location, className);
            PushButton button = (PushButton)panel.AddItem(data);
            button.ToolTip = tooltip;

#if !MEP_RESIZER_NO_ICONS
            ImageSource image = LoadImage(icon);
            if (image == null) return;

            button.Image = image;
            button.LargeImage = image;
#endif
        }

#if !MEP_RESIZER_NO_ICONS
        private static ImageSource LoadImage(string fileName)
        {
            try
            {
                string folder = Path.GetDirectoryName(typeof(App).Assembly.Location);
                if (string.IsNullOrEmpty(folder)) return null;

                string path = Path.Combine(folder, "Resources", fileName);
                if (!File.Exists(path)) return null;

                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(path, UriKind.Absolute);
                image.EndInit();
                return image;
            }
            catch (Exception)
            {
                return null;
            }
        }
#endif
    }
}
