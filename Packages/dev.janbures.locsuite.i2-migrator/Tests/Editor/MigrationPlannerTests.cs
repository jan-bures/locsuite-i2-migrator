using System;
using System.Collections.Generic;
using LocSuite.I2Migrator.Editor.Execution;
using LocSuite.I2Migrator.Editor.Model;
using NUnit.Framework;

namespace LocSuite.I2Migrator.Editor.Tests
{
    [TestFixture]
    public sealed class MigrationPlannerTests
    {
        private static I2LanguageEntry Language(string name, string code, byte flags = 0)
        {
            return new I2LanguageEntry
            {
                Name = name,
                Code = code,
                Flags = flags,
                HasExplicitCode = !string.IsNullOrEmpty(code)
            };
        }

        private static I2TermEntry Term(string key, I2TermType type, params string[] translations)
        {
            I2TermEntry term = new I2TermEntry
            {
                Term = key,
                TermType = type,
                HasExplicitTermType = true
            };

            if (translations != null)
            {
                for (int i = 0; i < translations.Length; i++)
                {
                    term.Translations.Add(translations[i]);
                }
            }

            return term;
        }

        private static I2SourceModel Model(
            List<I2LanguageEntry> languages,
            List<I2TermEntry> terms)
        {
            I2SourceModel model = new I2SourceModel
            {
                SourceName = "SyntheticSource",
                SourcePath = "Assets/Synthetic/I2Languages.asset",
                SourceKind = I2SourceKind.YamlAsset
            };

            if (languages != null)
            {
                model.Languages.AddRange(languages);
            }

            if (terms != null)
            {
                model.Terms.AddRange(terms);
            }

            return model;
        }

        private static I2SourceModel SingleLanguageModel(params I2TermEntry[] terms)
        {
            List<I2TermEntry> list = new List<I2TermEntry>(terms);
            return Model(
                new List<I2LanguageEntry> { Language("English", "en") },
                list);
        }

        private static PlannedComponentAction Component(
            string hierarchyPath,
            string primaryTerm,
            TargetComponentKind targetComponentType)
        {
            return new PlannedComponentAction
            {
                AssetPath = "Assets/Synthetic/SyntheticLocalizePanel.prefab",
                AssetKind = "Prefab",
                HierarchyPath = hierarchyPath,
                ComponentFileId = 5002,
                TargetComponentFileId = 6002,
                PrimaryTerm = primaryTerm,
                TargetComponentType = targetComponentType,
                TargetLocalizerType = LocalizerComponentKind.LocalizeStringEvent,
                ScanSource = ComponentScanSource.YamlFallback
            };
        }

        [Test]
        public void ResolveTableAndKey_SingleTable_UsesDefaultTable()
        {
            MigrationOptions options = new MigrationOptions
            {
                SplitStrategy = TableSplitStrategy.SingleTable,
                DefaultTableName = "Everything"
            };

            string tableName;
            string entryKey;
            MigrationPlanner.ResolveTableAndKey("UI/Menu/Play", options, out tableName, out entryKey);

            Assert.That(tableName, Is.EqualTo("Everything"));
            Assert.That(entryKey, Is.EqualTo("UI/Menu/Play"));
        }

        [Test]
        public void ResolveTableAndKey_TopLevelPrefix_SplitsFirstSegment()
        {
            MigrationOptions options = new MigrationOptions
            {
                SplitStrategy = TableSplitStrategy.TopLevelPrefix
            };

            string tableName;
            string entryKey;
            MigrationPlanner.ResolveTableAndKey("UI/Menu/Play", options, out tableName, out entryKey);

            Assert.That(tableName, Is.EqualTo("UI"));
            Assert.That(entryKey, Is.EqualTo("Menu/Play"));
        }

        [Test]
        public void ResolveTableAndKey_TopLevelPrefixWithoutSlash_UsesDefaultTable()
        {
            MigrationOptions options = new MigrationOptions
            {
                SplitStrategy = TableSplitStrategy.TopLevelPrefix,
                DefaultTableName = "Base"
            };

            string tableName;
            string entryKey;
            MigrationPlanner.ResolveTableAndKey("BareTerm", options, out tableName, out entryKey);

            Assert.That(tableName, Is.EqualTo("Base"));
            Assert.That(entryKey, Is.EqualTo("BareTerm"));
        }

