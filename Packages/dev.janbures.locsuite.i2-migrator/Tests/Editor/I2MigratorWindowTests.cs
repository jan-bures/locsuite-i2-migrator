using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;
using UnityEngine.UIElements;

namespace LocSuite.I2Migrator.Editor.Tests
{
    [TestFixture]
    public sealed class I2MigratorWindowTests
    {
        private const string TempAssetPrefix = "_LocSuiteUiTest_";
        private const string TempReportPrefix = "LocSuiteUiMigrationReports_";

        private string _tempRoot;
        private string _reportDirectory;
        private string _csvSourcePath;
        private string _tsvSourcePath;
        private readonly System.Collections.Generic.List<string> _extraTempDirectories =
            new System.Collections.Generic.List<string>();
        private I2MigratorWindow _window;
        private UnityEngine.Localization.Settings.LocalizationSettings _previousSettings;
        private SceneSetup[] _previousSceneSetup;
        private bool _hadAddressableAssetsData;
        private bool _hadAddressableConfigObject;
        private string _addressableSnapshotDirectory;
        private bool _addressableFolderMetaExisted;
        private byte[] _addressableFolderMetaBytes;
        private bool _sceneTemplateSettingsExisted;
        private byte[] _sceneTemplateSettingsBytes;
        private bool _editorBuildSettingsExisted;
        private byte[] _editorBuildSettingsBytes;

        [SetUp]
        public void SetUp()
        {
            _previousSettings = LocalizationEditorSettings.ActiveLocalizationSettings;
            _previousSceneSetup = EditorSceneManager.GetSceneManagerSetup();
            _hadAddressableAssetsData = AssetDatabase.IsValidFolder("Assets/AddressableAssetsData");
            UnityEngine.Object addressableConfigObject;
            _hadAddressableConfigObject = EditorBuildSettings.TryGetConfigObject("com.unity.addressableassets", out addressableConfigObject);

            string sceneTemplateSettingsPath = Path.Combine(Directory.GetCurrentDirectory(), "ProjectSettings/SceneTemplateSettings.json");
            _sceneTemplateSettingsExisted = File.Exists(sceneTemplateSettingsPath);
            _sceneTemplateSettingsBytes = _sceneTemplateSettingsExisted ? File.ReadAllBytes(sceneTemplateSettingsPath) : null;

            string editorBuildSettingsPath = Path.Combine(Directory.GetCurrentDirectory(), "ProjectSettings/EditorBuildSettings.asset");
            _editorBuildSettingsExisted = File.Exists(editorBuildSettingsPath);
            _editorBuildSettingsBytes = _editorBuildSettingsExisted ? File.ReadAllBytes(editorBuildSettingsPath) : null;

            string guid = Guid.NewGuid().ToString("N");
            _tempRoot = "Assets/" + TempAssetPrefix + guid;
            _reportDirectory = Path.Combine(Path.GetTempPath(), TempReportPrefix + guid);

            if (_hadAddressableAssetsData)
            {
                _addressableSnapshotDirectory = Path.Combine(Path.GetTempPath(), "LocSuiteUiAddressableSnapshot_" + guid);
                CopyDirectoryRecursive(FullPath("Assets/AddressableAssetsData"), _addressableSnapshotDirectory);
                string addressableMetaPath = FullPath("Assets/AddressableAssetsData.meta");
                _addressableFolderMetaExisted = File.Exists(addressableMetaPath);
                _addressableFolderMetaBytes = _addressableFolderMetaExisted ? File.ReadAllBytes(addressableMetaPath) : null;
            }
            else
            {
                _addressableSnapshotDirectory = null;
                _addressableFolderMetaExisted = false;
                _addressableFolderMetaBytes = null;
            }

            Directory.CreateDirectory(FullPath(_tempRoot));
            AssetDatabase.Refresh();

            string packageRoot = ResolvePackageRoot();
            _csvSourcePath = Path.GetFullPath(Path.Combine(packageRoot, "Tests/Editor/Fixtures/synthetic_i2_export.csv")).Replace('\\', '/');
            _tsvSourcePath = Path.GetFullPath(Path.Combine(packageRoot, "Tests/Editor/Fixtures/synthetic_i2_export.tsv")).Replace('\\', '/');
            Assert.That(File.Exists(_csvSourcePath), Is.True, "Missing clean-room CSV fixture: " + _csvSourcePath);
            Assert.That(File.Exists(_tsvSourcePath), Is.True, "Missing clean-room TSV fixture: " + _tsvSourcePath);
        }

        [TearDown]
        public void TearDown()
        {
            if (_window != null)
            {
                try
                {
                    UnityEngine.Object.DestroyImmediate(_window);
                }
                catch (Exception)
                {
                    // Window cleanup is best-effort; project state restoration below is deterministic.
                }

                _window = null;
            }

            try
            {
                if (_previousSceneSetup != null && _previousSceneSetup.Length > 0)
                {
                    EditorSceneManager.RestoreSceneManagerSetup(_previousSceneSetup);
                }
                else
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
            }
            catch (Exception)
            {
                try
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
                catch (Exception)
                {
                    // Scene restoration is best-effort in batchmode.
                }
            }

            try
            {
                LocalizationEditorSettings.ActiveLocalizationSettings = _previousSettings;
            }
            catch (Exception)
            {
                try
                {
                    LocalizationEditorSettings.ActiveLocalizationSettings = null;
                }
                catch (Exception)
                {
                    // Unity accepts null in normal projects. Asset cleanup still runs below.
                }
            }

            if (!string.IsNullOrEmpty(_tempRoot) && AssetDatabase.IsValidFolder(_tempRoot))
            {
                AssetDatabase.DeleteAsset(_tempRoot);
            }
            else if (!string.IsNullOrEmpty(_tempRoot))
            {
                string fullTempRoot = FullPath(_tempRoot);
                if (Directory.Exists(fullTempRoot))
                {
                    Directory.Delete(fullTempRoot, true);
                }
            }

            DeleteStaleTempAssetFolders();

            if (!_hadAddressableConfigObject)
            {
                EditorBuildSettings.RemoveConfigObject("com.unity.addressableassets");
            }

            if (_hadAddressableAssetsData)
            {
                RestoreAddressableAssetsData();
            }
            else if (AssetDatabase.IsValidFolder("Assets/AddressableAssetsData"))
            {
                AssetDatabase.DeleteAsset("Assets/AddressableAssetsData");
            }

            if (!string.IsNullOrEmpty(_reportDirectory) && Directory.Exists(_reportDirectory))
            {
                Directory.Delete(_reportDirectory, true);
            }

            for (int i = 0; i < _extraTempDirectories.Count; i++)
            {
                string extra = _extraTempDirectories[i];
                if (!string.IsNullOrEmpty(extra) && Directory.Exists(extra))
                {
                    Directory.Delete(extra, true);
                }
            }

            _extraTempDirectories.Clear();

            DeleteStaleTempReportFolders();
            RestoreProjectSettingsFile("ProjectSettings/SceneTemplateSettings.json", _sceneTemplateSettingsExisted, _sceneTemplateSettingsBytes);
            RestoreProjectSettingsFile("ProjectSettings/EditorBuildSettings.asset", _editorBuildSettingsExisted, _editorBuildSettingsBytes);
            AssetDatabase.Refresh();
        }

        [Test]
        public void Window_LoadsUxmlAndUss_AppliesTheme_AndClosesWithoutEditorUpdateSubscriptions()
        {
            int subscribersBefore = CountLocSuiteEditorUpdateSubscribers();
            I2MigratorWindow window = OpenWindow();

            Assert.NotNull(window.RootContainer);
            Assert.NotNull(window.RunDryRunButton);
            Assert.NotNull(window.ApplyReviewedPlanButton);
            Assert.NotNull(window.rootVisualElement.Q<VisualElement>("source-step-panel"));
            Assert.NotNull(window.rootVisualElement.Q<VisualElement>("preview-step-panel"));
            Assert.NotNull(window.rootVisualElement.Q<VisualElement>("migrate-step-panel"));
            Assert.NotNull(window.rootVisualElement.Q<VisualElement>("report-step-panel"));
            Assert.NotNull(window.rootVisualElement.Q<TextField>("output-directory-field"));
            Assert.NotNull(window.rootVisualElement.Q<DropdownField>("split-strategy-field"));
            Assert.NotNull(window.LoadedVisualTree);
            Assert.NotNull(window.LoadedStyleSheet);
            Assert.That(
                window.RootContainer.ClassListContains("locsuite-theme-dark") ||
                window.RootContainer.ClassListContains("locsuite-theme-light"),
                Is.True);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);

            UnityEngine.Object.DestroyImmediate(window);
            _window = null;
            Assert.That(CountLocSuiteEditorUpdateSubscribers(), Is.EqualTo(subscribersBefore));
            Assert.That(CountLocSuiteEditorUpdateSubscribers(), Is.EqualTo(0));
        }

        [Test]
        public void SourceToPreview_DryRunIsReadOnly_ShowsSummary_AndEnablesApply()
        {
            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            int assetCountBefore = AssetDatabase.FindAssets(string.Empty).Length;

            Assert.That(window.AddSourcePathForTests(_csvSourcePath), Is.True);
            window.RunDryRunPreview();

            Assert.NotNull(window.LastDryRunResult);
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            Assert.That(window.LastDryRunResult.DryRun, Is.True);
            Assert.That(window.IsPreviewCurrent(), Is.True);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);
            Assert.That(window.LastDryRunResult.Plan.Summary.TablesCreate, Is.GreaterThan(0));
            Assert.That(window.LastDryRunResult.Plan.Summary.EntriesAdd, Is.GreaterThan(0));
            Assert.That(AssetDatabase.FindAssets(string.Empty).Length, Is.EqualTo(assetCountBefore));
            Assert.That(AssetDatabase.IsValidFolder(_tempRoot + "/Generated"), Is.False);

            VisualElement strip = window.rootVisualElement.Q<VisualElement>("preview-summary-strip");
            Assert.NotNull(strip);
            StringAssert.Contains("to create", window.rootVisualElement.Q<Label>("preview-summary-locales-detail").text);
            StringAssert.Contains("to create", window.rootVisualElement.Q<Label>("preview-summary-tables-detail").text);
            StringAssert.Contains("to add", window.rootVisualElement.Q<Label>("preview-summary-entries-detail").text);

