using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using MepResizer.Core.Network;
using MepResizer.Core.Sizing;

namespace MepResizer.Revit
{
    /// <summary>
    /// Creates the shared parameters that record the sizing results on every pipe and duct
    /// and writes the values.
    ///
    /// Design Flow, Velocity and Head Loss are instance parameters bound to the Pipes and
    /// Flex Pipes categories; Design Air Flow, Air Velocity and Air Pressure Loss are bound
    /// to the Ducts and Flex Ducts categories. The add-in always uses its own shared
    /// parameter file next to its settings, so an invalid or locked project shared
    /// parameter file cannot stop the sizing results from being applied.
    /// </summary>
    internal static class SharedParameters
    {
        public const string DesignFlowName = "Design Flow";
        public const string VelocityName = "Velocity";
        public const string HeadLossName = "Head Loss";

        public const string DesignAirFlowName = "Design Air Flow";
        public const string AirVelocityName = "Air Velocity";
        public const string AirPressureLossName = "Air Pressure Loss";

        // Fixed identifiers so that the same parameters are reused in every model.
        public static readonly Guid DesignFlowGuid = new Guid("3f1c9a2e-5b7d-4e61-9c48-2a6d0f8b7e31");
        public static readonly Guid VelocityGuid = new Guid("6a4e2d19-8c3b-4f72-a5d6-1b9e7c4f0a52");
        public static readonly Guid HeadLossGuid = new Guid("9d2b7f46-1e58-4a3c-8b60-5c7a2e9d4f83");

        public static readonly Guid DesignAirFlowGuid = new Guid("0d0a1f0c-2f60-4afe-a903-cc98c2735baf");
        public static readonly Guid AirVelocityGuid = new Guid("c741381b-919b-4681-bfa9-2fcce98e22ed");
        public static readonly Guid AirPressureLossGuid = new Guid("4ad9e8a9-b498-4838-80de-466463798864");

        public const string FileName = "MepResizerSharedParameters.txt";

        private static readonly HashSet<Guid> OwnParameterGuids = new HashSet<Guid>(
            new[]
            {
                DesignFlowGuid, VelocityGuid, HeadLossGuid,
                DesignAirFlowGuid, AirVelocityGuid, AirPressureLossGuid
            });

        /// <summary>Shared parameter file owned by the add-in.</summary>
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
        /// Makes sure the three shared parameters of the discipline exist and are bound to
        /// the pipe or duct categories. Must be called inside a transaction.
        /// </summary>
        public static bool EnsureBound(Document doc, Application app, string groupName, MepDomain domain, out string error)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (app == null) throw new ArgumentNullException(nameof(app));

            error = null;
            groupName = CleanGroupName(groupName);

            string previousFile = app.SharedParametersFilename;
            string ownFile = null;
            bool temporaryFile = false;