        [Test]
        public void ResolveTableAndKey_CustomRegex_UsesCapturedGroups()
        {
            MigrationOptions options = new MigrationOptions
            {
                SplitStrategy = TableSplitStrategy.CustomRegex,
                CustomTableRegex = "^([^_]+)_(.+)$"
            };

            string tableName;
            string entryKey;
            MigrationPlanner.ResolveTableAndKey("Menu_Play", options, out tableName, out entryKey);

            Assert.That(tableName, Is.EqualTo("Menu"));
            Assert.That(entryKey, Is.EqualTo("Play"));
        }

        [Test]
        public void ResolveTableAndKey_CustomRegexWithoutMatch_FallsBackToDefaultTable()
        {
            MigrationOptions options = new MigrationOptions
            {
                SplitStrategy = TableSplitStrategy.CustomRegex,
                CustomTableRegex = "^([^_]+)_(.+)$",
                DefaultTableName = "Fallback"
            };

            string tableName;
            string entryKey;
            List<ManualReviewItem> warnings = new List<ManualReviewItem>();
            MigrationPlanner.ResolveTableAndKey("NoSeparator", options, out tableName, out entryKey, warnings);

            Assert.That(tableName, Is.EqualTo("Fallback"));
            Assert.That(entryKey, Is.EqualTo("NoSeparator"));
        }

        [Test]
        public void ResolveTableAndKey_InvalidRegex_FallsBackAndWarns()
        {
            MigrationOptions options = new MigrationOptions
            {
                SplitStrategy = TableSplitStrategy.CustomRegex,
                CustomTableRegex = "^([unclosed$",
                DefaultTableName = "SafeTable"
            };

            string tableName;
            string entryKey;
            List<ManualReviewItem> warnings = new List<ManualReviewItem>();
            MigrationPlanner.ResolveTableAndKey("UI/Menu/Play", options, out tableName, out entryKey, warnings);

            Assert.That(tableName, Is.EqualTo("SafeTable"));
            Assert.That(entryKey, Is.EqualTo("UI/Menu/Play"));
            Assert.That(warnings.Count, Is.EqualTo(1));
            Assert.That(warnings[0].Severity, Is.EqualTo(ManualReviewSeverity.Warning));
            Assert.That(warnings[0].Category, Is.EqualTo(ManualReviewCategory.InvalidConfiguration));
        }

        [Test]
        public void ResolveTableAndKey_NullOptions_UsesDefaults()
        {
            string tableName;
            string entryKey;
            MigrationPlanner.ResolveTableAndKey("UI/Menu/Play", null, out tableName, out entryKey);

            Assert.That(tableName, Is.EqualTo("UI"));
            Assert.That(entryKey, Is.EqualTo("Menu/Play"));
        }

        [Test]
        public void BuildPlan_ResolvesCommonLanguageNames()
        {
            I2SourceModel model = Model(
                new List<I2LanguageEntry>
                {
                    Language("English", string.Empty),
                    Language("Czech", string.Empty),
                    Language("Chinese (Simplified)", "zh-CN"),
                    Language("Portuguese (Brazil)", string.Empty)
                },
                new List<I2TermEntry> { Term("UI/Title", I2TermType.Text, "Title", "Titul", "标题", "Titulo") });

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions());

            Assert.That(plan.Locales.Count, Is.EqualTo(4));
            Assert.That(plan.Locales[0].ResolvedLocaleCode, Is.EqualTo("cs"));
            Assert.That(plan.Locales[1].ResolvedLocaleCode, Is.EqualTo("en"));
            Assert.That(plan.Locales[2].ResolvedLocaleCode, Is.EqualTo("pt-BR"));
            Assert.That(plan.Locales[3].ResolvedLocaleCode, Is.EqualTo("zh-Hans"));

            for (int i = 0; i < plan.Locales.Count; i++)
            {
                Assert.That(plan.Locales[i].Action, Is.EqualTo(LocaleActionKind.Create));
            }

