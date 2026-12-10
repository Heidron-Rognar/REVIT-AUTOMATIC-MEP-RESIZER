using System;
using System.Collections.Generic;
using System.IO;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Rules;

namespace MepResizer.Core.Tests
{
    public sealed class SettingsTests : IDisposable
    {
        private readonly List<string> _files = new List<string>();

        private string TempFile()
        {
            string path = Path.Combine(Path.GetTempPath(), "MepResizerTests", Guid.NewGuid().ToString("N") + ".xml");
            _files.Add(path);
            return path;
        }

        public void Dispose()
        {
            foreach (string path in _files)
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                }
                catch (IOException)
                {
                    // A leftover temp file is harmless.
                }
            }

            try
            {
                string folder = Path.Combine(Path.GetTempPath(), "MepResizerTests");
                if (Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length == 0) Directory.Delete(folder);
            }
            catch (IOException)
            {
            }
        }

        private static void AssertSame(RuleSet expected, RuleSet actual)
        {
            Assert.Equal(expected.Name, actual.Name);
            Assert.Equal(expected.MaxVelocity, actual.MaxVelocity, 1e-12, "MaxVelocity");
            Assert.Same(expected.MinVelocity.HasValue, actual.MinVelocity.HasValue, "MinVelocity presence");
            if (expected.MinVelocity.HasValue) Assert.Equal(expected.MinVelocity.Value, actual.MinVelocity.Value, 1e-12, "MinVelocity");
            Assert.Same(expected.MaxGradientPaPerM.HasValue, actual.MaxGradientPaPerM.HasValue, "MaxGradientPaPerM presence");
            if (expected.MaxGradientPaPerM.HasValue) Assert.Equal(expected.MaxGradientPaPerM.Value, actual.MaxGradientPaPerM.Value, 1e-12, "MaxGradientPaPerM");
            Assert.Same(expected.MaxTotalHeadLossPa.HasValue, actual.MaxTotalHeadLossPa.HasValue, "MaxTotalHeadLossPa presence");
            if (expected.MaxTotalHeadLossPa.HasValue) Assert.Equal(expected.MaxTotalHeadLossPa.Value, actual.MaxTotalHeadLossPa.Value, 1e-12, "MaxTotalHeadLossPa");
            Assert.Equal(expected.FittingAllowancePercent, actual.FittingAllowancePercent, 1e-12);
            Assert.Same(expected.KeepCompliantSizes, actual.KeepCompliantSizes);
            Assert.Equal(expected.Loops.ToString(), actual.Loops.ToString());
            Assert.Same(expected.UseWater, actual.UseWater);
            Assert.Equal(expected.WaterTemperatureC, actual.WaterTemperatureC, 1e-12);
            Assert.Equal(expected.CustomDensityKgPerM3, actual.CustomDensityKgPerM3, 1e-12);
            Assert.Equal(expected.CustomKinematicViscosityM2PerS, actual.CustomKinematicViscosityM2PerS, 1e-12);
            Assert.Equal(expected.FrictionModel.ToString(), actual.FrictionModel.ToString());
            Assert.Equal(expected.HazenWilliamsC, actual.HazenWilliamsC, 1e-12);
            Assert.Equal(expected.RoughnessMm, actual.RoughnessMm, 1e-12);
            Assert.Equal(expected.SystemFilter, actual.SystemFilter);
            Assert.Equal(expected.PipeTypeFilter, actual.PipeTypeFilter);
            Assert.Same(expected.UseFallbackSizeTable, actual.UseFallbackSizeTable);
            Assert.Same(expected.UseTypicalFittingLosses, actual.UseTypicalFittingLosses);
        }

        [Test]
        public void TypicalFittingLossesCanBeTurnedOffInTheFile()
        {
            string path = TempFile();
            ResizerSettings original = ResizerSettings.CreateDefault();
            original.RuleSets[0].UseTypicalFittingLosses = false;
            SettingsStore.Save(path, original);

            string warning;
            ResizerSettings loaded = SettingsStore.Load(path, out warning);

            Assert.Null(warning);
            Assert.False(loaded.RuleSets[0].UseTypicalFittingLosses);
            Assert.True(loaded.RuleSets[1].UseTypicalFittingLosses);
        }

        [Test]
        public void DefaultSettingsRoundTrip()
        {
            string path = TempFile();
            ResizerSettings original = ResizerSettings.CreateDefault();
            SettingsStore.Save(path, original);

            string warning;
            ResizerSettings loaded = SettingsStore.Load(path, out warning);

            Assert.Null(warning);
            Assert.Equal(original.UnitSystem.ToString(), loaded.UnitSystem.ToString());
            Assert.Equal(original.FlowUnit.ToString(), loaded.FlowUnit.ToString());
            Assert.Equal(original.FlowParameterName, loaded.FlowParameterName);
            Assert.Equal(original.Traversal.ToString(), loaded.Traversal.ToString());
            Assert.Same(original.WriteSharedParameters, loaded.WriteSharedParameters);
            Assert.Equal(original.SharedParameterGroup, loaded.SharedParameterGroup);
            Assert.Equal(original.LastRuleSetName, loaded.LastRuleSetName);
            Assert.Equal(original.Version, loaded.Version);
            Assert.Equal(original.RuleSets.Count, loaded.RuleSets.Count);

            for (int i = 0; i < original.RuleSets.Count; i++)
                AssertSame(original.RuleSets[i], loaded.RuleSets[i]);
        }

        [Test]
        public void CustomSettingsRoundTrip()
        {
            string path = TempFile();
            var original = new ResizerSettings
            {
                UnitSystem = UnitSystem.Imperial,
                FlowUnit = FlowUnit.UsGallonsPerMinute,
                FlowParameterName = "Design Flow",
                Traversal = TraversalMode.DirectlyConnected,
                WriteSharedParameters = false,
                SharedParameterGroup = "Pipe Sizing",
                LastRuleSetName = "Glycol"
            };

            original.RuleSets.Add(new RuleSet
            {
                Name = "Glycol",
                MaxVelocity = 1.85,
                MinVelocity = 0.6,
                MaxGradientPaPerM = null,
                MaxTotalHeadLossPa = 15000.0,
                FittingAllowancePercent = 35.0,
                KeepCompliantSizes = false,
                Loops = LoopPolicy.Skip,
                UseWater = false,
                CustomDensityKgPerM3 = 1040.0,
                CustomKinematicViscosityM2PerS = 3.2e-6,
                FrictionModel = FrictionModelKind.DarcyWeisbach,
                HazenWilliamsC = 100.0,
                RoughnessMm = 0.02,
                SystemFilter = "Glycol",
                PipeTypeFilter = "Steel",
                UseFallbackSizeTable = false
            });

            original.RuleSets.Add(new RuleSet
            {
                Name = "No optional limits",
                MinVelocity = null,
                MaxGradientPaPerM = 500.0,
                MaxTotalHeadLossPa = null
            });

            SettingsStore.Save(path, original);
            string warning;
            ResizerSettings loaded = SettingsStore.Load(path, out warning);

            Assert.Null(warning);
            Assert.Equal("Imperial", loaded.UnitSystem.ToString());
            Assert.Equal("UsGallonsPerMinute", loaded.FlowUnit.ToString());
            Assert.Equal("Design Flow", loaded.FlowParameterName);
            Assert.Equal("DirectlyConnected", loaded.Traversal.ToString());
            Assert.False(loaded.WriteSharedParameters);
            Assert.Equal("Pipe Sizing", loaded.SharedParameterGroup);
            Assert.Equal("Glycol", loaded.LastRuleSetName);
            Assert.Equal(2, loaded.RuleSets.Count);
            AssertSame(original.RuleSets[0], loaded.RuleSets[0]);
            AssertSame(original.RuleSets[1], loaded.RuleSets[1]);
            Assert.False(loaded.RuleSets[0].MaxGradientPaPerM.HasValue, "An absent limit must stay absent.");
            Assert.False(loaded.RuleSets[1].MaxTotalHeadLossPa.HasValue, "An absent limit must stay absent.");
        }

        [Test]
        public void SavedFileIsReadableXml()
        {
            string path = TempFile();
            SettingsStore.Save(path, ResizerSettings.CreateDefault());
            string text = File.ReadAllText(path);

            Assert.Contains(text, "<MepResizerSettings");
            Assert.Contains(text, "<RuleSets>");
            Assert.Contains(text, "name=\"Chilled water\"");
            Assert.Contains(text, "maxVelocity=\"2.4\"");
        }

        [Test]
        public void MissingFileGivesDefaultsWithoutWarning()
        {
            string path = Path.Combine(Path.GetTempPath(), "MepResizerTests", Guid.NewGuid().ToString("N") + ".xml");
            string warning;
            ResizerSettings settings = SettingsStore.Load(path, out warning);

            Assert.Null(warning);
            Assert.Equal(RuleSetPresets.CreateDefaults().Count, settings.RuleSets.Count);
            Assert.False(File.Exists(path), "Loading must not create the file.");
        }

        [Test]
        public void DamagedFileGivesDefaultsWithWarning()
        {
            string path = TempFile();
            File.WriteAllText(path, "<MepResizerSettings><General");

            string warning;
            ResizerSettings settings = SettingsStore.Load(path, out warning);

            Assert.NotNull(warning);
            Assert.Contains(warning, "could not be read");
            Assert.Equal(RuleSetPresets.CreateDefaults().Count, settings.RuleSets.Count);
        }

        [Test]
        public void ForeignFileGivesDefaultsWithWarning()
        {
            string path = TempFile();
            File.WriteAllText(path, "<SomethingElse><General /></SomethingElse>");

            string warning;
            ResizerSettings settings = SettingsStore.Load(path, out warning);

            Assert.NotNull(warning);
            Assert.Contains(warning, "not a MEP Resizer settings file");
            Assert.Equal(RuleSetPresets.CreateDefaults().Count, settings.RuleSets.Count);
        }

        [Test]
        public void UnknownValuesFallBackToDefaults()
        {
            string path = TempFile();
            File.WriteAllText(path,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                "<MepResizerSettings version=\"1\">" +
                "  <General unitSystem=\"Martian\" flowUnit=\"BarrelsPerFortnight\" traversal=\"Everywhere\" " +
                "           writeSharedParameters=\"maybe\" />" +
                "  <RuleSets>" +
                "    <RuleSet name=\"Odd\" maxVelocity=\"not a number\" loops=\"Spin\" friction=\"Magic\" " +
                "             minVelocity=\"\" maxGradientPaPerM=\"abc\" keepCompliantSizes=\"0\" />" +
                "  </RuleSets>" +
                "</MepResizerSettings>");

            string warning;
            ResizerSettings settings = SettingsStore.Load(path, out warning);

            Assert.Null(warning);
            Assert.Equal("SI", settings.UnitSystem.ToString());
            Assert.Equal("LitersPerSecond", settings.FlowUnit.ToString());
            Assert.Equal("ConnectedRun", settings.Traversal.ToString());
            Assert.True(settings.WriteSharedParameters, "An unreadable flag keeps its default.");
            Assert.Equal("MEP Resizer", settings.SharedParameterGroup);
            Assert.Equal("Odd", settings.LastRuleSetName, "The only rule set becomes the last used one.");
            Assert.Equal(1, settings.RuleSets.Count);

            RuleSet set = settings.RuleSets[0];
            Assert.Equal(2.0, set.MaxVelocity, 1e-12);
            Assert.False(set.MinVelocity.HasValue);
            Assert.False(set.MaxGradientPaPerM.HasValue);
            Assert.Equal("SizeForFullFlow", set.Loops.ToString());
            Assert.Equal("HazenWilliams", set.FrictionModel.ToString());
            Assert.False(set.KeepCompliantSizes, "\"0\" means false.");
        }

        [Test]
        public void FileWithoutRuleSetsGetsThePresets()
        {
            string path = TempFile();
            File.WriteAllText(path,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                "<MepResizerSettings version=\"1\"><General lastRuleSet=\"Missing\" /><RuleSets /></MepResizerSettings>");

            string warning;
            ResizerSettings settings = SettingsStore.Load(path, out warning);

            Assert.Null(warning);
            Assert.Equal(RuleSetPresets.CreateDefaults().Count, settings.RuleSets.Count);
            Assert.Equal(settings.RuleSets[0].Name, settings.LastRuleSetName);
            Assert.NotNull(settings.FindRuleSet(settings.LastRuleSetName));
        }

        [Test]
        public void SaveCreatesTheFolder()
        {
            string path = Path.Combine(Path.GetTempPath(), "MepResizerTests", Guid.NewGuid().ToString("N"), "settings.xml");
            _files.Add(path);
            SettingsStore.Save(path, ResizerSettings.CreateDefault());
            Assert.True(File.Exists(path), "The settings file must exist.");
        }

        [Test]
        public void SaveRejectsMissingArguments()
        {
            Assert.Throws<ArgumentNullException>(() => SettingsStore.Save(null, ResizerSettings.CreateDefault()));
            Assert.Throws<ArgumentNullException>(() => SettingsStore.Save(TempFile(), null));
        }

        [Test]
        public void DefaultFilePathIsUnderTheUserProfile()
        {
            string path = SettingsStore.DefaultFilePath;
            Assert.Contains(path, "MepResizer");
            Assert.Contains(path, "settings.xml");
            Assert.Equal(Path.Combine("MepResizer", "settings.xml"),
                path.Substring(path.Length - "MepResizer/settings.xml".Length).Replace('/', Path.DirectorySeparatorChar));
        }

        [Test]
        public void FindRuleSetIgnoresCase()
        {
            ResizerSettings settings = ResizerSettings.CreateDefault();
            Assert.NotNull(settings.FindRuleSet("chilled water"));
            Assert.NotNull(settings.FindRuleSet("CHILLED WATER"));
            Assert.Null(settings.FindRuleSet("nope"));
            Assert.Null(settings.FindRuleSet(null));
            Assert.Null(settings.FindRuleSet(string.Empty));
        }

        [Test]
        public void GetRuleSetOrDefaultFallsBack()
        {
            var empty = new ResizerSettings();
            RuleSet generic = empty.GetRuleSetOrDefault("anything");
            Assert.Equal("Generic", generic.Name);

            var settings = ResizerSettings.CreateDefault();
            Assert.Equal("Generic", settings.GetRuleSetOrDefault("missing").Name, "The first rule set is used.");
            Assert.Equal("Hot water", settings.GetRuleSetOrDefault("Hot water").Name);
        }

        [Test]
        public void CloneIsDeep()
        {
            ResizerSettings original = ResizerSettings.CreateDefault();
            ResizerSettings copy = original.Clone();

            copy.RuleSets[0].Name = "Changed";
            copy.RuleSets[0].MaxVelocity = 9.9;
            copy.RuleSets.RemoveAt(1);
            copy.FlowParameterName = "Other";

            Assert.Equal("Generic", original.RuleSets[0].Name);
            Assert.Equal(2.0, original.RuleSets[0].MaxVelocity, 1e-12);
            Assert.Equal(5, original.RuleSets.Count);
            Assert.Equal(string.Empty, original.FlowParameterName);
        }

        [Test]
        public void RuleSetCloneIsIndependent()
        {
            var original = new RuleSet { Name = "A", MaxVelocity = 1.0, MinVelocity = 0.2, SystemFilter = "x" };
            RuleSet copy = original.Clone();
            copy.Name = "B";
            copy.MinVelocity = null;
            copy.SystemFilter = "y";

            Assert.Equal("A", original.Name);
            Assert.True(original.MinVelocity.HasValue);
            Assert.Equal("x", original.SystemFilter);
        }

        [Test]
        public void PresetsAreValidAndUnique()
        {
            IList<RuleSet> presets = RuleSetPresets.CreateDefaults();
            Assert.Equal(5, presets.Count);

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RuleSet set in presets)
            {
                Assert.Equal(0, set.Validate().Count, "Preset " + set.Name + " must be valid: " + string.Join("; ", set.Validate()));
                Assert.True(names.Add(set.Name), "Duplicate preset name " + set.Name);
            }

            Assert.Equal("Generic", presets[0].Name);
            Assert.Equal(string.Empty, presets[0].SystemFilter);
            Assert.Equal(7.0, presets[1].WaterTemperatureC, 1e-12);
            Assert.Equal(140.0, presets[4].HazenWilliamsC, 1e-12);
        }

        [Test]
        public void DefaultSettingsSizeEverySystem()
        {
            ResizerSettings settings = ResizerSettings.CreateDefault();

            Assert.Equal("Generic", settings.LastRuleSetName, "The rule set without a system filter is preselected.");
            Assert.True(settings.GetRuleSetOrDefault(settings.LastRuleSetName).Matches("Condenser Water", "Steel Schedule 40"));
            Assert.Same(TraversalMode.ConnectedRun, settings.Traversal);
            Assert.Same(UnitSystem.SI, settings.UnitSystem);
            Assert.Same(FlowUnit.LitersPerSecond, settings.FlowUnit);
        }

        [Test]
        public void ValidateReportsProblems()
        {
            var set = new RuleSet { Name = " ", MaxVelocity = 0.0 };
            IList<string> problems = set.Validate();
            Assert.Equal(2, problems.Count);

            set = new RuleSet { Name = "A", MaxVelocity = 1.0, MinVelocity = 2.0, FittingAllowancePercent = 250.0, WaterTemperatureC = 120.0 };
            problems = set.Validate();
            Assert.Equal(3, problems.Count);

            set = new RuleSet { Name = "A", MaxVelocity = 1.0, UseWater = false, CustomDensityKgPerM3 = 0.0, CustomKinematicViscosityM2PerS = -1.0 };
            problems = set.Validate();
            Assert.Equal(2, problems.Count);

            set = new RuleSet { Name = "A", MaxVelocity = 1.0, FrictionModel = FrictionModelKind.DarcyWeisbach, RoughnessMm = -0.1 };
            problems = set.Validate();
            Assert.Equal(1, problems.Count);

            set = new RuleSet { Name = "A", MaxVelocity = 1.0, FrictionModel = FrictionModelKind.HazenWilliams, HazenWilliamsC = 0.0 };
            problems = set.Validate();
            Assert.Equal(1, problems.Count);

            set = new RuleSet { Name = "A", MaxVelocity = 1.0, MaxGradientPaPerM = 0.0, MaxTotalHeadLossPa = -5.0 };
            problems = set.Validate();
            Assert.Equal(2, problems.Count);
        }

        [Test]
        public void FiltersMatchSubstringsCaseInsensitively()
        {
            var set = new RuleSet { SystemFilter = " chilled ", PipeTypeFilter = "STEEL" };
            Assert.True(set.Matches("Chilled Water", "Steel Schedule 40"));
            Assert.False(set.Matches("Domestic Water", "Steel Schedule 40"));
            Assert.False(set.Matches("Chilled Water", "Copper Type L"));
            Assert.False(set.Matches(null, "Steel Schedule 40"));
            Assert.False(set.Matches("Chilled Water", null));

            set.SystemFilter = string.Empty;
            set.PipeTypeFilter = null;
            Assert.True(set.Matches(null, null));
        }

        [Test]
        public void FluidAndFrictionModelComeFromTheRuleSet()
        {
            var water = new RuleSet { UseWater = true, WaterTemperatureC = 60.0 };
            Assert.Equal(983.2, water.GetFluid().DensityKgPerM3, 1e-9);
            Assert.Same(FrictionModelKind.HazenWilliams, water.GetFrictionModel().Kind);
            Assert.Equal(120.0, water.GetFrictionModel().HazenWilliamsC, 1e-12);

            var glycol = new RuleSet
            {
                UseWater = false,
                CustomDensityKgPerM3 = 1040.0,
                CustomKinematicViscosityM2PerS = 3.2e-6,
                FrictionModel = FrictionModelKind.DarcyWeisbach,
                RoughnessMm = 0.02
            };
            Assert.Equal(1040.0, glycol.GetFluid().DensityKgPerM3, 1e-12);
            Assert.Equal(3.2e-6, glycol.GetFluid().KinematicViscosityM2PerS, 1e-18);
            Assert.Same(FrictionModelKind.DarcyWeisbach, glycol.GetFrictionModel().Kind);
            Assert.Equal(0.02, glycol.GetFrictionModel().RoughnessMm, 1e-12);
        }
    }
}
