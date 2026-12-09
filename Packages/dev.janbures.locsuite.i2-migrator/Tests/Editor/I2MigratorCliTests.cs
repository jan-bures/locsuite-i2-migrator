using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LocSuite.I2Migrator.Editor.Batch;
using LocSuite.I2Migrator.Editor.Execution;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Localization.Tables;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace LocSuite.I2Migrator.Editor.Tests
{
    [TestFixture]
    public sealed class I2MigratorCliTests
    {
        private const string TextSourceCsv =
            "Key,English [en],Japanese [ja]\n" +
            "UI/Menu/Title,Title,タイトル\n" +
            "UI/HUD/Score,Score: {[SCORE]},スコア: {[SCORE]}\n";

        private const string ReviewSourceCsv =
            "Key,Type,English [en]\n" +
            "UI/Icon,Sprite,Icon\n";

        private string _tempRoot;
        private string _fullTempRoot;
        private string _sourcePath;
        private string _reviewSourcePath;
        private string _reportDirectory;
        private I2MigratorWindow _parityWindow;
        private readonly List<string> _extraTempDirectories = new List<string>();
        private UnityEngine.Localization.Settings.LocalizationSettings _previousSettings;
        private bool _hadAddressableAssetsData;
        private bool _hadAddressableConfigObject;
        private SceneSetup[] _previousSceneSetup;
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
            _tempRoot = "Assets/_LocSuiteCliTest_" + guid;
            _fullTempRoot = Path.Combine(Directory.GetCurrentDirectory(), _tempRoot.Replace('/', Path.DirectorySeparatorChar));
            _reportDirectory = Path.Combine(Path.GetTempPath(), "LocSuiteCliReports_" + guid);
            string sourceDirectory = Path.Combine(Path.GetTempPath(), "LocSuiteCliSources_" + guid);
            Directory.CreateDirectory(_fullTempRoot);
            Directory.CreateDirectory(sourceDirectory);
            AssetDatabase.Refresh();

            _sourcePath = Path.Combine(sourceDirectory, "source.csv");
            _reviewSourcePath = Path.Combine(sourceDirectory, "review-source.csv");
            File.WriteAllText(_sourcePath, TextSourceCsv);
            File.WriteAllText(_reviewSourcePath, ReviewSourceCsv);
        }

        [TearDown]
        public void TearDown()
        {
            if (_parityWindow != null)
            {
                try
                {
                    UnityEngine.Object.DestroyImmediate(_parityWindow);
                }
                catch (Exception)
                {
                    // Best-effort cleanup of test window instance.
                }

                _parityWindow = null;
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
                    // Scene cleanup is best-effort; asset cleanup below is the deterministic part.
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
                    // Unity accepts null in normal projects. The final asset cleanup still runs.
                }
            }

            if (!string.IsNullOrEmpty(_tempRoot) && AssetDatabase.IsValidFolder(_tempRoot))
            {
                AssetDatabase.DeleteAsset(_tempRoot);
            }
            else if (!string.IsNullOrEmpty(_tempRoot) && Directory.Exists(_fullTempRoot))
            {
                Directory.Delete(_fullTempRoot, true);
            }

            if (!_hadAddressableConfigObject)
            {
                EditorBuildSettings.RemoveConfigObject("com.unity.addressableassets");
            }

            if (!_hadAddressableAssetsData && AssetDatabase.IsValidFolder("Assets/AddressableAssetsData"))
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

            if (!string.IsNullOrEmpty(_sourcePath) && File.Exists(_sourcePath))
            {
                File.Delete(_sourcePath);
            }

            if (!string.IsNullOrEmpty(_reviewSourcePath) && File.Exists(_reviewSourcePath))
            {
                File.Delete(_reviewSourcePath);
            }

            string sourceDirectory = Path.GetDirectoryName(_sourcePath);
            if (!string.IsNullOrEmpty(sourceDirectory) && Directory.Exists(sourceDirectory))
            {
                Directory.Delete(sourceDirectory, true);
            }

            string sceneTemplateSettingsPath = Path.Combine(Directory.GetCurrentDirectory(), "ProjectSettings/SceneTemplateSettings.json");
            if (_sceneTemplateSettingsExisted)
            {
                byte[] currentSceneTemplateBytes = File.Exists(sceneTemplateSettingsPath)
                    ? File.ReadAllBytes(sceneTemplateSettingsPath)
                    : null;
                if (!BytesEqual(currentSceneTemplateBytes, _sceneTemplateSettingsBytes))
                {
                    File.WriteAllBytes(sceneTemplateSettingsPath, _sceneTemplateSettingsBytes);
                }
            }
            else if (File.Exists(sceneTemplateSettingsPath))
            {
                File.Delete(sceneTemplateSettingsPath);
            }

            string editorBuildSettingsPath = Path.Combine(Directory.GetCurrentDirectory(), "ProjectSettings/EditorBuildSettings.asset");
            if (_editorBuildSettingsExisted)
            {
                byte[] currentEditorBuildSettingsBytes = File.Exists(editorBuildSettingsPath)
                    ? File.ReadAllBytes(editorBuildSettingsPath)
                    : null;
                if (!BytesEqual(currentEditorBuildSettingsBytes, _editorBuildSettingsBytes))
                {
                    File.WriteAllBytes(editorBuildSettingsPath, _editorBuildSettingsBytes);
                }
            }
            else if (File.Exists(editorBuildSettingsPath))
            {
                File.Delete(editorBuildSettingsPath);
            }

            AssetDatabase.Refresh();
        }

        [Test]
        public void CliArguments_Parse_AppliesDefaultsAndSkipsUnityArguments()
        {
            CliArguments parsed;
            string error;
            bool ok = CliArguments.TryParse(new[]
            {
                "Unity.exe",
                "-batchmode",
                "-nographics",
                "-quit",
                "-projectPath", "D:/Some/Project",
                "-executeMethod", "LocSuite.I2Migrator.Editor.Batch.I2MigratorCli.RunFromCommandLine",
                "-logFile", "Logs/migration.log",
                "-stackTraceLogType", "None",
                "--source", "first.csv",
                "--source", "second.csv"
            }, out parsed, out error);

            Assert.That(ok, Is.True, error);
            Assert.That(error, Is.Null);
            Assert.That(parsed.Sources, Is.EqualTo(new[] { "first.csv", "second.csv" }));
            Assert.That(parsed.Execute, Is.False);
            Assert.That(parsed.FailOnReview, Is.False);
            Assert.That(parsed.Options.OutputDirectory, Is.EqualTo("Assets/Localization"));
            Assert.That(parsed.Options.ReportOutputDirectory, Is.Empty);
            Assert.That(parsed.Options.SplitStrategy, Is.EqualTo(TableSplitStrategy.TopLevelPrefix));
            Assert.That(parsed.Options.DefaultTableName, Is.EqualTo("Localization"));
            Assert.That(parsed.Options.ConvertParametersToSmartStrings, Is.True);
            Assert.That(parsed.Options.PreserveExistingEntriesOnRerun, Is.True);
            Assert.That(parsed.Options.RemoveI2ComponentsAfterMigration, Is.False);
            Assert.That(parsed.Options.IncludeDisabledLanguages, Is.False);
            Assert.That(parsed.Options.ScanScenesAndPrefabs, Is.True);
            Assert.That(parsed.Options.ScanCSharpScripts, Is.True);
            Assert.That(parsed.Options.AssetSearchRoots, Is.EqualTo(new[] { "Assets" }));
        }

        [Test]
        public void CliArguments_Parse_MapsEveryFlag()
        {
            CliArguments parsed;
            string error;
            bool ok = CliArguments.TryParse(new[]
            {
                "--MODE", "EXECUTE",
                "--source", "a.csv",
                "--source", "b.csv",
                "--output-dir", "Assets/Loc",
                "--report-dir", "Reports",
                "--split", "regex",
                "--default-table", "Game",
                "--custom-regex", "^(.+)/(.+)$",
                "--locale-map", "zh-CN=zh-Hans",
                "--locale-map", "zz=zz-ZZ",
                "--no-smart-strings",
                "--overwrite-existing",
                "--remove-i2-components",
                "--include-disabled-languages",
                "--no-scan-scenes",
                "--no-scan-scripts",
                "--asset-root", "Assets/UI",
                "--asset-root", "Assets/Gameplay",
                "--explicit-asset", "Assets/A.prefab",
                "--explicit-script", "Assets/B.cs",
                "--fail-on-review"
            }, out parsed, out error);

            Assert.That(ok, Is.True, error);
            Assert.That(parsed.Execute, Is.True);
            Assert.That(parsed.FailOnReview, Is.True);
            Assert.That(parsed.Sources, Is.EqualTo(new[] { "a.csv", "b.csv" }));
            Assert.That(parsed.Options.OutputDirectory, Is.EqualTo("Assets/Loc"));
            Assert.That(parsed.Options.ReportOutputDirectory, Is.EqualTo("Reports"));
            Assert.That(parsed.Options.SplitStrategy, Is.EqualTo(TableSplitStrategy.CustomRegex));
            Assert.That(parsed.Options.DefaultTableName, Is.EqualTo("Game"));
            Assert.That(parsed.Options.CustomTableRegex, Is.EqualTo("^(.+)/(.+)$"));
            Assert.That(parsed.Options.LocaleCodeOverrides["zh-cn"], Is.EqualTo("zh-Hans"));
            Assert.That(parsed.Options.LocaleCodeOverrides["ZZ"], Is.EqualTo("zz-ZZ"));
            Assert.That(parsed.Options.ConvertParametersToSmartStrings, Is.False);
            Assert.That(parsed.Options.PreserveExistingEntriesOnRerun, Is.False);
            Assert.That(parsed.Options.RemoveI2ComponentsAfterMigration, Is.True);
            Assert.That(parsed.Options.IncludeDisabledLanguages, Is.True);
            Assert.That(parsed.Options.ScanScenesAndPrefabs, Is.False);
            Assert.That(parsed.Options.ScanCSharpScripts, Is.False);
            Assert.That(parsed.Options.AssetSearchRoots, Is.EqualTo(new[] { "Assets/UI", "Assets/Gameplay" }));
            Assert.That(parsed.ExplicitAssetPaths, Is.EqualTo(new[] { "Assets/A.prefab" }));
            Assert.That(parsed.ExplicitScriptPaths, Is.EqualTo(new[] { "Assets/B.cs" }));
        }

        [Test]
        public void CliArguments_TryParse_RejectsInvalidArguments()
        {
            AssertInvalid(new[] { "--bogus", "--source", "a.csv" }, "Unknown argument");
            AssertInvalid(new string[0], "--source");
            AssertInvalid(new[] { "--mode", "execute" }, "--source");
            AssertInvalid(new[] { "--source" }, "Missing or empty value");
            AssertInvalid(new[] { "--source", "--mode", "execute" }, "Missing or empty value");
            AssertInvalid(new[] { "--source", "a.csv", "--mode", "bogus" }, "Invalid --mode");
            AssertInvalid(new[] { "--source", "a.csv", "--split", "bogus" }, "Invalid --split");
            AssertInvalid(new[] { "--source", "a.csv", "--locale-map", "noequals" }, "Invalid --locale-map");
            AssertInvalid(new[] { "--source", "a.csv", "--locale-map", "=value" }, "Invalid --locale-map");
            AssertInvalid(new[] { "--source", "a.csv", "--locale-map", "key=" }, "Invalid --locale-map");
            AssertInvalid(new[] { "--source", "a.csv", "--locale-map", "   =en" }, "Invalid --locale-map");
            AssertInvalid(new[] { "--source", "a.csv", "--explicit-asset", "" }, "Missing or empty value");
            AssertInvalid(new[] { "--source", "a.csv", "--explicit-script", "   " }, "Missing or empty value");
            AssertInvalid(new[] { "--source", "" }, "Missing or empty value");
            AssertInvalid(new[] { "--source", "a.csv", "--asset-root", "" }, "Missing or empty value");
            AssertInvalid(new[] { "--source", "a.csv", "stray-token" }, "Unexpected argument");
        }

        private static void AssertInvalid(string[] args, string expectedFragment)
        {
            CliArguments parsed;
            string error;
            bool ok = CliArguments.TryParse(args, out parsed, out error);
            Assert.That(ok, Is.False);
            Assert.That(parsed, Is.Null);
            Assert.That(error, Does.Contain(expectedFragment));
        }

        [Test]
        public void Run_DryRun_WritesReportsWithoutCreatingAssets()
        {
            List<string> logs = new List<string>();
            List<string> errors = new List<string>();
            string generatedPath = _tempRoot + "/Generated";

            int exitCode = I2MigratorCli.Run(BuildArgs(
                "--output-dir", generatedPath,
                "--report-dir", _reportDirectory), logs.Add, errors.Add);

            Assert.That(exitCode, Is.EqualTo(0), string.Join("\n", errors));
            Assert.That(errors, Is.Empty);
            Assert.That(File.Exists(Path.Combine(_reportDirectory, "migration-report.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(_reportDirectory, "migration-report.md")), Is.True);
            Assert.That(AssetDatabase.IsValidFolder(generatedPath), Is.False,
                "Dry run must not create output assets.");
            Assert.That(Directory.Exists(Path.Combine(_fullTempRoot, "Generated")), Is.False);
        }

        [Test]
        public void Run_DryRun_LogsLocaleOriginalAndDetailsForPluralReview()
        {
            string pluralSourcePath = Path.Combine(Path.GetDirectoryName(_sourcePath), "plural.csv");
            File.WriteAllText(
                pluralSourcePath,
                "Key,English [en]\nDialogue/AppleCount,{[COUNT]} [i2p_One] apple [i2p_Other] apples\n");

            List<string> logs = new List<string>();
            List<string> errors = new List<string>();

            int exitCode = I2MigratorCli.Run(
                BuildArgs("--source", pluralSourcePath),
                logs.Add,
                errors.Add);

            Assert.That(exitCode, Is.EqualTo(0), string.Join("\n", errors));
            Assert.That(errors, Is.Empty);

            string pluralLine = logs.Single(line => line.Contains("PluralRule"));
            StringAssert.Contains(" locale=en", pluralLine);
            StringAssert.Contains(" original=\"{[COUNT]} [i2p_One] apple [i2p_Other] apples\"", pluralLine);
            StringAssert.Contains(" details=", pluralLine);
            StringAssert.Contains("`[i2p_Other]` has no documented I2 branch meaning", pluralLine);
            Assert.That(pluralLine.Contains("\r"), Is.False);
            Assert.That(pluralLine.Contains("\n"), Is.False);
        }

        [Test]
        public void Run_Execute_CreatesAssetsAndReports()
        {
            List<string> logs = new List<string>();
            List<string> errors = new List<string>();
            string generatedPath = _tempRoot + "/Generated";

            int exitCode = I2MigratorCli.Run(BuildArgs(
                "--mode", "execute",
                "--output-dir", generatedPath,
                "--report-dir", _reportDirectory), logs.Add, errors.Add);

            Assert.That(exitCode, Is.EqualTo(0), string.Join("\n", errors));
            Assert.That(errors, Is.Empty);
            Assert.That(Directory.Exists(Path.Combine(_fullTempRoot, "Generated")), Is.True);
            Assert.That(Directory.GetFiles(Path.Combine(_fullTempRoot, "Generated"), "*.asset", SearchOption.AllDirectories).Length, Is.GreaterThan(0));
            Assert.That(File.Exists(Path.Combine(_reportDirectory, "migration-report.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(_reportDirectory, "migration-report.md")), Is.True);

            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection("UI");
            Assert.NotNull(collection);
            StringTable english = collection.GetTable(new UnityEngine.Localization.LocaleIdentifier("en")) as StringTable;
            Assert.NotNull(english);
            StringTableEntry title = english.GetEntry("Menu/Title");
            Assert.NotNull(title);
            Assert.That(title.Value, Is.EqualTo("Title"));
        }

        [Test]
        public void Run_InvalidArguments_Returns1()
        {
            List<string> logs = new List<string>();
            List<string> errors = new List<string>();

            int exitCode = I2MigratorCli.Run(new[] { "Unity.exe", "--bogus" }, logs.Add, errors.Add);

            Assert.That(exitCode, Is.EqualTo(1));
            Assert.That(errors.Count, Is.GreaterThan(0));
        }

        [Test]
        public void Run_MissingSource_Returns1()
        {
            List<string> logs = new List<string>();
            List<string> errors = new List<string>();

            int exitCode = I2MigratorCli.Run(new[] { "--mode", "execute" }, logs.Add, errors.Add);

            Assert.That(exitCode, Is.EqualTo(1));
            Assert.That(errors.Count, Is.GreaterThan(0));
        }

        [Test]
        public void Run_FailOnReview_Returns2_WhenActionRequiredItemsExist()
        {
            List<string> logs = new List<string>();
            List<string> errors = new List<string>();

            int withoutFlag = I2MigratorCli.Run(BuildArgs("--source", _reviewSourcePath), logs.Add, errors.Add);
            Assert.That(withoutFlag, Is.EqualTo(0), string.Join("\n", errors));

            errors.Clear();
            int withFlag = I2MigratorCli.Run(BuildArgs(
                "--source", _reviewSourcePath,
                "--fail-on-review"), logs.Add, errors.Add);

            Assert.That(withFlag, Is.EqualTo(2), string.Join("\n", errors));
            Assert.That(errors, Is.Empty);
        }

        [Test]
        public void Run_Execute_LogsDryRunPreviewAndReviewBeforeExecute()
        {
            List<string> logs = new List<string>();
            List<string> errors = new List<string>();
            string generatedPath = _tempRoot + "/Generated";

            int exitCode = I2MigratorCli.Run(BuildArgs(
                "--source", _reviewSourcePath,
                "--mode", "execute",
                "--output-dir", generatedPath,
                "--report-dir", _reportDirectory), logs.Add, errors.Add);

            Assert.That(exitCode, Is.EqualTo(0), string.Join("\n", errors));
            Assert.That(errors, Is.Empty);

            int dryRunIndex = FindLogIndex(logs, "[LocSuite.I2Migrator] DryRun:");
            int reviewIndex = FindLogIndex(logs, "[LocSuite.I2Migrator] Review [ActionRequired]");
            int executeIndex = FindLogIndex(logs, "[LocSuite.I2Migrator] Execute:");
            Assert.That(dryRunIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(reviewIndex, Is.GreaterThan(dryRunIndex));
            Assert.That(executeIndex, Is.GreaterThan(reviewIndex));
        }

        [Test]
        public void Run_ExecuteWithFailOnReview_AbortsBeforeWritingAssetsAndWritesDryRunReports()
        {
            List<string> logs = new List<string>();
            List<string> errors = new List<string>();
            string generatedPath = _tempRoot + "/Generated";

            int exitCode = I2MigratorCli.Run(BuildArgs(
                "--source", _reviewSourcePath,
                "--mode", "execute",
                "--output-dir", generatedPath,
                "--report-dir", _reportDirectory,
                "--fail-on-review"), logs.Add, errors.Add);

            Assert.That(exitCode, Is.EqualTo(2));
            Assert.That(errors, Is.Empty);
            Assert.That(AssetDatabase.IsValidFolder(generatedPath), Is.False,
                "--mode execute --fail-on-review must abort before writing Localization assets.");
            Assert.That(File.Exists(Path.Combine(_reportDirectory, ReportExporter.JsonReportFileName)), Is.True);
            Assert.That(File.Exists(Path.Combine(_reportDirectory, ReportExporter.MarkdownReportFileName)), Is.True);
            Assert.That(FindLogIndex(logs, "[LocSuite.I2Migrator] DryRun:"), Is.GreaterThanOrEqualTo(0));
            Assert.That(FindLogIndex(logs, "[LocSuite.I2Migrator] Execute:"), Is.EqualTo(-1));
        }

        [Test]
        public void CliAndWindow_ProduceIdenticalReports_ForSameFixtureAndOptions()
        {
            string fixturePath = ResolvePackageFixturePath("synthetic_i2_languages.asset");
            Assert.That(File.Exists(fixturePath), Is.True, "Missing clean-room fixture: " + fixturePath);

            string outputDirectory = _tempRoot + "/ParityGenerated";
            string jsonPath = Path.Combine(_reportDirectory, ReportExporter.JsonReportFileName);
            string markdownPath = Path.Combine(_reportDirectory, ReportExporter.MarkdownReportFileName);

            List<string> logs = new List<string>();
            List<string> errors = new List<string>();
            int cliExit = I2MigratorCli.Run(new[]
            {
                "Unity.exe",
                "-batchmode",
                "-nographics",
                "-quit",
                "-projectPath", Directory.GetCurrentDirectory(),
                "-executeMethod", "LocSuite.I2Migrator.Editor.Batch.I2MigratorCli.RunFromCommandLine",
                "--source", fixturePath,
                "--mode", "dry-run",
                "--output-dir", outputDirectory,
                "--report-dir", _reportDirectory,
                "--no-scan-scenes",
                "--no-scan-scripts"
            }, logs.Add, errors.Add);

            Assert.That(cliExit, Is.EqualTo(0), string.Join("\n", errors));
            byte[] cliDryJson = File.ReadAllBytes(jsonPath);
            byte[] cliDryMarkdown = File.ReadAllBytes(markdownPath);

            File.Delete(jsonPath);
            File.Delete(markdownPath);

            _parityWindow = UnityEngine.ScriptableObject.CreateInstance<I2MigratorWindow>();
            _parityWindow.titleContent = new GUIContent("LocSuite I2 Migrator");
            _parityWindow.minSize = new Vector2(720f, 540f);
            _parityWindow.hideFlags = HideFlags.HideAndDontSave;
            _parityWindow.CreateGUI();

            _parityWindow.rootVisualElement.Q<TextField>("output-directory-field").value = outputDirectory;
            _parityWindow.rootVisualElement.Q<TextField>("report-output-directory-field").value = _reportDirectory;
            _parityWindow.rootVisualElement.Q<Toggle>("scan-scenes-prefabs-toggle").value = false;
            _parityWindow.rootVisualElement.Q<Toggle>("scan-csharp-scripts-toggle").value = false;
            _parityWindow.rootVisualElement.Q<Toggle>("remove-i2-components-toggle").value = false;
            Assert.That(_parityWindow.AddSourcePathForTests(fixturePath), Is.True);

            _parityWindow.RunDryRunPreview();
            Assert.That(_parityWindow.LastDryRunResult.Succeeded, Is.True);
            Assert.That(_parityWindow.ExportReports(), Is.True, _parityWindow.LastExportError);

            byte[] windowDryJson = File.ReadAllBytes(jsonPath);
            byte[] windowDryMarkdown = File.ReadAllBytes(markdownPath);
            Assert.That(BytesEqual(cliDryJson, windowDryJson), Is.True,
                "CLI and UI window dry-run JSON reports must be byte-identical for the same fixture and options.");
            Assert.That(BytesEqual(cliDryMarkdown, windowDryMarkdown), Is.True,
                "CLI and UI window dry-run Markdown reports must be byte-identical for the same fixture and options.");

            // Also verify execute parity on identical fresh project state and output directory.
            File.Delete(jsonPath);
            File.Delete(markdownPath);
            string parityDirCli = _tempRoot + "/ParityExecCli";
            int cliExecExit = I2MigratorCli.Run(new[]
            {
                "Unity.exe",
                "-batchmode",
                "-nographics",
                "-quit",
                "-projectPath", Directory.GetCurrentDirectory(),
                "-executeMethod", "LocSuite.I2Migrator.Editor.Batch.I2MigratorCli.RunFromCommandLine",
                "--source", fixturePath,
                "--mode", "execute",
                "--output-dir", parityDirCli,
                "--report-dir", _reportDirectory,
                "--no-scan-scenes",
                "--no-scan-scripts"
            }, logs.Add, errors.Add);
            Assert.That(cliExecExit, Is.EqualTo(0), string.Join("\n", errors));

            string cliExecJson = File.ReadAllText(jsonPath);
            string cliExecMarkdown = File.ReadAllText(markdownPath);

            // Reset Localization assets before executing via EditorWindow into the same clean state.
            LocalizationEditorSettings.ActiveLocalizationSettings = null;
            if (AssetDatabase.IsValidFolder(parityDirCli))
            {
                AssetDatabase.DeleteAsset(parityDirCli);
            }
            AssetDatabase.Refresh();
            File.Delete(jsonPath);
            File.Delete(markdownPath);

            _parityWindow.rootVisualElement.Q<TextField>("output-directory-field").value = parityDirCli;
            _parityWindow.RefreshWorkflowStateForTests();
            _parityWindow.RunDryRunPreview();
            _parityWindow.ApplyReviewedPlan();
            Assert.That(_parityWindow.LastExecutionResult, Is.Not.Null);
            Assert.That(_parityWindow.LastExecutionResult.Succeeded, Is.True,
                string.Join("\n", _parityWindow.LastExecutionResult.Errors));

            string windowExecJson = File.ReadAllText(jsonPath);
            string windowExecMarkdown = File.ReadAllText(markdownPath);
            Assert.That(windowExecJson, Is.EqualTo(cliExecJson),
                "CLI and UI window execute JSON reports must match identically from the same initial project state.");
            Assert.That(windowExecMarkdown, Is.EqualTo(cliExecMarkdown),
                "CLI and UI window execute Markdown reports must match identically from the same initial project state.");
        }

        private static int FindLogIndex(IReadOnlyList<string> logs, string prefix)
        {
            for (int i = 0; i < logs.Count; i++)
            {
                if (logs[i] != null && logs[i].StartsWith(prefix, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        private static string ResolvePackageFixturePath(string fileName)
        {
            UnityEditor.PackageManager.PackageInfo packageInfo =
                UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(I2MigratorCliTests).Assembly);
            string packageRoot = packageInfo != null && Directory.Exists(packageInfo.resolvedPath)
                ? packageInfo.resolvedPath
                : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "../Packages/dev.janbures.locsuite.i2-migrator"));
            return Path.GetFullPath(Path.Combine(packageRoot, "Tests/Editor/Fixtures/" + fileName)).Replace('\\', '/');
        }

        private string[] BuildArgs(params string[] extra)
        {
            List<string> args = new List<string>
            {
                "Unity.exe",
                "-batchmode",
                "-nographics",
                "-quit",
                "-projectPath", Directory.GetCurrentDirectory(),
                "-executeMethod", "LocSuite.I2Migrator.Editor.Batch.I2MigratorCli.RunFromCommandLine",
                "--source", _sourcePath,
                "--asset-root", _tempRoot,
                "--report-dir", _reportDirectory
            };
            args.AddRange(extra);
            return args.ToArray();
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
    }
}
