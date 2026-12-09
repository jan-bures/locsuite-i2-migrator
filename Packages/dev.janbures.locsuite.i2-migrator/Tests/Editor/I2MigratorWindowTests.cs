using System;
using System.IO;
using System.Reflection;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEngine.Localization;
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

            string summary = window.rootVisualElement.Q<Label>("preview-summary-text").text;
            StringAssert.Contains("Locales: create", summary);
            StringAssert.Contains("Entries: add", summary);
            StringAssert.Contains("Manual review:", summary);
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

            string reportSummary = window.rootVisualElement.Q<Label>("report-summary-text").text;
            StringAssert.Contains("Migration completed without errors", reportSummary);
            StringAssert.Contains("Created locale assets", reportSummary);
            Assert.That(window.rootVisualElement.Q<Label>("report-status-badge").text, Is.EqualTo("Migration succeeded"));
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

        private I2MigratorWindow OpenWindow()
        {
            // Unity's EditMode gate runs with -batchmode -nographics. Hosting a real OS window in
            // that mode logs a graphics-device error before any test logic runs, so tests open an
            // offscreen EditorWindow instance and build its UI explicitly. The menu item still uses
            // GetWindow for interactive Editor use.
            _window = UnityEngine.ScriptableObject.CreateInstance<I2MigratorWindow>();
            _window.titleContent = new UnityEngine.GUIContent("LocSuite I2 Migrator");
            _window.minSize = new UnityEngine.Vector2(720f, 540f);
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