            Assert.That(plan.Summary.LocalesCreate, Is.EqualTo(4));
        }

        [Test]
        public void BuildPlan_ReusesExistingLocalesFromSnapshot()
        {
            I2SourceModel model = SingleLanguageModel(Term("UI/Title", I2TermType.Text, "Title"));
            FakeSnapshot snapshot = new FakeSnapshot();
            snapshot.Locales.Add("en");
            snapshot.Tables.Add("UI");

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions(), snapshot);

            Assert.That(plan.Locales[0].Action, Is.EqualTo(LocaleActionKind.Reuse));
            Assert.That(plan.Tables[0].Action, Is.EqualTo(TableActionKind.Reuse));
        }

        [Test]
        public void BuildPlan_MarksUnmappedLanguageCodeForReview()
        {
            I2SourceModel model = Model(
                new List<I2LanguageEntry> { Language("Klingon", string.Empty) },
                new List<I2TermEntry> { Term("UI/Title", I2TermType.Text, "Title") });

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions());

            Assert.That(plan.Locales[0].Action, Is.EqualTo(LocaleActionKind.Unmapped));
            Assert.That(plan.Locales[0].ResolvedLocaleCode, Is.EqualTo(string.Empty));
            Assert.That(plan.Summary.LocalesUnmapped, Is.EqualTo(1));
            Assert.That(plan.Entries, Is.Empty);

            bool found = false;
            for (int i = 0; i < plan.ManualReviewItems.Count; i++)
            {
                ManualReviewItem item = plan.ManualReviewItems[i];
                if (item.Category == ManualReviewCategory.UnmappedLanguageCode)
                {
                    Assert.That(item.Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
                    found = true;
                }
            }

            Assert.That(found, Is.True);
        }

        [Test]
        public void BuildPlan_SkipsDisabledLanguagesByDefault()
        {
            I2SourceModel model = Model(
                new List<I2LanguageEntry>
                {
                    Language("English", "en"),
                    Language("Czech", "cs", 1)
                },
                new List<I2TermEntry> { Term("UI/Title", I2TermType.Text, "Title", "Titul") });

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions());

            Assert.That(plan.Locales.Count, Is.EqualTo(2));
            Assert.That(plan.Locales[0].SourceCode, Is.EqualTo("cs"));
            Assert.That(plan.Locales[0].IsDisabled, Is.True);
            Assert.That(plan.Locales[0].Action, Is.EqualTo(LocaleActionKind.SkipDisabled));
            Assert.That(plan.Locales[1].Action, Is.EqualTo(LocaleActionKind.Create));
            Assert.That(plan.Summary.LocalesSkipDisabled, Is.EqualTo(1));
            Assert.That(plan.Entries.Count, Is.EqualTo(1));
            Assert.That(plan.Entries[0].LocaleCode, Is.EqualTo("en"));
        }

        [Test]
        public void BuildPlan_IncludesDisabledLanguagesWhenRequested()
        {
            I2SourceModel model = Model(
                new List<I2LanguageEntry>
                {
                    Language("English", "en"),
                    Language("Czech", "cs", 1)
                },
                new List<I2TermEntry> { Term("UI/Title", I2TermType.Text, "Title", "Titul") });

            MigrationOptions options = new MigrationOptions { IncludeDisabledLanguages = true };
            MigrationPlan plan = MigrationPlanner.BuildPlan(model, options);

            Assert.That(plan.Summary.LocalesSkipDisabled, Is.EqualTo(0));
            Assert.That(plan.Summary.LocalesCreate, Is.EqualTo(2));
            Assert.That(plan.Entries.Count, Is.EqualTo(2));
        }

        [Test]
        public void BuildPlan_ReportsDuplicateResolvedLocaleCodes()
        {
            I2SourceModel model = Model(
                new List<I2LanguageEntry>
                {
                    Language("English", "en"),
                    Language("English (US)", "en-US")
                },
                new List<I2TermEntry> { Term("UI/Title", I2TermType.Text, "Title", "Color") });

            MigrationOptions options = new MigrationOptions();
            options.LocaleCodeOverrides["en-US"] = "en";

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, options);

            Assert.That(plan.Locales.Count, Is.EqualTo(2));
            Assert.That(plan.Locales[0].ResolvedLocaleCode, Is.EqualTo("en"));
            Assert.That(plan.Locales[1].ResolvedLocaleCode, Is.EqualTo("en"));
            Assert.That(plan.Summary.ReviewWarningCount, Is.EqualTo(1));
            Assert.That(plan.Summary.LocalesCreate, Is.EqualTo(2));
        }

        [Test]
        public void BuildPlan_ConvertsParametersToSmartStrings()
        {
            I2SourceModel model = SingleLanguageModel(
                Term("UI/Player/Name", I2TermType.Text, "Hello {[PlayerName]}"));

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions());

            Assert.That(plan.Entries.Count, Is.EqualTo(1));
            PlannedEntryAction entry = plan.Entries[0];
            Assert.That(entry.TableName, Is.EqualTo("UI"));
            Assert.That(entry.EntryKey, Is.EqualTo("Player/Name"));
            Assert.That(entry.LocaleCode, Is.EqualTo("en"));
            Assert.That(entry.OriginalValue, Is.EqualTo("Hello {[PlayerName]}"));
            Assert.That(entry.ConvertedValue, Is.EqualTo("Hello {PlayerName}"));
            Assert.That(entry.IsSmart, Is.True);
            Assert.That(entry.TermType, Is.EqualTo(I2TermType.Text));
            Assert.That(entry.Action, Is.EqualTo(EntryActionKind.Add));
        }

        [Test]
        public void BuildPlan_KeepsRawTextWhenConversionIsDisabled()
        {
            I2SourceModel model = SingleLanguageModel(
                Term("UI/Player/Name", I2TermType.Text, "Hello {[PlayerName]}"));

            MigrationOptions options = new MigrationOptions { ConvertParametersToSmartStrings = false };
            MigrationPlan plan = MigrationPlanner.BuildPlan(model, options);

            Assert.That(plan.Entries[0].ConvertedValue, Is.EqualTo("Hello {[PlayerName]}"));
            Assert.That(plan.Entries[0].IsSmart, Is.False);
        }

        [Test]
        public void BuildPlan_SkipsUnsupportedTermTypes()
        {
            I2SourceModel model = SingleLanguageModel(
                Term("Sprites/Icon", I2TermType.Sprite, "icon_default"));

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions());

            Assert.That(plan.Entries.Count, Is.EqualTo(1));
            Assert.That(plan.Entries[0].Action, Is.EqualTo(EntryActionKind.SkipUnsupportedType));
            Assert.That(plan.Entries[0].TermType, Is.EqualTo(I2TermType.Sprite));
            Assert.That(plan.Summary.EntriesSkipUnsupportedType, Is.EqualTo(1));
            Assert.That(plan.Summary.ReviewActionRequiredCount, Is.EqualTo(1));

            bool found = false;
            for (int i = 0; i < plan.ManualReviewItems.Count; i++)
            {
                if (plan.ManualReviewItems[i].Category == ManualReviewCategory.UnsupportedTermType)
                {
                    found = true;
                }
            }

            Assert.That(found, Is.True);
        }

        [Test]
        public void BuildPlan_DiffsAgainstSnapshot()
        {
            I2SourceModel model = SingleLanguageModel(
                Term("UI/Title", I2TermType.Text, "Title"));

            FakeSnapshot snapshot = new FakeSnapshot();
            snapshot.Locales.Add("en");
            snapshot.Tables.Add("UI");
            snapshot.Entries["UI|en|Title"] = new SnapshotEntry("Old title", false);

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions(), snapshot);

            Assert.That(plan.Entries[0].Action, Is.EqualTo(EntryActionKind.SkipExisting));
            Assert.That(plan.Summary.EntriesSkipExisting, Is.EqualTo(1));
        }

        [Test]
        public void BuildPlan_MarksIdenticalEntriesAsUnchanged()
        {
            I2SourceModel model = SingleLanguageModel(
                Term("UI/Player/Name", I2TermType.Text, "Hello {[PlayerName]}"));

            FakeSnapshot snapshot = new FakeSnapshot();
            snapshot.Locales.Add("en");
            snapshot.Tables.Add("UI");
            snapshot.Entries["UI|en|Player/Name"] = new SnapshotEntry("Hello {PlayerName}", true);

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions(), snapshot);

            Assert.That(plan.Entries[0].Action, Is.EqualTo(EntryActionKind.Unchanged));
            Assert.That(plan.Summary.EntriesUnchanged, Is.EqualTo(1));
        }

        [Test]
        public void BuildPlan_UpdatesExistingEntriesWhenPreserveIsDisabled()
        {
            I2SourceModel model = SingleLanguageModel(
                Term("UI/Title", I2TermType.Text, "Title"));

            FakeSnapshot snapshot = new FakeSnapshot();
            snapshot.Locales.Add("en");
            snapshot.Tables.Add("UI");
            snapshot.Entries["UI|en|Title"] = new SnapshotEntry("Old title", false);

            MigrationOptions options = new MigrationOptions { PreserveExistingEntriesOnRerun = false };
            MigrationPlan plan = MigrationPlanner.BuildPlan(model, options, snapshot);

            Assert.That(plan.Entries[0].Action, Is.EqualTo(EntryActionKind.Update));
            Assert.That(plan.Summary.EntriesUpdate, Is.EqualTo(1));
        }

        [Test]
        public void BuildPlan_PlansComponentMigration()
        {
            I2SourceModel model = SingleLanguageModel(Term("UI/Menu/Title", I2TermType.Text, "Title"));

            List<PlannedComponentAction> components = new List<PlannedComponentAction>
            {
                Component("Root/Panel/Title", "UI/Menu/Title", TargetComponentKind.TmpText)
            };

            MigrationPlan plan = MigrationPlanner.BuildPlan(
                model,
                new MigrationOptions(),
                null,
                components);

            Assert.That(plan.Components.Count, Is.EqualTo(1));
            PlannedComponentAction component = plan.Components[0];
            Assert.That(component.Action, Is.EqualTo(ComponentActionKind.Migrate));
            Assert.That(component.TargetTableName, Is.EqualTo("UI"));
            Assert.That(component.TargetEntryKey, Is.EqualTo("Menu/Title"));
            Assert.That(plan.Summary.ComponentsMigrate, Is.EqualTo(1));
        }

        [Test]
        public void BuildPlan_MarksAlreadyMigratedComponent()
        {
            I2SourceModel model = SingleLanguageModel(Term("UI/Menu/Title", I2TermType.Text, "Title"));

            PlannedComponentAction source = Component(
                "Root/Panel/Title",
                "UI/Menu/Title",
                TargetComponentKind.TmpText);
            source.HasExistingLocalizer = true;
            source.ExistingLocalizerTable = "UI";
            source.ExistingLocalizerKey = "Menu/Title";
            source.ExistingListenerCount = 1;

            MigrationPlan plan = MigrationPlanner.BuildPlan(
                model,
                new MigrationOptions(),
                null,
                new List<PlannedComponentAction> { source });

            Assert.That(plan.Components[0].Action, Is.EqualTo(ComponentActionKind.AlreadyMigrated));
            Assert.That(plan.Summary.ComponentsAlreadyMigrated, Is.EqualTo(1));
        }

        [Test]
        public void BuildPlan_RewiresExistingLocalizerPointingAtAnotherTerm()
        {
            I2SourceModel model = SingleLanguageModel(Term("UI/Menu/Title", I2TermType.Text, "Title"));

            PlannedComponentAction source = Component(
                "Root/Panel/Title",
                "UI/Menu/Title",
                TargetComponentKind.TmpText);
            source.HasExistingLocalizer = true;
            source.ExistingLocalizerTable = "UI";
            source.ExistingLocalizerKey = "Menu/OldTitle";
            source.ExistingListenerCount = 2;

            MigrationPlan plan = MigrationPlanner.BuildPlan(
                model,
                new MigrationOptions(),
                null,
                new List<PlannedComponentAction> { source });

            Assert.That(plan.Components[0].Action, Is.EqualTo(ComponentActionKind.Migrate));
            Assert.That(plan.Components[0].ExistingListenerCount, Is.EqualTo(2));
            Assert.That(plan.Components[0].Notes, Is.Not.Empty);
        }

        [Test]
        public void BuildPlan_SkipsComponentsThatNeedManualReview()
        {
            I2SourceModel model = SingleLanguageModel(Term("UI/Menu/Title", I2TermType.Text, "Title"));

            List<PlannedComponentAction> components = new List<PlannedComponentAction>
            {
                Component("Root/Panel/Orphan", "UI/Menu/Orphan", TargetComponentKind.Unknown),
                Component("Root/Panel/Empty", string.Empty, TargetComponentKind.TmpText)
            };

            MigrationPlan plan = MigrationPlanner.BuildPlan(
                model,
                new MigrationOptions(),
                null,
                components);

            Assert.That(plan.Summary.ComponentsSkipManualReview, Is.EqualTo(2));
            for (int i = 0; i < plan.Components.Count; i++)
            {
                Assert.That(plan.Components[i].Action, Is.EqualTo(ComponentActionKind.SkipManualReview));
            }
        }

        [Test]
        public void BuildPlan_CollectsCSharpUsagesAndReviewItems()
        {
            I2SourceModel model = SingleLanguageModel(Term("UI/Title", I2TermType.Text, "Title"));

            List<PlannedCSharpUsage> usages = new List<PlannedCSharpUsage>
            {
                new PlannedCSharpUsage
                {
                    AssetPath = "Assets/Scripts/Menu.cs",
                    LineNumber = 12,
                    Symbol = "LocalizationManager.GetTranslation",
                    LineSnippet = "string s = LocalizationManager.GetTranslation(\"UI/Title\");",
                    Suggestion = "Replace with a LocalizedString reference."
                }
            };

            MigrationPlan plan = MigrationPlanner.BuildPlan(
                model,
                new MigrationOptions(),
                null,
                null,
                usages);

            Assert.That(plan.CSharpUsages.Count, Is.EqualTo(1));
            Assert.That(plan.Summary.CSharpUsageCount, Is.EqualTo(1));

            bool found = false;
            for (int i = 0; i < plan.ManualReviewItems.Count; i++)
            {
                if (plan.ManualReviewItems[i].Category == ManualReviewCategory.CSharpUsage)
                {
                    found = true;
                }
            }

            Assert.That(found, Is.True);
        }

        [Test]
        public void BuildPlan_ComputesSummaryCounts()
        {
            I2SourceModel model = Model(
                new List<I2LanguageEntry>
                {
                    Language("English", "en"),
                    Language("Czech", "cs")
                },
                new List<I2TermEntry>
                {
                    Term("UI/Title", I2TermType.Text, "Title", "Titul"),
                    Term("Sprites/Icon", I2TermType.Sprite, "icon", "ikona")
                });

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions());

            Assert.That(plan.Locales.Count, Is.EqualTo(2));
            Assert.That(plan.Tables.Count, Is.EqualTo(2));
            Assert.That(plan.Tables[0].TableName, Is.EqualTo("Sprites"));
            Assert.That(plan.Tables[1].TableName, Is.EqualTo("UI"));
            Assert.That(plan.Summary.LocalesCreate, Is.EqualTo(2));
            Assert.That(plan.Summary.TablesCreate, Is.EqualTo(2));
            Assert.That(plan.Summary.TablesReuse, Is.EqualTo(0));
            Assert.That(plan.Summary.EntriesAdd, Is.EqualTo(2));
            Assert.That(plan.Summary.EntriesSkipUnsupportedType, Is.EqualTo(2));
            Assert.That(plan.Summary.ComponentsMigrate, Is.EqualTo(0));
            Assert.That(plan.Summary.CSharpUsageCount, Is.EqualTo(0));
            Assert.That(plan.Summary.ReviewActionRequiredCount, Is.EqualTo(1));
        }

        [Test]
        public void BuildPlan_SortsEntriesDeterministically()
        {
            I2SourceModel model = Model(
                new List<I2LanguageEntry>
                {
                    Language("Japanese", "ja"),
                    Language("English", "en")
                },
                new List<I2TermEntry>
                {
                    Term("Zulu/One", I2TermType.Text, "Ichi", "One"),
                    Term("Alpha/Two", I2TermType.Text, "Ni", "Two")
                });

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions());

            List<string> keys = new List<string>();
            for (int i = 0; i < plan.Entries.Count; i++)
            {
                keys.Add(plan.Entries[i].TableName + "|" + plan.Entries[i].LocaleCode + "|" + plan.Entries[i].EntryKey);
            }

            Assert.That(keys, Is.EqualTo(new[]
            {
                "Alpha|en|Two",
                "Alpha|ja|Two",
                "Zulu|en|One",
                "Zulu|ja|One"
            }));

            Assert.That(plan.Locales[0].ResolvedLocaleCode, Is.EqualTo("en"));
            Assert.That(plan.Locales[1].ResolvedLocaleCode, Is.EqualTo("ja"));
        }

        [Test]
        public void BuildPlan_ClonesOptionsSnapshot()
        {
            I2SourceModel model = SingleLanguageModel(Term("UI/Title", I2TermType.Text, "Title"));

            MigrationOptions options = new MigrationOptions
            {
                DefaultTableName = "Before",
                IncludeDisabledLanguages = true,
                ReportOutputDirectory = "Reports"
            };

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, options);

            options.DefaultTableName = "After";
            options.LocaleCodeOverrides["zh-CN"] = "zh-Hans-Override";
            options.AssetSearchRoots.Add("Assets/Extra");

            Assert.That(plan.OptionsSnapshot.DefaultTableName, Is.EqualTo("Before"));
            Assert.That(plan.OptionsSnapshot.IncludeDisabledLanguages, Is.True);
            Assert.That(plan.OptionsSnapshot.ReportOutputDirectory, Is.EqualTo("Reports"));
            Assert.That(plan.OptionsSnapshot.LocaleCodeOverrides["ZH-cn"], Is.EqualTo("zh-Hans"));
            Assert.That(plan.OptionsSnapshot.AssetSearchRoots, Is.EqualTo(new[] { "Assets" }));
        }

        [Test]
        public void BuildPlan_RecordsSourcePaths()
        {
            I2SourceModel model = SingleLanguageModel(Term("UI/Title", I2TermType.Text, "Title"));

            MigrationPlan plan = MigrationPlanner.BuildPlan(model, new MigrationOptions());

            Assert.That(plan.Sources, Is.EqualTo(new[] { "Assets/Synthetic/I2Languages.asset" }));
        }

        [Test]
        public void BuildPlan_NullModel_Throws()
        {
            Assert.Throws<ArgumentNullException>(delegate
            {
                MigrationPlanner.BuildPlan(null, new MigrationOptions());
            });
        }

        private sealed class SnapshotEntry
        {
            public SnapshotEntry(string value, bool isSmart)
            {
                Value = value;
                IsSmart = isSmart;
            }

            public string Value { get; private set; }

            public bool IsSmart { get; private set; }
        }

        private sealed class FakeSnapshot : IExistingLocalizationSnapshot
        {
            public FakeSnapshot()
            {
                Locales = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Tables = new HashSet<string>(StringComparer.Ordinal);
                Entries = new Dictionary<string, SnapshotEntry>(StringComparer.Ordinal);
            }

            public HashSet<string> Locales { get; private set; }

            public HashSet<string> Tables { get; private set; }

            public Dictionary<string, SnapshotEntry> Entries { get; private set; }

            public bool HasLocale(string localeCode)
            {
                return localeCode != null && Locales.Contains(localeCode);
            }

            public bool HasStringTableCollection(string tableName)
            {
                return tableName != null && Tables.Contains(tableName);
            }

            public bool TryGetStringEntry(
                string tableName,
                string localeCode,
                string entryKey,
                out string existingValue,
                out bool existingIsSmart)
            {
                SnapshotEntry entry;
                if (Entries.TryGetValue(tableName + "|" + localeCode + "|" + entryKey, out entry))
                {
                    existingValue = entry.Value;
                    existingIsSmart = entry.IsSmart;
                    return true;
                }

                existingValue = null;
                existingIsSmart = false;
                return false;
            }
        }
    }
}
