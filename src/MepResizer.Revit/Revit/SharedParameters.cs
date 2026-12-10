using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit
{
    /// <summary>
    /// Creates the shared parameters that record the sizing results on every pipe and
    /// writes the values.
    ///
    /// Design Flow, Velocity and Head Loss are instance parameters bound to the Pipes and
    /// Flex Pipes categories. The definitions live in the project's shared parameter file
    /// when one is set; otherwise the add-in keeps its own file next to its settings.
    /// </summary>
    internal static class SharedParameters
    {
        public const string DesignFlowName = "Design Flow";
        public const string VelocityName = "Velocity";
        public const string HeadLossName = "Head Loss";

        // Fixed identifiers so that the same parameters are reused in every model.
        public static readonly Guid DesignFlowGuid = new Guid("3f1c9a2e-5b7d-4e61-9c48-2a6d0f8b7e31");
        public static readonly Guid VelocityGuid = new Guid("6a4e2d19-8c3b-4f72-a5d6-1b9e7c4f0a52");
        public static readonly Guid HeadLossGuid = new Guid("9d2b7f46-1e58-4a3c-8b60-5c7a2e9d4f83");

        public const string FileName = "MepResizerSharedParameters.txt";

        /// <summary>Shared parameter file used when the project has none.</summary>
        public static string DefaultFilePath
        {
            get
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MepResizer");
                return Path.Combine(folder, FileName);
            }
        }

        /// <summary>
        /// Makes sure the three shared parameters exist and are bound to the Pipes category.
        /// Must be called inside a transaction.
        /// </summary>
        public static bool EnsureBound(Document doc, Application app, string groupName, out string error)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (app == null) throw new ArgumentNullException(nameof(app));

            error = null;
            if (string.IsNullOrWhiteSpace(groupName)) groupName = "MEP Resizer";
            groupName = groupName.Trim();

            string previousFile = app.SharedParametersFilename;
            bool changedFile = false;

            try
            {
                if (string.IsNullOrEmpty(previousFile) || !File.Exists(previousFile))
                {
                    string path = DefaultFilePath;
                    if (!File.Exists(path)) CreateFile(path, groupName);
                    app.SharedParametersFilename = path;
                    changedFile = true;
                }

                DefinitionFile file = app.OpenSharedParameterFile();
                if (file == null)
                {
                    error = "The shared parameter file could not be opened.";
                    return false;
                }

                DefinitionGroup group = file.Groups.get_Item(groupName);
                if (group == null) group = file.Groups.Create(groupName);
                if (group == null)
                {
                    error = "The shared parameter group \"" + groupName + "\" could not be created.";
                    return false;
                }

                var categories = new List<Category>();
                Category pipes = doc.Settings.Categories.get_Item(BuiltInCategory.OST_PipeCurves);
                if (pipes == null)
                {
                    error = "The Pipes category was not found.";
                    return false;
                }

                categories.Add(pipes);

                // Flexible pipes are never resized, but they are part of the run and carry
                // the recorded values too.
                Category flexPipes = doc.Settings.Categories.get_Item(BuiltInCategory.OST_FlexPipeCurves);
                if (flexPipes != null) categories.Add(flexPipes);

                EnsureDefinition(doc, group, DesignFlowName, DesignFlowGuid, SpecTypeId.Flow,
                    "Design flow the pipe was sized for.", categories);
                EnsureDefinition(doc, group, VelocityName, VelocityGuid, SpecTypeId.PipingVelocity,
                    "Mean flow velocity in the pipe.", categories);
                EnsureDefinition(doc, group, HeadLossName, HeadLossGuid, SpecTypeId.PipingPressure,
                    "Pressure drop along the pipe.", categories);

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                if (changedFile)
                {
                    try
                    {
                        app.SharedParametersFilename = previousFile;
                    }
                    catch (Exception)
                    {
                        // Leaving our file selected is harmless.
                    }
                }
            }
        }

        /// <summary>
        /// Writes the design flow, velocity and head loss of one pipe. Pipes that were not
        /// sized report the values of their current size. Returns false when a value could
        /// not be written.
        /// </summary>
        public static bool Write(Element pipe, PipeSizingResult result)
        {
            if (pipe == null || result == null) return false;

            double velocity = result.HasNewSize ? result.Velocity : result.CurrentVelocity;
            double headLoss = result.HasNewSize ? result.HeadLossPa : result.CurrentHeadLossPa;

            bool flowWritten = Set(pipe, DesignFlowGuid, RevitUnits.FlowToInternal(result.FlowM3s));
            bool velocityWritten = Set(pipe, VelocityGuid, RevitUnits.VelocityToInternal(velocity));
            bool headLossWritten = Set(pipe, HeadLossGuid, RevitUnits.PressureToInternal(headLoss));

            return flowWritten && velocityWritten && headLossWritten;
        }

        private static bool Set(Element element, Guid guid, double value)
        {
            Parameter parameter = element.get_Parameter(guid);
            if (parameter == null || parameter.IsReadOnly) return false;
            if (double.IsNaN(value) || double.IsInfinity(value)) return false;
            return parameter.Set(value);
        }

        private static void EnsureDefinition(
            Document doc,
            DefinitionGroup group,
            string name,
            Guid guid,
            ForgeTypeId dataType,
            string description,
            IList<Category> categories)
        {
            Definition definition = group.Definitions.get_Item(name);
            if (definition == null)
            {
                var options = new ExternalDefinitionCreationOptions(name, dataType)
                {
                    GUID = guid,
                    Description = description,
                    Visible = true
                };

                definition = group.Definitions.Create(options);
            }

            if (definition == null)
                throw new InvalidOperationException("The shared parameter \"" + name + "\" could not be created.");

            BindingMap bindings = doc.ParameterBindings;

            if (!bindings.Contains(definition))
            {
                using (var set = new CategorySet())
                {
                    foreach (Category category in categories) set.Insert(category);

                    var binding = new InstanceBinding(set);
                    if (!bindings.Insert(definition, binding, GroupTypeId.Mechanical))
                        throw new InvalidOperationException(
                            "The shared parameter \"" + name + "\" could not be bound to the Pipes category.");
                }

                return;
            }

            // Already bound: add the pipe categories when they are missing, and leave the rest alone.
            var existing = bindings.get_Item(definition) as InstanceBinding;
            if (existing == null) return;

            CategorySet existingCategories = existing.Categories;
            if (existingCategories == null) return;

            bool changed = false;
            foreach (Category category in categories)
            {
                if (existingCategories.Contains(category)) continue;
                existingCategories.Insert(category);
                changed = true;
            }

            if (changed) bindings.ReInsert(definition, existing);
        }

        private static void CreateFile(string path, string groupName)
        {
            string folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                Directory.CreateDirectory(folder);

            var text = new StringBuilder();
            text.AppendLine("# This is a Revit shared parameter file.");
            text.AppendLine("# Do not edit manually.");
            text.AppendLine("*META\tVERSION\tMINVERSION");
            text.AppendLine("META\t2\t1");
            text.AppendLine("*GROUP\tID\tNAME");
            text.AppendLine("GROUP\t1\t" + groupName);
            text.AppendLine("*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE");

            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }
    }
}