            string actionsText = CollectAllLabelsText(window.rootVisualElement.Q<VisualElement>("planned-action-rows"));
            Assert.That(actionsText, Is.Not.Empty);
            Assert.That(window.rootVisualElement.Q<Label>("planned-action-range-label").text, Does.StartWith("Showing "));
        }

        [Test]
        public void OptionAndSourceDrift_InvalidatesPreview_UntilPreviewRunsAgain()
        {
            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            window.AddSourcePathForTests(_csvSourcePath);
            window.RunDryRunPreview();
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            DropdownField splitStrategy = window.rootVisualElement.Q<DropdownField>("split-strategy-field");
            splitStrategy.value = TableSplitStrategy.SingleTable.ToString();
            window.RefreshWorkflowStateForTests();
            Assert.That(window.IsPreviewCurrent(), Is.False);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);
            StringAssert.Contains("Stale", window.rootVisualElement.Q<Label>("preview-freshness-badge").text);

            window.RunDryRunPreview();
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            TextField outputDirectory = window.rootVisualElement.Q<TextField>("output-directory-field");
            outputDirectory.value = _tempRoot + "/ChangedOutput";
            window.RefreshWorkflowStateForTests();
            Assert.That(window.IsPreviewCurrent(), Is.False);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);

            window.RunDryRunPreview();
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            TextField reportOutputDirectory = window.rootVisualElement.Q<TextField>("report-output-directory-field");
            reportOutputDirectory.value = _reportDirectory + "-changed";
            window.RefreshWorkflowStateForTests();
            Assert.That(window.IsPreviewCurrent(), Is.True,
                "ReportOutputDirectory only chooses where reports are written and must not invalidate a reviewed plan.");
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            Assert.That(window.AddSourcePathForTests(_tsvSourcePath), Is.True);
            Assert.That(window.IsPreviewCurrent(), Is.False);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);

            window.RunDryRunPreview();
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            Assert.That(window.RemoveSourcePathForTests(_tsvSourcePath), Is.True);
            Assert.That(window.IsPreviewCurrent(), Is.False);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);
        }

        [Test]
        public void PreviewThenMigrate_WritesLocalizationAssetsAndReports_AndAdvancesToReportStep()
        {
            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            window.AddSourcePathForTests(_csvSourcePath);
            window.RunDryRunPreview();
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            window.ApplyReviewedPlan();

            Assert.NotNull(window.LastExecutionResult);
            Assert.That(window.LastExecutionResult.Succeeded, Is.True, string.Join("\n", window.LastExecutionResult.Errors));
            Assert.That(window.ActiveStepIndex, Is.EqualTo(3));
            Assert.That(window.LastExecutionResult.CreatedLocaleAssets.Count, Is.GreaterThan(0));
            Assert.That(window.LastExecutionResult.CreatedTableAssets.Count, Is.GreaterThan(0));
            Assert.NotNull(LocalizationEditorSettings.ActiveLocalizationSettings);
            Assert.NotNull(LocalizationEditorSettings.GetLocale(new LocaleIdentifier("en")));
            Assert.NotNull(LocalizationEditorSettings.GetLocale(new LocaleIdentifier("ja")));
            Assert.NotNull(LocalizationEditorSettings.GetStringTableCollection("UI"));
            Assert.That(File.Exists(window.LastExecutionResult.JsonReportPath), Is.True);
            Assert.That(File.Exists(window.LastExecutionResult.MarkdownReportPath), Is.True);
            StringAssert.Contains("migration-report.json", window.LastExecutionResult.JsonReportPath);
            StringAssert.Contains("migration-report.md", window.LastExecutionResult.MarkdownReportPath);

            StringAssert.Contains("Migration applied", window.rootVisualElement.Q<Label>("report-outcome-headline").text);
            string reportSummary = window.rootVisualElement.Q<Label>("report-summary-text").text;
            StringAssert.Contains("Written changes applied cleanly", reportSummary);
            StringAssert.Contains("Created locale assets", reportSummary);
            StringAssert.Contains("Table asset files recorded", reportSummary);
            StringAssert.Contains("Modified entries", reportSummary);
            Assert.That(window.rootVisualElement.Q<Button>("reveal-report-folder-button").enabledSelf, Is.True);
            StringAssert.Contains("Reports exported to", window.rootVisualElement.Q<Label>("export-status-label").text);
            Label badge = window.rootVisualElement.Q<Label>("report-status-badge");
            Assert.That(badge.text, Is.EqualTo("Applied with manual review"));
            Assert.That(badge.ClassListContains("locsuite-badge-warning"), Is.True);
        }

        [Test]
        public void PreviewThenMigrate_WithCleanSourceWithoutReviewItems_ShowsMigrationSucceededBadge()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "LocSuiteUiClean_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            _extraTempDirectories.Add(tempDir);
            string cleanCsv = Path.Combine(tempDir, "clean.csv").Replace('\\', '/');
            File.WriteAllText(
                cleanCsv,
                "Key,Type,Desc,English [en],Japanese [ja]\n" +
                "UI/Play,Text,Start game,Play,開始\n",
                new UTF8Encoding(false));

            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            window.AddSourcePathForTests(cleanCsv);
            window.RunDryRunPreview();
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));

            window.ApplyReviewedPlan();
            Assert.NotNull(window.LastExecutionResult);
            Assert.That(window.LastExecutionResult.Succeeded, Is.True, string.Join("\n", window.LastExecutionResult.Errors));

            Label badge = window.rootVisualElement.Q<Label>("report-status-badge");
            Assert.That(badge.text, Is.EqualTo("Migration succeeded"));
            Assert.That(badge.ClassListContains("locsuite-badge-success"), Is.True);
        }

        [Test]
        public void PreviewAndApply_WithUnresolvedPluralEntry_ShowsSkippedLabelAndAppliedWithManualReviewBadge()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "LocSuiteUiPlural_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            _extraTempDirectories.Add(tempDir);
            string pluralCsv = Path.Combine(tempDir, "plural.csv").Replace('\\', '/');
            File.WriteAllText(
                pluralCsv,
                "Key,Type,Desc,English [en],Japanese [ja]\n" +
                "UI/AppleCount,Text,Plural,\"{[COUNT]} items\r\n[i2p_One]one item\",\n" +
                "UI/Title,Text,Heading,Welcome,ようこそ\n",
                new UTF8Encoding(false));

            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            window.AddSourcePathForTests(pluralCsv);
            window.RunDryRunPreview();

            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            StringAssert.Contains("skipped", window.rootVisualElement.Q<Label>("preview-summary-entries-detail").text);
            string actionsText = CollectAllLabelsText(window.rootVisualElement.Q<VisualElement>("planned-action-rows"));
            StringAssert.Contains("AppleCount", actionsText);
            StringAssert.Contains("Manual review", actionsText);
            StringAssert.Contains("Skipped · plural review required", actionsText);
            Assert.That(window.rootVisualElement.Q<Label>("report-status-badge").text, Is.EqualTo("Dry-run · manual review"));

            VisualElement previewReviewList = window.rootVisualElement.Q<VisualElement>("preview-review-list");
            string reviewText = CollectAllLabelsText(previewReviewList);
            StringAssert.Contains("[i2p_One]one item", reviewText);
            StringAssert.Contains("Next step:", reviewText);

            window.ApplyReviewedPlan();
            Assert.NotNull(window.LastExecutionResult);
            Assert.That(window.LastExecutionResult.Succeeded, Is.True, string.Join("\n", window.LastExecutionResult.Errors));

            Label badge = window.rootVisualElement.Q<Label>("report-status-badge");
            Assert.That(badge.text, Is.EqualTo("Applied with manual review"));
            Assert.That(badge.ClassListContains("locsuite-badge-warning"), Is.True);

            StringTableCollection uiTable = LocalizationEditorSettings.GetStringTableCollection("UI");
            Assert.NotNull(uiTable);
            StringTable enTable = uiTable.GetTable(new LocaleIdentifier("en")) as StringTable;
            Assert.NotNull(enTable);
            Assert.NotNull(enTable.GetEntry("Title"));
            Assert.That(enTable.GetEntry("AppleCount"), Is.Null, "Unresolved plural entry must not be written to destination table.");
        }

        [Test]
        public void ReportStep_CanExportDryRunReportsDirectly()
        {
            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            window.AddSourcePathForTests(_csvSourcePath);
            window.RunDryRunPreview();
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            window.SetStepForTests(3);

            Assert.That(window.ExportReports(), Is.True, window.LastExportError);

            Assert.That(File.Exists(window.LastExportedJsonPath), Is.True);
            Assert.That(File.Exists(window.LastExportedMarkdownPath), Is.True);
            string json = File.ReadAllText(window.LastExportedJsonPath);
            string markdown = File.ReadAllText(window.LastExportedMarkdownPath);
            StringAssert.Contains("\"schemaVersion\": 1", json);
            StringAssert.Contains("\"dryRun\": true", json);
            StringAssert.Contains("\"succeeded\": true", json);
            StringAssert.Contains("# I2 Localization migration report", markdown);
            StringAssert.Contains("Dry run: yes", markdown);
        }

        [Test]
        public void EditingSourceFileInPlace_InvalidatesPreviewAndBlocksApply()
        {
            string tempSourceDirectory = Path.Combine(Path.GetTempPath(), "LocSuiteUiEditable_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempSourceDirectory);
            _extraTempDirectories.Add(tempSourceDirectory);
            string editableCsvPath = Path.Combine(tempSourceDirectory, "editable.csv").Replace('\\', '/');
            File.WriteAllText(
                editableCsvPath,
                "Key,English [en],Japanese [ja]\n" +
                "UI/Menu/Title,Title,タイトル\n");

            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            Assert.That(window.AddSourcePathForTests(editableCsvPath), Is.True);
            window.RunDryRunPreview();
            Assert.That(window.IsPreviewCurrent(), Is.True);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            // Overwrite at the exact same path and same byte length so hash detection is exercised too.
            File.WriteAllText(
                editableCsvPath,
                "Key,English [en],Japanese [ja]\n" +
                "UI/Menu/Title,TitlX,タイトル\n");

            Assert.That(window.IsPreviewCurrent(), Is.False,
                "Editing a selected source file in place must immediately invalidate the cached preview.");

            // Direct ApplyReviewedPlan must also refuse to write stale values even before OnFocus runs.
            window.ApplyReviewedPlan();
            Assert.That(window.LastExecutionResult, Is.Null);
            Assert.That(AssetDatabase.IsValidFolder(_tempRoot + "/Generated"), Is.False);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);

            // Re-running preview reads the new file contents cleanly.
            window.RunDryRunPreview();
            Assert.That(window.IsPreviewCurrent(), Is.True);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);
            Assert.That(
                window.LastDryRunResult.Plan.Entries.Exists(entry => entry.ConvertedValue == "TitlX"),
                Is.True);
        }

        [Test]
        public void SavingScannedPrefabAfterPreview_InvalidatesPreviewDisablesAndBlocksApply()
        {
            string prefabPath = _tempRoot + "/ScannedObject.prefab";
            GameObject prefabRoot = new GameObject("ScannedObject");
            try
            {
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, prefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(prefabRoot);
            }
            AssetDatabase.Refresh();

            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            window.rootVisualElement.Q<Toggle>("scan-scenes-prefabs-toggle").value = true;
            window.rootVisualElement.Q<TextField>("asset-search-roots-field").value = _tempRoot;
            Assert.That(window.AddSourcePathForTests(_csvSourcePath), Is.True);
            window.RunDryRunPreview();
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            Assert.That(window.IsPreviewCurrent(), Is.True);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            string beforePrefabYaml = File.ReadAllText(FullPath(prefabPath));
            GameObject prefabContents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                GameObject addedChild = new GameObject("SavedAfterPreview");
                addedChild.transform.SetParent(prefabContents.transform, false);
                PrefabUtility.SaveAsPrefabAsset(prefabContents, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabContents);
            }

            Assert.That(File.ReadAllText(FullPath(prefabPath)), Is.Not.EqualTo(beforePrefabYaml),
                "Saving the edited prefab must change its serialized contents on disk.");

            window.RefreshWorkflowStateForTests();
            Assert.That(window.IsPreviewCurrent(), Is.False, "Saving a scanned prefab after preview must invalidate the reviewed plan.");
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);
            StringAssert.Contains("scene or prefab", window.rootVisualElement.Q<Label>("preview-freshness-details").text);

            window.ApplyReviewedPlan();
            Assert.That(window.LastExecutionResult, Is.Null, "Apply must remain blocked when a scanned prefab changed after preview.");
        }

        [Test]
        public void DestinationAssetAddedOrModifiedAfterPreview_InvalidatesPreviewAndBlocksApply()
        {
            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            Assert.That(window.AddSourcePathForTests(_csvSourcePath), Is.True);
            window.RunDryRunPreview();
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            Assert.That(window.IsPreviewCurrent(), Is.True);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            AssetDatabase.CreateFolder(_tempRoot, "Generated");
            string localeAssetPath = _tempRoot + "/Generated/ExistingLocale.asset";
            Locale existingLocale = Locale.CreateLocale(new LocaleIdentifier("en"));
            AssetDatabase.CreateAsset(existingLocale, localeAssetPath);
            AssetDatabase.SaveAssets();

            window.RefreshWorkflowStateForTests();
            Assert.That(window.IsPreviewCurrent(), Is.False, "Adding a destination Localization asset after preview must invalidate the reviewed plan.");
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);
            StringAssert.Contains("Destination Localization asset", window.rootVisualElement.Q<Label>("preview-freshness-details").text);

            window.ApplyReviewedPlan();
            Assert.That(window.LastExecutionResult, Is.Null, "Apply must remain blocked when a destination asset is added after preview.");

            window.RunDryRunPreview();
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            Assert.That(window.IsPreviewCurrent(), Is.True);

            File.AppendAllText(FullPath(localeAssetPath), "\n# Modified after preview\n");
            window.RefreshWorkflowStateForTests();
            Assert.That(window.IsPreviewCurrent(), Is.False, "Modifying a destination Localization asset after preview must invalidate the reviewed plan.");
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);
            window.ApplyReviewedPlan();
            Assert.That(window.LastExecutionResult, Is.Null);
        }

        [Test]
        public void ExternalLocalizationTableEditedAfterPreview_InvalidatesPreviewDisablesAndBlocksApply()
        {
            AssetDatabase.CreateFolder(_tempRoot, "ExternalTables");
            string externalFolder = _tempRoot + "/ExternalTables";

            Locale externalEnLocale = Locale.CreateLocale(new LocaleIdentifier("en"));
            AssetDatabase.CreateAsset(externalEnLocale, externalFolder + "/ExternalEnLocale.asset");

            StringTableCollection externalCollection = LocalizationEditorSettings.CreateStringTableCollection(
                "UI",
                externalFolder,
                new List<Locale> { externalEnLocale });
            StringTable table = externalCollection.GetTable(new LocaleIdentifier("en")) as StringTable;
            Assert.NotNull(table);
            table.AddEntry("Menu/Play", "OldPlay");
            EditorUtility.SetDirty(table);
            EditorUtility.SetDirty(externalCollection.SharedData);
            AssetDatabase.SaveAssets();

            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            Assert.That(window.AddSourcePathForTests(_csvSourcePath), Is.True);
            window.RunDryRunPreview();
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            bool reusedUiTable = false;
            for (int i = 0; i < window.LastDryRunResult.Plan.Tables.Count; i++)
            {
                PlannedTableAction plannedTable = window.LastDryRunResult.Plan.Tables[i];
                if (plannedTable != null &&
                    plannedTable.TableName == "UI" &&
                    plannedTable.Action == TableActionKind.Reuse)
                {
                    reusedUiTable = true;
                    break;
                }
            }
            Assert.That(reusedUiTable, Is.True, "Planner must reuse the external StringTableCollection outside OutputDirectory.");
            Assert.That(window.IsPreviewCurrent(), Is.True);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            table.AddEntry("Menu/Play", "EditedOutsideOutput");
            EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssets();

            window.RefreshWorkflowStateForTests();
            Assert.That(window.IsPreviewCurrent(), Is.False,
                "Editing a reused StringTable outside OutputDirectory after preview must invalidate the reviewed plan.");
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);
            StringAssert.Contains("Destination Localization asset", window.rootVisualElement.Q<Label>("preview-freshness-details").text);

            window.ApplyReviewedPlan();
            Assert.That(window.LastExecutionResult, Is.Null, "Apply must remain blocked when an external StringTable changed after preview.");

            window.RunDryRunPreview();
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            Assert.That(window.IsPreviewCurrent(), Is.True);

            Locale externalLocale = Locale.CreateLocale(new LocaleIdentifier("fr"));
            AssetDatabase.CreateAsset(externalLocale, externalFolder + "/ExternalFrLocale.asset");
            AssetDatabase.SaveAssets();

            window.RefreshWorkflowStateForTests();
            Assert.That(window.IsPreviewCurrent(), Is.False,
                "Adding a Locale asset outside OutputDirectory after preview must invalidate the reviewed plan.");
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);
            window.ApplyReviewedPlan();
            Assert.That(window.LastExecutionResult, Is.Null);
        }

        [Test]
        public void WorkflowChrome_StepPillsFootersAdvancedFoldoutAndNarrowWidthInvariants_ArePresent()
        {
            I2MigratorWindow window = OpenWindow();

            Assert.That(window.minSize.x, Is.EqualTo(540f));
            Assert.That(window.minSize.y, Is.EqualTo(500f));
            string[] stepButtons = { "step-source-button", "step-preview-button", "step-migrate-button", "step-report-button" };
            string[] stepTexts = { "1. Source", "2. Preview", "3. Migrate", "4. Report" };
            for (int i = 0; i < stepButtons.Length; i++)
            {
                Button pill = window.rootVisualElement.Q<Button>(stepButtons[i]);
                Assert.NotNull(pill, stepButtons[i]);
                Assert.That(pill.text, Is.EqualTo(stepTexts[i]));
                Assert.That(pill.focusable, Is.True);
            }

            string[] footers = { "source-step-footer", "preview-step-footer", "migrate-step-footer", "report-step-footer" };
            for (int i = 0; i < footers.Length; i++)
            {
                Assert.NotNull(window.rootVisualElement.Q<VisualElement>(footers[i]), footers[i]);
            }

            Assert.That(window.rootVisualElement.Q<Button>("source-next-preview-button").text, Is.EqualTo("Preview migration"));
            Assert.That(window.rootVisualElement.Q<Button>("preview-back-source-button").text, Is.EqualTo("Back"));
            Assert.That(window.rootVisualElement.Q<Button>("run-dry-run-button").text, Is.EqualTo("Run dry-run preview"));
            Assert.That(window.rootVisualElement.Q<Button>("preview-next-migrate-button").text, Is.EqualTo("Continue to migration"));
            Assert.That(window.rootVisualElement.Q<Button>("migrate-back-preview-button").text, Is.EqualTo("Back"));
            Assert.That(window.rootVisualElement.Q<Button>("migrate-rerun-preview-button").text, Is.EqualTo("Re-run dry-run preview"));
            Assert.That(window.rootVisualElement.Q<Button>("apply-reviewed-plan-button").text, Is.EqualTo("Apply migration"));
            Assert.That(window.rootVisualElement.Q<Button>("report-back-source-button").text, Is.EqualTo("Edit sources"));
            Assert.That(window.rootVisualElement.Q<Button>("report-view-preview-button").text, Is.EqualTo("View preview"));
            Assert.That(window.rootVisualElement.Q<Button>("reveal-report-folder-button").text, Is.EqualTo("Reveal report folder"));
            Assert.That(window.rootVisualElement.Q<Button>("export-reports-button").text, Is.EqualTo("Export reports"));

            VisualElement sourceFooterLeft = window.rootVisualElement.Q<VisualElement>("source-step-footer").Q(className: "locsuite-step-footer-left");
            Assert.NotNull(sourceFooterLeft);
            Assert.That(sourceFooterLeft.childCount, Is.EqualTo(0), "The first step must not contain a fake back navigation control.");

            string[] forbiddenArrowFragments = { "<-", "->", "←", "→", "‹", "›", "«", "»" };
            foreach (Button button in window.rootVisualElement.Query<Button>().ToList())
            {
                for (int i = 0; i < forbiddenArrowFragments.Length; i++)
                {
                    Assert.That(button.text.Contains(forbiddenArrowFragments[i]), Is.False,
                        "Button '" + button.name + "' must not contain arrow text '" + forbiddenArrowFragments[i] + "'.");
                }
            }

            Assert.That(window.rootVisualElement.Q<Button>("find-sources-button").text, Is.EqualTo("Find I2 sources"));
            Assert.That(window.rootVisualElement.Q<Button>("add-source-path-button").text, Is.EqualTo("Add path"));
            Assert.NotNull(window.rootVisualElement.Q<VisualElement>("preview-summary-strip"));
            Assert.NotNull(window.rootVisualElement.Q<VisualElement>("planned-actions-view"));
            Assert.NotNull(window.rootVisualElement.Q<VisualElement>("migrate-summary-strip"));
            Assert.NotNull(window.rootVisualElement.Q<VisualElement>("report-summary-strip"));
            Assert.NotNull(window.rootVisualElement.Q<Button>("preview-jump-review-button"));
            Assert.NotNull(window.rootVisualElement.Q<Button>("preview-banner-rerun-button"));
            Assert.NotNull(window.rootVisualElement.Q<Button>("preview-banner-add-source-button"));

            Assert.NotNull(window.rootVisualElement.Q<Label>("source-next-status-label"));
            Assert.NotNull(window.rootVisualElement.Q<Label>("preview-next-status-label"));

            Foldout advanced = window.rootVisualElement.Q<Foldout>("advanced-settings-foldout");
            Assert.NotNull(advanced);
            Assert.That(advanced.value, Is.False, "Advanced settings must stay collapsed in the first-run flow.");

            string[] scrollViews =
            {
                "source-step-scroll", "preview-step-scroll", "migrate-step-scroll", "report-step-scroll",
                "source-list-scroll"
            };
            for (int i = 0; i < scrollViews.Length; i++)
            {
                ScrollView scroll = window.rootVisualElement.Q<ScrollView>(scrollViews[i]);
                Assert.NotNull(scroll, scrollViews[i]);
                Assert.That(scroll.horizontalScroller.style.display.value, Is.EqualTo(DisplayStyle.None), scrollViews[i]);
            }

            string uss = File.ReadAllText(Path.Combine(ResolvePackageRoot(), "Editor/UI/I2MigratorWindow.uss"));
            StringAssert.Contains("var(--unity-colors", uss);
            StringAssert.Contains(".locsuite-theme-dark", uss);
            StringAssert.Contains(".locsuite-theme-light", uss);
            StringAssert.Contains("white-space: normal", uss);
            StringAssert.Contains("flex-wrap: wrap", uss);
            StringAssert.Contains("min-width: 0", uss);
            StringAssert.Contains("width: 22px", uss);
        }

        [Test]
        public void LocaleOverrideAddRow_InputFieldsExposeVisibleFlexibleInputs()
        {
            I2MigratorWindow window = OpenWindow();
            string uss = File.ReadAllText(Path.Combine(ResolvePackageRoot(), "Editor/UI/I2MigratorWindow.uss"));
            string[] fieldNames = { "new-i2-code-field", "new-unity-code-field" };
            for (int i = 0; i < fieldNames.Length; i++)
            {
                TextField field = window.rootVisualElement.Q<TextField>(fieldNames[i]);
                Assert.NotNull(field, fieldNames[i]);
                VisualElement input = field.Q(className: "unity-text-field__input");
                Assert.NotNull(input, fieldNames[i] + " must expose its editable input element.");
                Assert.That(field.ClassListContains("locsuite-code-field"), Is.True, fieldNames[i]);
            }

            StringAssert.Contains("flex-direction: column", uss);
            StringAssert.Contains("min-width: 110px", uss);
            StringAssert.Contains("min-width: 90px", uss);
            StringAssert.Contains("flex-grow: 1", uss);
            StringAssert.Contains("height: 22px", uss);
            StringAssert.Contains("align-self: flex-end", uss);
        }

        [Test]
        public void InlineErrorAndWarningColors_AreThemeSpecific()
        {
            I2MigratorWindow window = OpenWindow();
            Assert.NotNull(window.LoadedStyleSheet);
            string uss = File.ReadAllText(Path.Combine(ResolvePackageRoot(), "Editor/UI/I2MigratorWindow.uss"));
            StringAssert.Contains(".locsuite-theme-light .locsuite-inline-error", uss);
            StringAssert.Contains("rgb(156, 28, 22)", uss);
            StringAssert.Contains(".locsuite-theme-dark .locsuite-inline-error", uss);
            StringAssert.Contains("rgb(245, 130, 120)", uss);
            StringAssert.Contains(".locsuite-theme-light .locsuite-warning-note", uss);
            StringAssert.Contains("rgb(125, 78, 8)", uss);
        }

        [Test]
        public void TypedProjectPathsWithParentTraversal_SetInlineErrorsAndDisablePreview()
        {
            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            Assert.That(window.AddSourcePathForTests(_csvSourcePath), Is.True);
            Button previewCta = window.rootVisualElement.Q<Button>("source-next-preview-button");

            TextField output = window.rootVisualElement.Q<TextField>("output-directory-field");
            output.value = "Assets/../Outside";
            window.RefreshWorkflowStateForTests();
            StringAssert.Contains("inside Assets", window.rootVisualElement.Q<Label>("output-dir-inline-error").text);
            Assert.That(previewCta.enabledSelf, Is.False);

            output.value = _tempRoot + "/Generated";
            TextField roots = window.rootVisualElement.Q<TextField>("asset-search-roots-field");
            roots.value = "Assets/../Outside";
            window.RefreshWorkflowStateForTests();
            StringAssert.Contains("inside Assets", window.rootVisualElement.Q<Label>("asset-roots-inline-error").text);
            Assert.That(previewCta.enabledSelf, Is.False);
        }

        [Test]
        public void ReportFolderTypedAsExistingFile_SetsInlineErrorAndDisablesPreview()
        {
            string reportFileDirectory = Path.Combine(Path.GetTempPath(), "LocSuiteUiReportFile_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(reportFileDirectory);
            _extraTempDirectories.Add(reportFileDirectory);
            string reportFilePath = Path.Combine(reportFileDirectory, "migration-report.txt");
            File.WriteAllText(reportFilePath, "existing file");

            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            Assert.That(window.AddSourcePathForTests(_csvSourcePath), Is.True);
            window.rootVisualElement.Q<TextField>("report-output-directory-field").value = reportFilePath.Replace('\\', '/');
            window.RefreshWorkflowStateForTests();

            StringAssert.Contains("existing file", window.rootVisualElement.Q<Label>("report-dir-inline-error").text);
            Assert.That(window.rootVisualElement.Q<Button>("source-next-preview-button").enabledSelf, Is.False);
        }

        [Test]
        public void SharedPathPickers_BrowseNormalizeCancelAndPreserveInputAcrossAllFourRows()
        {
            I2MigratorWindow window = OpenWindow();
            PathPickerRow sourceRow = window.rootVisualElement.Q<PathPickerRow>("source-path-picker");
            PathPickerRow outputRow = window.rootVisualElement.Q<PathPickerRow>("output-directory-picker");
            PathPickerRow reportRow = window.rootVisualElement.Q<PathPickerRow>("report-directory-picker");
            PathPickerRow rootsRow = window.rootVisualElement.Q<PathPickerRow>("asset-search-roots-picker");
            Assert.NotNull(sourceRow);
            Assert.NotNull(outputRow);
            Assert.NotNull(reportRow);
            Assert.NotNull(rootsRow);

            AssertSharedPathPickerStructure(sourceRow, "Required", "Project or external");
            AssertSharedPathPickerStructure(outputRow, "Required", "Project (Assets/...)");
            AssertSharedPathPickerStructure(reportRow, "Optional", "Project or external");
            AssertSharedPathPickerStructure(rootsRow, "Optional", "Project (Assets/...)");

            string capturedFilter = null;
            window.OpenFilePanelHandler = (title, directory, filter) =>
            {
                capturedFilter = filter;
                return _csvSourcePath;
            };
            sourceRow.InvokeBrowse();
            Assert.That(capturedFilter, Is.EqualTo("asset,prefab,unity,csv,tsv,txt"));
            Assert.That(window.SourcePaths.Count, Is.EqualTo(1), "Picking a valid source via Browse must add it immediately.");
            Assert.That(window.SourcePaths[0], Is.EqualTo(_csvSourcePath));
            Assert.That(sourceRow.TextField.value, Is.Empty);

            sourceRow.TextField.value = _tsvSourcePath;
            SendClick(window.rootVisualElement.Q<Button>("add-source-path-button"));
            Assert.That(window.SourcePaths.Count, Is.EqualTo(2), "Manual entry plus Add path appends the second source.");
            Assert.That(sourceRow.TextField.value, Is.Empty);

            sourceRow.TextField.value = "Assets/Pasted/Source.csv";
            window.OpenFilePanelHandler = (title, directory, filter) => string.Empty;
            sourceRow.InvokeBrowse();
            Assert.That(sourceRow.TextField.value, Is.EqualTo("Assets/Pasted/Source.csv"), "File dialog cancel must preserve pasted text.");
            window.OpenFilePanelHandler = (title, directory, filter) => null;
            sourceRow.InvokeBrowse();
            Assert.That(sourceRow.TextField.value, Is.EqualTo("Assets/Pasted/Source.csv"), "Null file dialog cancel must preserve pasted text.");

            window.OpenFolderPanelHandler = (title, directory, filter) => FullPath(_tempRoot);
            outputRow.InvokeBrowse();
            Assert.That(outputRow.TextField.value, Is.EqualTo(_tempRoot), "Picking inside Assets must normalize to a project-relative path with '/' separators.");

            string externalDirectory = Path.Combine(Path.GetTempPath(), "LocSuiteUiExternal_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(externalDirectory);
            _extraTempDirectories.Add(externalDirectory);
            outputRow.TextField.value = "Assets/Localization";
            window.OpenFolderPanelHandler = (title, directory, filter) => externalDirectory;
            outputRow.InvokeBrowse();
            Assert.That(outputRow.TextField.value, Is.EqualTo("Assets/Localization"), "A project-only picker must not overwrite a valid path with an external folder.");
            StringAssert.Contains("Assets", window.rootVisualElement.Q<Label>("output-dir-inline-error").text);

            reportRow.TextField.value = string.Empty;
            reportRow.InvokeBrowse();
            Assert.That(reportRow.TextField.value.Replace('\\', '/'), Is.EqualTo(externalDirectory.Replace('\\', '/')), "Report folder intentionally accepts external folders.");

            window.OpenFolderPanelHandler = (title, directory, filter) => FullPath(_tempRoot);
            rootsRow.InvokeBrowse();
            Assert.That(rootsRow.TextField.value, Is.EqualTo(_tempRoot));

            rootsRow.TextField.value = "Assets";
            window.OpenFolderPanelHandler = (title, directory, filter) => externalDirectory;
            rootsRow.InvokeBrowse();
            Assert.That(rootsRow.TextField.value, Is.EqualTo("Assets"));
            StringAssert.Contains("Assets", window.rootVisualElement.Q<Label>("asset-roots-inline-error").text);

            window.OpenFolderPanelHandler = (title, directory, filter) => null;
            reportRow.TextField.value = "Assets/ReportsPreserved";
            reportRow.InvokeBrowse();
            Assert.That(reportRow.TextField.value, Is.EqualTo("Assets/ReportsPreserved"), "Folder dialog cancel must preserve pasted text.");
        }

        [Test]
        public void SourceObjectField_AddsSupportedProjectAssetAndRejectsUnsupportedAsset()
        {
            I2MigratorWindow window = OpenWindow();
            ObjectField objectField = window.rootVisualElement.Q<ObjectField>("source-asset-object-field");
            Assert.NotNull(objectField);
            Assert.That(objectField.objectType, Is.EqualTo(typeof(UnityEngine.Object)));
            Assert.That(objectField.allowSceneObjects, Is.False);
            Assert.That(objectField.label, Is.EqualTo("Add from Project"));

            string csvAssetPath = _tempRoot + "/object-source.csv";
            File.WriteAllText(FullPath(csvAssetPath), "Key,English [en]\nUI/Object,Object value\n");
            string unsupportedAssetPath = _tempRoot + "/unsupported.json";
            File.WriteAllText(FullPath(unsupportedAssetPath), "{}");
            AssetDatabase.Refresh();

            UnityEngine.Object csvAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(csvAssetPath);
            Assert.NotNull(csvAsset);
            objectField.SetValueWithoutNotify(csvAsset);
            using (ChangeEvent<UnityEngine.Object> changeEvent = ChangeEvent<UnityEngine.Object>.GetPooled(null, csvAsset))
            {
                SendToElement(objectField, changeEvent);
            }

            Assert.That(window.SourcePaths.Count, Is.EqualTo(1));
            Assert.That(window.SourcePaths[0], Is.EqualTo(csvAssetPath));
            Assert.Null(objectField.value, "The picker clears after a supported asset is added.");

            UnityEngine.Object unsupportedAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(unsupportedAssetPath);
            Assert.NotNull(unsupportedAsset);
            objectField.SetValueWithoutNotify(unsupportedAsset);
            using (ChangeEvent<UnityEngine.Object> changeEvent = ChangeEvent<UnityEngine.Object>.GetPooled(null, unsupportedAsset))
            {
                SendToElement(objectField, changeEvent);
            }

            Assert.That(window.SourcePaths.Count, Is.EqualTo(1));
            StringAssert.Contains("Unsupported", window.rootVisualElement.Q<Label>("source-inline-error").text);
        }

        [Test]
        public void SharedOptionRows_AlignToggleColumnExposeWrappedHelpAndRespondToClickAndKeyboard()
        {
            I2MigratorWindow window = OpenWindow();
            string[] toggleNames =
            {
                "convert-parameters-toggle",
                "preserve-existing-toggle",
                "remove-i2-components-toggle",
                "include-disabled-languages-toggle",
                "scan-scenes-prefabs-toggle",
                "scan-csharp-scripts-toggle"
            };

            for (int i = 0; i < toggleNames.Length; i++)
            {
                Toggle toggle = window.rootVisualElement.Q<Toggle>(toggleNames[i]);
                Assert.NotNull(toggle, toggleNames[i]);
                Assert.That(string.IsNullOrEmpty(toggle.text), Is.True, toggleNames[i]);
                VisualElement checkboxColumn = toggle.parent;
                Assert.NotNull(checkboxColumn);
                Assert.That(checkboxColumn.ClassListContains("locsuite-option-checkbox-column"), Is.True, toggleNames[i]);
                VisualElement row = checkboxColumn.parent;
                Assert.NotNull(row);
                Assert.That(row.ClassListContains("locsuite-option-row"), Is.True, toggleNames[i]);
                Assert.That(row.focusable, Is.True, toggleNames[i]);
                Assert.That(toggle.focusable, Is.False, toggleNames[i] + " must not create a second tab stop.");
                Assert.That(toggle.tabIndex, Is.EqualTo(-1), toggleNames[i]);
                Assert.That(row.childCount, Is.EqualTo(2));
                Assert.That(row[1].ClassListContains("locsuite-option-content"), Is.True, toggleNames[i]);
                Assert.That(HasDescendantWithClass(row[1], "locsuite-option-title"), Is.True, toggleNames[i]);
                Assert.That(HasDescendantWithClass(row[1], "locsuite-option-help"), Is.True, toggleNames[i]);
            }

            VisualElement removeContent = window.rootVisualElement.Q<Toggle>("remove-i2-components-toggle").parent.parent[1];
            Label warning = window.rootVisualElement.Q<Label>("remove-i2-warning");
            Assert.NotNull(warning);
            Assert.That(IsDescendantOf(warning, removeContent), Is.True, "The destructive warning must align under the label/help column, never under the checkbox column.");

            Toggle convert = window.rootVisualElement.Q<Toggle>("convert-parameters-toggle");
            VisualElement convertRow = convert.parent.parent;
            bool initial = convert.value;
            SendClick(convertRow);
            Assert.That(convert.value, Is.EqualTo(!initial), "Clicking the row body must toggle the option.");
            SendClick(convertRow);
            Assert.That(convert.value, Is.EqualTo(initial));

            SendKeyDown(convertRow, UnityEngine.KeyCode.Tab);
            Assert.That(convert.value, Is.EqualTo(initial), "Tab must move focus without toggling the shared option row.");
            SendKeyDown(convertRow, UnityEngine.KeyCode.Space);
            Assert.That(convert.value, Is.EqualTo(!initial), "Space must toggle the focused shared option row.");
            SendKeyDown(convertRow, UnityEngine.KeyCode.Return);
            Assert.That(convert.value, Is.EqualTo(initial), "Enter must toggle the focused shared option row.");
        }

        [Test]
        public void InlineValidation_BlocksPreviewCtaWithClearReasonsForMissingAndInvalidInputs()
        {
            I2MigratorWindow window = OpenWindow();
            Button previewCta = window.rootVisualElement.Q<Button>("source-next-preview-button");
            Assert.That(previewCta.enabledSelf, Is.False);
            StringAssert.Contains("Add at least one I2 source", window.rootVisualElement.Q<Label>("source-inline-error").text);
            StringAssert.Contains("Add at least one I2 source", window.rootVisualElement.Q<Label>("source-next-status-label").text);

            TextField output = window.rootVisualElement.Q<TextField>("output-directory-field");
            output.value = "C:/OutsideProject";
            window.RefreshWorkflowStateForTests();
            StringAssert.Contains("inside Assets", window.rootVisualElement.Q<Label>("output-dir-inline-error").text);
            StringAssert.Contains("Unity output folder", window.rootVisualElement.Q<Label>("source-next-status-label").text);
            Assert.That(previewCta.enabledSelf, Is.False);

            output.value = _tempRoot + "/Generated";
            DropdownField split = window.rootVisualElement.Q<DropdownField>("split-strategy-field");
            split.value = TableSplitStrategy.CustomRegex.ToString();
            TextField regex = window.rootVisualElement.Q<TextField>("custom-table-regex-field");
            regex.value = "(";
            window.RefreshWorkflowStateForTests();
            StringAssert.Contains("invalid", window.rootVisualElement.Q<Label>("custom-regex-inline-error").text);
            Assert.That(previewCta.enabledSelf, Is.False);

            split.value = TableSplitStrategy.TopLevelPrefix.ToString();
            regex.value = "^([^/]+)/(.+)$";
            TextField roots = window.rootVisualElement.Q<TextField>("asset-search-roots-field");
            roots.value = "C:/OutsideProject";
            window.RefreshWorkflowStateForTests();
            StringAssert.Contains("inside Assets", window.rootVisualElement.Q<Label>("asset-roots-inline-error").text);
            Assert.That(previewCta.enabledSelf, Is.False);

            roots.value = "Assets";
            window.RefreshWorkflowStateForTests();
            Assert.That(window.rootVisualElement.Q<Label>("asset-roots-inline-error").text, Is.Empty);
        }

        [Test]
        public void MissingSourceFileAfterAddition_ShowsInlineErrorAndKeepsPreviewDisabled()
        {
            string tempSourceDirectory = Path.Combine(Path.GetTempPath(), "LocSuiteUiMissing_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempSourceDirectory);
            _extraTempDirectories.Add(tempSourceDirectory);
            string sourcePath = Path.Combine(tempSourceDirectory, "missing-later.csv").Replace('\\', '/');
            File.WriteAllText(sourcePath, "Key,English [en]\nUI/Missing,Missing\n");

            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            Assert.That(window.AddSourcePathForTests(sourcePath), Is.True);
            File.Delete(sourcePath);
            window.RefreshWorkflowStateForTests();

            StringAssert.Contains("missing", window.rootVisualElement.Q<Label>("source-inline-error").text);
            Assert.That(window.rootVisualElement.Q<Button>("source-next-preview-button").enabledSelf, Is.False);
            StringAssert.Contains("missing", window.rootVisualElement.Q<Label>("source-next-status-label").text);
        }

        [Test]
        public void FooterNavigation_PreservesInputsAndNeverBypassesStalePreviewGuard()
        {
            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            window.AddSourcePathForTests(_csvSourcePath);
            string preservedOutput = window.rootVisualElement.Q<TextField>("output-directory-field").value;
            string preservedReport = window.rootVisualElement.Q<TextField>("report-output-directory-field").value;

            SendClick(window.rootVisualElement.Q<Button>("source-next-preview-button"));
            Assert.That(window.ActiveStepIndex, Is.EqualTo(1));
            Assert.NotNull(window.LastDryRunResult);
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            Assert.That(window.rootVisualElement.Q<Button>("preview-next-migrate-button").enabledSelf, Is.True);

            SendClick(window.rootVisualElement.Q<Button>("preview-back-source-button"));
            Assert.That(window.ActiveStepIndex, Is.EqualTo(0));
            Assert.That(window.rootVisualElement.Q<TextField>("output-directory-field").value, Is.EqualTo(preservedOutput));
            Assert.That(window.rootVisualElement.Q<TextField>("report-output-directory-field").value, Is.EqualTo(preservedReport));
            Assert.That(window.SourcePaths.Count, Is.EqualTo(1));

            SendClick(window.rootVisualElement.Q<Button>("step-preview-button"));
            Assert.That(window.ActiveStepIndex, Is.EqualTo(1));
            SendClick(window.rootVisualElement.Q<Button>("preview-next-migrate-button"));
            Assert.That(window.ActiveStepIndex, Is.EqualTo(2));
            StringAssert.Contains("Sources: 1", window.rootVisualElement.Q<Label>("migrate-plan-summary-text").text);
            StringAssert.Contains("Safe mode", window.rootVisualElement.Q<Label>("migrate-destructive-indicator").text);
            Assert.That(window.rootVisualElement.Q<VisualElement>("migrate-body-container").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.True);

            Toggle convert = window.rootVisualElement.Q<Toggle>("convert-parameters-toggle");
            convert.value = !convert.value;
            window.RefreshWorkflowStateForTests();
            Assert.That(window.IsPreviewCurrent(), Is.False);
            Assert.That(window.ApplyReviewedPlanButton.enabledSelf, Is.False);
            Assert.That(window.rootVisualElement.Q<VisualElement>("migrate-body-container").style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(window.rootVisualElement.Q<VisualElement>("migrate-stale-warning").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            StringAssert.Contains("changed after the preview", window.rootVisualElement.Q<Label>("preview-freshness-details").text);

            SendClick(window.rootVisualElement.Q<Button>("migrate-back-preview-button"));
            Assert.That(window.ActiveStepIndex, Is.EqualTo(1));
            Assert.That(window.rootVisualElement.Q<TextField>("output-directory-field").value, Is.EqualTo(preservedOutput));
            Assert.That(window.rootVisualElement.Q<Button>("preview-next-migrate-button").enabledSelf, Is.False);

            SendClick(window.RunDryRunButton);
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            Assert.That(window.rootVisualElement.Q<Button>("preview-next-migrate-button").enabledSelf, Is.True);
        }

        [Test]
        public void PreviewStateBanner_ShowsEmptyErrorAndReadyOrManualReviewStates()
        {
            I2MigratorWindow window = OpenWindow();
            VisualElement banner = window.rootVisualElement.Q<VisualElement>("preview-state-banner");
            Assert.That(banner.ClassListContains("locsuite-state-empty"), Is.True);
            Assert.That(window.rootVisualElement.Q<Label>("preview-state-title").text, Is.EqualTo("No preview yet"));

            window.RunDryRunPreview();
            Assert.That(banner.ClassListContains("locsuite-state-error"), Is.True);
            Assert.That(window.rootVisualElement.Q<Label>("preview-state-title").text, Is.EqualTo("Preview needs attention"));

            ConfigureWindow(window);
            window.AddSourcePathForTests(_csvSourcePath);
            window.RunDryRunPreview();
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            bool expectsReview = window.LastDryRunResult.Plan.ManualReviewItems.Count > 0;
            Assert.That(banner.ClassListContains(expectsReview ? "locsuite-state-warning" : "locsuite-state-ready"), Is.True);
            Assert.That(window.rootVisualElement.Q<Button>("preview-next-migrate-button").enabledSelf, Is.True);
        }

        [Test]
        public void PreviewStateBanner_ShowsNoChangeStateAfterApplyingReviewedPlan()
        {
            string tempSourceDirectory = Path.Combine(Path.GetTempPath(), "LocSuiteUiNoChange_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempSourceDirectory);
            _extraTempDirectories.Add(tempSourceDirectory);
            string stableSourcePath = Path.Combine(tempSourceDirectory, "stable.csv").Replace((char)92, '/');
            File.WriteAllText(stableSourcePath, "Key,English [en]" + (char)10 + "UI/NoChange,Stable value" + (char)10);

            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            Assert.That(window.AddSourcePathForTests(stableSourcePath), Is.True);
            window.RunDryRunPreview();
            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join((char)10, window.LastDryRunResult.Errors));
            window.ApplyReviewedPlan();
            Assert.NotNull(window.LastExecutionResult);
            Assert.That(window.LastExecutionResult.Succeeded, Is.True, string.Join((char)10, window.LastExecutionResult.Errors));

            window.RunDryRunPreview();

            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join((char)10, window.LastDryRunResult.Errors));
            Assert.That(window.rootVisualElement.Q<VisualElement>("preview-state-banner").ClassListContains("locsuite-state-no-change"), Is.True,
                "Summary after rerun: locales create " + window.LastDryRunResult.Plan.Summary.LocalesCreate +
                ", tables create " + window.LastDryRunResult.Plan.Summary.TablesCreate +
                ", entries add " + window.LastDryRunResult.Plan.Summary.EntriesAdd +
                ", entries update " + window.LastDryRunResult.Plan.Summary.EntriesUpdate +
                ", components " + window.LastDryRunResult.Plan.Summary.ComponentsMigrate);
            Assert.That(window.rootVisualElement.Q<Label>("preview-state-title").text, Is.EqualTo("No translation or component changes planned"));
        }

        [Test]
        public void EnterKey_AddsManualSourceAndLocaleOverride()
        {
            I2MigratorWindow window = OpenWindow();
            TextField sourceField = window.rootVisualElement.Q<TextField>("manual-source-path-field");
            sourceField.value = _csvSourcePath;
            SendKeyDown(sourceField, UnityEngine.KeyCode.Return);
            Assert.That(window.SourcePaths.Count, Is.EqualTo(1));
            Assert.That(sourceField.value, Is.Empty);

            VisualElement overrides = window.rootVisualElement.Q<VisualElement>("locale-overrides-container");
            int rowsBefore = overrides.childCount;
            window.rootVisualElement.Q<TextField>("new-i2-code-field").value = "es-MX";
            TextField unityCode = window.rootVisualElement.Q<TextField>("new-unity-code-field");
            unityCode.value = "es-MX";
            SendKeyDown(unityCode, UnityEngine.KeyCode.KeypadEnter);
            Assert.That(overrides.childCount, Is.EqualTo(rowsBefore + 1));
        }

        [Test]
        public void ReportStep_DisablesExportWithReasonBeforeRunThenShowsStructuredKpisAndActions()
        {
            I2MigratorWindow window = OpenWindow();
            Button export = window.rootVisualElement.Q<Button>("export-reports-button");
            Button reveal = window.rootVisualElement.Q<Button>("reveal-report-folder-button");
            Assert.That(export.enabledSelf, Is.False);
            Assert.That(reveal.enabledSelf, Is.False, "Reveal report folder must stay disabled before any report files are written.");
            StringAssert.Contains("dry-run preview", window.rootVisualElement.Q<Label>("export-status-label").text);
            Assert.NotNull(window.rootVisualElement.Q<VisualElement>("report-kpi-banner"));
            Assert.NotNull(window.rootVisualElement.Q<Button>("report-view-preview-button"));
            Assert.NotNull(reveal);

            ConfigureWindow(window);
            window.AddSourcePathForTests(_csvSourcePath);
            window.RunDryRunPreview();
            Assert.That(export.enabledSelf, Is.True);
            Assert.That(reveal.enabledSelf, Is.False, "Dry-run preview alone must not enable Reveal report folder until files exist.");
            Assert.That(window.rootVisualElement.Q<Label>("export-status-label").text, Is.EqualTo("Reports ready to export."));
            Assert.That(window.rootVisualElement.Q<Label>("report-kpi-run-value").text, Is.EqualTo("Dry-run"));
            StringAssert.Contains("new", window.rootVisualElement.Q<Label>("report-kpi-locales-value").text);
            Assert.That(window.rootVisualElement.Q<VisualElement>("report-error-banner").style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(window.rootVisualElement.Q<Foldout>("report-reviewed-plan-foldout").value, Is.False);

            window.SetStepForTests(3);
            Assert.That(window.ExportReports(), Is.True);
            Assert.That(reveal.enabledSelf, Is.True);
            StringAssert.Contains("Reports exported to", window.rootVisualElement.Q<Label>("export-status-label").text);
            SendClick(window.rootVisualElement.Q<Button>("report-view-preview-button"));
            Assert.That(window.ActiveStepIndex, Is.EqualTo(1));
            SendClick(window.rootVisualElement.Q<Button>("step-report-button"));
            Assert.That(window.ActiveStepIndex, Is.EqualTo(3));
            SendClick(window.rootVisualElement.Q<Button>("report-back-source-button"));
            Assert.That(window.ActiveStepIndex, Is.EqualTo(0));
            Assert.That(window.SourcePaths.Count, Is.EqualTo(1), "Back navigation must preserve the configured sources.");
        }

        [Test]
        public void PendingSourceDraft_BlocksPreviewEvenWhenExistingSourceAdded()
        {
            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            Assert.That(window.AddSourcePathForTests(_csvSourcePath), Is.True);
            Button nextPreview = window.rootVisualElement.Q<Button>("source-next-preview-button");
            Assert.That(nextPreview.enabledSelf, Is.True);

            TextField manualField = window.rootVisualElement.Q<TextField>("manual-source-path-field");
            manualField.value = "Assets/Pending/DraftSource.csv";
            window.RefreshWorkflowStateForTests();

            Assert.That(nextPreview.enabledSelf, Is.False, "An unadded draft in the source input must block Preview until added or cleared.");
            StringAssert.Contains("Add", window.rootVisualElement.Q<Label>("source-inline-error").text);
            StringAssert.Contains("Add", window.rootVisualElement.Q<Label>("source-next-status-label").text);

            manualField.value = string.Empty;
            window.RefreshWorkflowStateForTests();
            Assert.That(nextPreview.enabledSelf, Is.True);
            Assert.That(window.rootVisualElement.Q<Label>("source-inline-error").text, Is.Empty);
        }

        [Test]
        public void SourceReorder_UpDownButtonsInvalidatePreview_AndUpdateLiveBannerWithExactReason()
        {
            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            Assert.That(window.AddSourcePathForTests(_csvSourcePath), Is.True);
            Assert.That(window.AddSourcePathForTests(_tsvSourcePath), Is.True);
            window.RunDryRunPreview();
            window.SetStepForTests(1);

            Assert.That(window.IsPreviewCurrent(), Is.True);
            Button downButton = window.rootVisualElement.Q<Button>("move-source-down-button-0");
            Assert.NotNull(downButton);
            SendClick(downButton);

            Assert.That(window.SourcePaths[0], Is.EqualTo(_tsvSourcePath));
            Assert.That(window.SourcePaths[1], Is.EqualTo(_csvSourcePath));
            Assert.That(window.IsPreviewCurrent(), Is.False);
            Assert.That(window.rootVisualElement.Q<Label>("preview-state-title").text, Is.EqualTo("Project changed since preview"));
            Assert.That(window.rootVisualElement.Q<Label>("preview-freshness-details").text, Is.EqualTo("The ordered I2 source list changed after the preview."));
            Assert.That(window.rootVisualElement.Q<Button>("preview-banner-rerun-button").style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        [Test]
        public void FindI2Sources_DiscoversSyntheticSourcesWithoutMutatingAssets_AndAllowsOneClickAdd()
        {
            string discoveredCsvPath = _tempRoot + "/LanguageSource_Discovered.csv";
            File.WriteAllText(
                FullPath(discoveredCsvPath),
                "Key,Type,Desc,English [en]\nUI/Found,Text,Found,Found value\n",
                new UTF8Encoding(false));
            AssetDatabase.Refresh();
            int assetCountBefore = AssetDatabase.FindAssets(string.Empty).Length;

            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            SendClick(window.rootVisualElement.Q<Button>("find-sources-button"));

            Assert.That(AssetDatabase.FindAssets(string.Empty).Length, Is.EqualTo(assetCountBefore));
            VisualElement discoveredContainer = window.rootVisualElement.Q<VisualElement>("source-discovered-container");
            Assert.That(discoveredContainer.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            StringAssert.Contains("LanguageSource_Discovered.csv", CollectAllLabelsText(discoveredContainer));

            Button addDiscovered = null;
            foreach (Button btn in discoveredContainer.Query<Button>().ToList())
            {
                if (btn.text == "Add" && btn.parent != null && CollectAllLabelsText(btn.parent).Contains("LanguageSource_Discovered.csv"))
                {
                    addDiscovered = btn;
                    break;
                }
            }

            Assert.NotNull(addDiscovered, "Expected an Add button next to the discovered synthetic CSV source.");
            SendClick(addDiscovered);
            Assert.That(new List<string>(window.SourcePaths).Contains(discoveredCsvPath), Is.True);
        }

        [Test]
        public void PlannedActionsView_FiltersPaginatesAt50Rows_HidesRawEnums_AndLazilyExpandsDetails()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "LocSuiteUiPaging_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            _extraTempDirectories.Add(tempDir);
            string largeCsvPath = Path.Combine(tempDir, "large_65_entries.csv").Replace('\\', '/');
            StringBuilder csv = new StringBuilder();
            csv.AppendLine("Key,Type,Desc,English [en],Japanese [ja]");
            csv.AppendLine("UI/Gold,Text,Currency,\"Gold: {[GOLD]}\",\"Gold: {[GOLD]}\"");
            for (int i = 1; i <= 64; i++)
            {
                csv.AppendLine("UI/Item_" + i.ToString("D2", CultureInfo.InvariantCulture) + ",Text,Item,Item " + i + ",Item " + i);
            }

            File.WriteAllText(largeCsvPath, csv.ToString(), new UTF8Encoding(false));

            I2MigratorWindow window = OpenWindow();
            ConfigureWindow(window);
            Assert.That(window.AddSourcePathForTests(largeCsvPath), Is.True);
            window.RunDryRunPreview();
            window.SetStepForTests(1);

            Assert.That(window.LastDryRunResult.Succeeded, Is.True, string.Join("\n", window.LastDryRunResult.Errors));
            VisualElement rows = window.rootVisualElement.Q<VisualElement>("planned-action-rows");
            Label rangeLabel = window.rootVisualElement.Q<Label>("planned-action-range-label");
            Button prevButton = window.rootVisualElement.Q<Button>("planned-action-prev-button");
            Button nextButton = window.rootVisualElement.Q<Button>("planned-action-next-button");
            Button exportFullButton = window.rootVisualElement.Q<Button>("planned-action-export-button");
            Assert.That(rangeLabel.text, Does.StartWith("Showing 1-50 of "));
            Assert.That(prevButton.enabledSelf, Is.False);
            Assert.That(nextButton.enabledSelf, Is.True);
            Assert.That(exportFullButton.style.display.value, Is.EqualTo(DisplayStyle.Flex));

            Button entriesFilter = window.rootVisualElement.Q<Button>("filter-entries-button");
            SendClick(entriesFilter);
            Assert.That(entriesFilter.ClassListContains("locsuite-filter-pill-active"), Is.True);
            Assert.That(rangeLabel.text, Is.EqualTo("Showing 1-50 of 130"));
            Assert.That(rows.childCount, Is.EqualTo(50));

            string pageOneText = CollectAllLabelsText(rows);
            string[] forbiddenRawEnums = { "SkipManualReview", "SkipExisting", "SkipUnsupportedType", "SkipDisabled", "AlreadyMigrated" };
            for (int i = 0; i < forbiddenRawEnums.Length; i++)
            {
                Assert.That(pageOneText.Contains(forbiddenRawEnums[i]), Is.False,
                    "PlannedActionsView must not expose raw enum string '" + forbiddenRawEnums[i] + "'.");
            }

            Button detailsButton = null;
            foreach (Button btn in rows.Query<Button>(className: "locsuite-action-details-toggle").ToList())
            {
                if (btn.text == "Details" && btn.parent != null && btn.parent.parent != null && CollectAllLabelsText(btn.parent.parent).Contains("Gold"))
                {
                    detailsButton = btn;
                    break;
                }
            }

            Assert.NotNull(detailsButton, "Smart String row must expose a lazy Details button.");
            VisualElement detailsPanel = detailsButton.parent.parent.Q(className: "locsuite-action-details-panel");
            Assert.NotNull(detailsPanel);
            Assert.That(detailsPanel.style.display.value, Is.EqualTo(DisplayStyle.None), "Details panel must start collapsed.");
            Assert.That(detailsPanel.childCount, Is.EqualTo(0), "Details labels must be built lazily on first expand.");

            SendClick(detailsButton);
            Assert.That(detailsButton.text, Is.EqualTo("Hide details"));
            Assert.That(detailsPanel.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(detailsPanel.childCount, Is.GreaterThan(0));
            StringAssert.Contains("{[GOLD]}", CollectAllLabelsText(detailsPanel));

            SendClick(nextButton);
            Assert.That(rangeLabel.text, Is.EqualTo("Showing 51-100 of 130"));
            Assert.That(rows.childCount, Is.EqualTo(50));
            Assert.That(prevButton.enabledSelf, Is.True);
            Assert.That(nextButton.enabledSelf, Is.True);

            SendClick(nextButton);
            Assert.That(rangeLabel.text, Is.EqualTo("Showing 101-130 of 130"));
            Assert.That(rows.childCount, Is.EqualTo(30));
            Assert.That(prevButton.enabledSelf, Is.True);
            Assert.That(nextButton.enabledSelf, Is.False);
        }

        private I2MigratorWindow OpenWindow()
        {
            // Unity's EditMode gate runs with -batchmode -nographics. Hosting a real OS window in
            // that mode logs a graphics-device error before any test logic runs, so tests open an
            // offscreen EditorWindow instance and build its UI explicitly. The menu item still uses
            // GetWindow for interactive Editor use.
            _window = UnityEngine.ScriptableObject.CreateInstance<I2MigratorWindow>();
            _window.titleContent = new UnityEngine.GUIContent("LocSuite I2 Migrator");
            _window.minSize = new UnityEngine.Vector2(540f, 500f);
            _window.hideFlags = UnityEngine.HideFlags.HideAndDontSave;
            _window.CreateGUI();
            return _window;
        }

        private void ConfigureWindow(I2MigratorWindow window)
        {
            window.rootVisualElement.Q<TextField>("output-directory-field").value = _tempRoot + "/Generated";
            window.rootVisualElement.Q<TextField>("report-output-directory-field").value = _reportDirectory;
            window.rootVisualElement.Q<Toggle>("scan-scenes-prefabs-toggle").value = false;
            window.rootVisualElement.Q<Toggle>("scan-csharp-scripts-toggle").value = false;
            window.rootVisualElement.Q<Toggle>("remove-i2-components-toggle").value = false;
        }

        private static void AssertSharedPathPickerStructure(PathPickerRow row, string requirement, string scope)
        {
            Assert.That(row.ClassListContains("locsuite-path-group"), Is.True);
            Assert.That(HasDescendantWithClass(row, "locsuite-path-header"), Is.True);
            Assert.That(HasDescendantWithClass(row, "locsuite-path-row"), Is.True);
            Assert.That(row.TextField.ClassListContains("locsuite-path-input"), Is.True);
            Assert.That(row.BrowseButton.ClassListContains("locsuite-browse-button"), Is.True);
            Assert.That(row.ErrorLabel.ClassListContains("locsuite-inline-error"), Is.True);
            Assert.That(row.TextField.style.flexGrow.value, Is.EqualTo(1f));
            Assert.That(row.TextField.style.flexShrink.value, Is.EqualTo(1f));
            List<Label> labels = new List<Label>();
            CollectLabels(row, labels);
            bool foundRequirement = false;
            bool foundScope = false;
            for (int i = 0; i < labels.Count; i++)
            {
                foundRequirement |= labels[i].text == requirement && labels[i].ClassListContains("locsuite-field-badge");
                foundScope |= labels[i].text == scope && labels[i].ClassListContains("locsuite-field-badge");
            }

            Assert.That(foundRequirement, Is.True, "Missing requirement badge " + requirement);
            Assert.That(foundScope, Is.True, "Missing scope badge " + scope);
        }

        private static void CollectLabels(VisualElement root, List<Label> labels)
        {
            Label label = root as Label;
            if (label != null)
            {
                labels.Add(label);
            }

            for (int i = 0; i < root.childCount; i++)
            {
                CollectLabels(root[i], labels);
            }
        }

        private static string CollectAllLabelsText(VisualElement root)
        {
            if (root == null)
            {
                return string.Empty;
            }

            List<Label> labels = new List<Label>();
            CollectLabels(root, labels);
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < labels.Count; i++)
            {
                if (!string.IsNullOrEmpty(labels[i].text))
                {
                    if (builder.Length > 0)
                    {
                        builder.Append('\n');
                    }

                    builder.Append(labels[i].text);
                }
            }

            return builder.ToString();
        }

        private static bool HasDescendantWithClass(VisualElement root, string className)
        {
            if (root.ClassListContains(className))
            {
                return true;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                if (HasDescendantWithClass(root[i], className))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsDescendantOf(VisualElement element, VisualElement possibleAncestor)
        {
            for (VisualElement current = element; current != null; current = current.parent)
            {
                if (ReferenceEquals(current, possibleAncestor))
                {
                    return true;
                }
            }

            return false;
        }

        private static void SendClick(VisualElement element)
        {
            Button button = element as Button;
            using (ClickEvent clickEvent = new ClickEvent())
            {
                if (button != null)
                {
                    typeof(Clickable).GetMethod("Invoke", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Invoke(button.clickable, new object[] { clickEvent });
                }
                else
                {
                    SendToElement(element, clickEvent);
                }
            }
        }

        private static void SendKeyDown(VisualElement element, UnityEngine.KeyCode keyCode)
        {
            char character = keyCode == UnityEngine.KeyCode.Return || keyCode == UnityEngine.KeyCode.KeypadEnter ? '\n' : (char)0;
            using (KeyDownEvent keyDownEvent = KeyDownEvent.GetPooled(character, keyCode, UnityEngine.EventModifiers.None))
            {
                SendToElement(element, keyDownEvent);
            }
        }

        private static void SendToElement(VisualElement element, EventBase evt)
        {
            PropertyInfo targetProperty = typeof(EventBase).GetProperty("target", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            targetProperty.GetSetMethod(true).Invoke(evt, new object[] { element });
            if (element.panel != null)
            {
                element.SendEvent(evt);
                return;
            }

            // Offscreen EditMode windows intentionally have no panel in -batchmode -nographics.
            // Invoke the element's bubble-up handler directly so tests still exercise the same registered callbacks.
            SetEventProperty(evt, "propagationPhase", PropagationPhase.BubbleUp);
            SetEventProperty(evt, "currentTarget", element);
            try
            {
                typeof(VisualElement).GetMethod("HandleEvent", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(element, new object[] { evt });
            }
            finally
            {
                SetEventProperty(evt, "currentTarget", null);
                SetEventProperty(evt, "propagationPhase", PropagationPhase.None);
            }
        }

        private static void SetEventProperty(EventBase evt, string propertyName, object value)
        {
            PropertyInfo property = typeof(EventBase).GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(property, "Missing UI Toolkit event property: " + propertyName);
            MethodInfo setter = property.GetSetMethod(true);
            Assert.NotNull(setter, "Missing UI Toolkit event property setter: " + propertyName);
            setter.Invoke(evt, new object[] { value });
        }

        private static string ResolvePackageRoot()
        {
            UnityEditor.PackageManager.PackageInfo packageInfo =
                UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(I2MigratorWindow).Assembly);
            if (packageInfo != null && Directory.Exists(packageInfo.resolvedPath))
            {
                return packageInfo.resolvedPath;
            }

            return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "../Packages/dev.janbures.locsuite.i2-migrator"));
        }

        private static int CountLocSuiteEditorUpdateSubscribers()
        {
            FieldInfo field = FindEditorUpdateField();
            Delegate updateDelegate = field.GetValue(null) as Delegate;
            if (updateDelegate == null)
            {
                return 0;
            }

            int count = 0;
            Delegate[] callbacks = updateDelegate.GetInvocationList();
            for (int i = 0; i < callbacks.Length; i++)
            {
                Type declaringType = callbacks[i].Method != null ? callbacks[i].Method.DeclaringType : null;
                string assemblyName = declaringType != null ? declaringType.Assembly.GetName().Name : string.Empty;
                if (!string.IsNullOrEmpty(assemblyName) &&
                    assemblyName.StartsWith("LocSuite.I2Migrator", StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                }
            }

            return count;
        }

        private static FieldInfo FindEditorUpdateField()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo field = typeof(EditorApplication).GetField("update", flags) ??
                              typeof(EditorApplication).GetField("<update>k__BackingField", flags);
            if (field == null)
            {
                FieldInfo[] fields = typeof(EditorApplication).GetFields(flags);
                for (int i = 0; i < fields.Length; i++)
                {
                    if (typeof(MulticastDelegate).IsAssignableFrom(fields[i].FieldType) &&
                        fields[i].Name.IndexOf("update", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        field = fields[i];
                        break;
                    }
                }
            }

            Assert.NotNull(field, "Could not locate the EditorApplication.update backing field.");
            return field;
        }

        private void RestoreAddressableAssetsData()
        {
            if (string.IsNullOrEmpty(_addressableSnapshotDirectory) || !Directory.Exists(_addressableSnapshotDirectory))
            {
                return;
            }

            string addressablePath = FullPath("Assets/AddressableAssetsData");
            string addressableMetaPath = FullPath("Assets/AddressableAssetsData.meta");
            try
            {
                if (AssetDatabase.IsValidFolder("Assets/AddressableAssetsData"))
                {
                    AssetDatabase.DeleteAsset("Assets/AddressableAssetsData");
                }

                if (Directory.Exists(addressablePath))
                {
                    Directory.Delete(addressablePath, true);
                }

                if (File.Exists(addressableMetaPath))
                {
                    File.Delete(addressableMetaPath);
                }

                CopyDirectoryRecursive(_addressableSnapshotDirectory, addressablePath);
                if (_addressableFolderMetaExisted)
                {
                    File.WriteAllBytes(addressableMetaPath, _addressableFolderMetaBytes);
                }
            }
            finally
            {
                if (Directory.Exists(_addressableSnapshotDirectory))
                {
                    Directory.Delete(_addressableSnapshotDirectory, true);
                }

                _addressableSnapshotDirectory = null;
            }
        }

        private static void CopyDirectoryRecursive(string sourceDirectory, string destinationDirectory)
        {
            Directory.CreateDirectory(destinationDirectory);
            string[] files = Directory.GetFiles(sourceDirectory);
            for (int i = 0; i < files.Length; i++)
            {
                string destinationFile = Path.Combine(destinationDirectory, Path.GetFileName(files[i]));
                File.Copy(files[i], destinationFile, true);
            }

            string[] directories = Directory.GetDirectories(sourceDirectory);
            for (int i = 0; i < directories.Length; i++)
            {
                string destinationChild = Path.Combine(destinationDirectory, Path.GetFileName(directories[i]));
                CopyDirectoryRecursive(directories[i], destinationChild);
            }
        }

        private static void DeleteStaleTempAssetFolders()
        {
            string assetsDirectory = Path.Combine(Directory.GetCurrentDirectory(), "Assets");
            if (!Directory.Exists(assetsDirectory))
            {
                return;
            }

            string[] directories = Directory.GetDirectories(assetsDirectory, TempAssetPrefix + "*", SearchOption.TopDirectoryOnly);
            for (int i = 0; i < directories.Length; i++)
            {
                string name = Path.GetFileName(directories[i]);
                string projectRelative = "Assets/" + name;
                if (AssetDatabase.IsValidFolder(projectRelative))
                {
                    AssetDatabase.DeleteAsset(projectRelative);
                }
                else if (Directory.Exists(directories[i]))
                {
                    Directory.Delete(directories[i], true);
                }

                string metaPath = directories[i] + ".meta";
                if (File.Exists(metaPath))
                {
                    File.Delete(metaPath);
                }
            }
        }

        private static void DeleteStaleTempReportFolders()
        {
            string tempPath = Path.GetTempPath();
            if (!Directory.Exists(tempPath))
            {
                return;
            }

            string[] directories = Directory.GetDirectories(tempPath, TempReportPrefix + "*", SearchOption.TopDirectoryOnly);
            for (int i = 0; i < directories.Length; i++)
            {
                Directory.Delete(directories[i], true);
            }
        }

        private static void RestoreProjectSettingsFile(string relativePath, bool existed, byte[] originalBytes)
        {
            string fullPath = Path.Combine(Directory.GetCurrentDirectory(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (existed)
            {
                byte[] currentBytes = File.Exists(fullPath) ? File.ReadAllBytes(fullPath) : null;
                if (!BytesEqual(currentBytes, originalBytes))
                {
                    File.WriteAllBytes(fullPath, originalBytes);
                }
            }
            else if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null || left.Length != right.Length)
            {
                return false;
            }

            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static string FullPath(string projectRelativePath)
        {
            return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), projectRelativePath.Replace('/', Path.DirectorySeparatorChar)));
        }
    }
}