            try
            {
                // Never depend on the model's shared parameter file: a corrupt file, a
                // network path or an invalid datatype in it makes Revit throw
                // "Error in readParamDatabase" before any parameter can be written.
                ownFile = PrepareFile(groupName, out error, out temporaryFile);
                if (ownFile == null) return false;

                app.SharedParametersFilename = ownFile;
                DefinitionFile file = app.OpenSharedParameterFile();
                if (file == null)
                {
                    error = "The add-in's shared parameter file could not be opened.";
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
                Category main;
                Category flexible;

                if (domain == MepDomain.Hvac)
                {
                    main = doc.Settings.Categories.get_Item(BuiltInCategory.OST_DuctCurves);
                    if (main == null)
                    {
                        error = "The Ducts category was not found.";
                        return false;
                    }

                    flexible = doc.Settings.Categories.get_Item(BuiltInCategory.OST_FlexDuctCurves);
                }
                else
                {
                    main = doc.Settings.Categories.get_Item(BuiltInCategory.OST_PipeCurves);
                    if (main == null)
                    {
                        error = "The Pipes category was not found.";
                        return false;
                    }

                    flexible = doc.Settings.Categories.get_Item(BuiltInCategory.OST_FlexPipeCurves);
                }

                categories.Add(main);

                // Flexible pipes and ducts are never resized, but they are part of the run
                // and carry the recorded values too.
                if (flexible != null) categories.Add(flexible);

                if (domain == MepDomain.Hvac)
                {
                    EnsureDefinition(doc, group, DesignAirFlowName, DesignAirFlowGuid, SpecTypeId.AirFlow,
                        "Design air flow the duct was sized for.", categories);
                    EnsureDefinition(doc, group, AirVelocityName, AirVelocityGuid, SpecTypeId.HvacVelocity,
                        "Mean air velocity in the duct.", categories);
                    EnsureDefinition(doc, group, AirPressureLossName, AirPressureLossGuid, SpecTypeId.HvacPressure,
                        "Pressure drop along the duct.", categories);
                }
                else
                {
                    EnsureDefinition(doc, group, DesignFlowName, DesignFlowGuid, SpecTypeId.Flow,
                        "Design flow the pipe was sized for.", categories);
                    EnsureDefinition(doc, group, VelocityName, VelocityGuid, SpecTypeId.PipingVelocity,
                        "Mean flow velocity in the pipe.", categories);
                    EnsureDefinition(doc, group, HeadLossName, HeadLossGuid, SpecTypeId.PipingPressure,
                        "Pressure drop along the pipe.", categories);
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                try
                {
                    app.SharedParametersFilename = previousFile ?? string.Empty;
                }
                catch (Exception)
                {
                    // Restoring the user's setting is best-effort; our file is valid.
                }

                if (temporaryFile && ownFile != null)
                {
                    try
                    {
                        File.Delete(ownFile);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        /// <summary>
        /// Writes the design flow, velocity and pressure loss of one pipe or duct. Elements
        /// that were not sized report the values of their current size. Returns false when a
        /// value could not be written.
        /// </summary>
        public static bool Write(Element element, PipeSizingResult result, MepDomain domain)
        {
            if (element == null || result == null) return false;

            double velocity = result.HasNewSize ? result.Velocity : result.CurrentVelocity;
            double headLoss = result.HasNewSize ? result.HeadLossPa : result.CurrentHeadLossPa;

            bool duct = domain == MepDomain.Hvac;

            bool flowWritten = Set(element, duct ? DesignAirFlowGuid : DesignFlowGuid,
                RevitUnits.FlowToInternal(result.FlowM3s));
            bool velocityWritten = Set(element, duct ? AirVelocityGuid : VelocityGuid,
                RevitUnits.VelocityToInternal(velocity));
            bool headLossWritten = Set(element, duct ? AirPressureLossGuid : HeadLossGuid,
                RevitUnits.PressureToInternal(headLoss));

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
                            "The shared parameter \"" + name + "\" could not be bound to its categories.");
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

        /// <summary>
        /// Returns a valid shared parameter file owned by the add-in. A UTF-8 or malformed
        /// file left by an older version is rewritten; if the usual location cannot be
        /// written, a temporary file is used instead.
        /// </summary>
        private static string PrepareFile(string groupName, out string error, out bool temporaryFile)
        {
            error = null;
            temporaryFile = false;

            string path = DefaultFilePath;
            try
            {
                if (!IsUsableSharedParameterFile(path, groupName))
                {
                    if (File.Exists(path))
                    {
                        try
                        {
                            File.Copy(path, path + ".bak", true);
                        }
                        catch (Exception)
                        {
                        }
                    }

                    CreateFile(path, groupName);
                }

                return path;
            }
            catch (Exception ex)
            {
                try
                {
                    string fallback = Path.Combine(
                        Path.GetTempPath(),
                        "MepResizer-" + Guid.NewGuid().ToString("N") + ".txt");
                    CreateFile(fallback, groupName);
                    temporaryFile = true;
                    return fallback;
                }
                catch (Exception inner)
                {
                    error = "The shared parameter file could not be prepared: " + ex.Message +
                            " " + inner.Message;
                    return null;
                }
            }
        }

        private static bool IsUsableSharedParameterFile(string path, string groupName)
        {
            try
            {
                if (!File.Exists(path)) return false;

                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length < 2 || bytes[0] != 0xFF || bytes[1] != 0xFE) return false;

                // Revit's shared parameter database is tab-delimited UTF-16 LE. A UTF-8
                // file from an earlier version can make OpenSharedParameterFile throw
                // "Error in readParamDatabase".
                string text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
                string[] lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (text.IndexOf("*META\tVERSION\tMINVERSION", StringComparison.Ordinal) < 0 ||
                    text.IndexOf("*PARAM\tGUID\tNAME\tDATATYPE", StringComparison.Ordinal) < 0 ||
                    text.IndexOf("\tHIDEWHENNOVALUE", StringComparison.Ordinal) < 0)
                {
                    return false;
                }

                // A changed group name would otherwise create a second set of definitions
                // with the same GUIDs in the same file.
                bool groupFound = false;
                foreach (string line in lines)
                {
                    if (line.StartsWith("GROUP\t", StringComparison.Ordinal) &&
                        line.EndsWith("\t" + groupName, StringComparison.Ordinal))
                    {
                        groupFound = true;
                    }
                }
                if (!groupFound) return false;

                // Only the add-in's own definitions belong in this file. A malformed or
                // foreign PARAM row can make Revit reject the whole database.
                foreach (string line in lines)
                {
                    if (!line.StartsWith("PARAM\t", StringComparison.Ordinal)) continue;

                    string[] fields = line.Split('\t');
                    Guid guid;
                    if (fields.Length < 9 || !Guid.TryParse(fields[1], out guid) ||
                        !OwnParameterGuids.Contains(guid))
                    {
                        return false;
                    }
                }

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string CleanGroupName(string groupName)
        {
            if (string.IsNullOrWhiteSpace(groupName)) return "MEP Resizer";

            string clean = groupName.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            return clean.Length == 0 ? "MEP Resizer" : clean;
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
            text.AppendLine("GROUP\t1\t" + CleanGroupName(groupName));
            text.AppendLine("*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE");

            // Encoding.Unicode writes the UTF-16 LE BOM that Revit expects.
            File.WriteAllText(path, text.ToString(), Encoding.Unicode);
        }
    }
}
