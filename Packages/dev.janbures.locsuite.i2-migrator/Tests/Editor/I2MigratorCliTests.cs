using System;
using System.Collections.Generic;
using System.IO;
using LocSuite.I2Migrator.Editor.Batch;
using LocSuite.I2Migrator.Editor.Model;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Localization.Tables;
using UnityEngine.SceneManagement;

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
            AssertInvalid(new[] { "--source" }, "Missing value");
            AssertInvalid(new[] { "--source", "--mode", "execute" }, "Missing value");
            AssertInvalid(new[] { "--source", "a.csv", "--mode", "bogus" }, "Invalid --mode");
            AssertInvalid(new[] { "--source", "a.csv", "--split", "bogus" }, "Invalid --split");
            AssertInvalid(new[] { "--source", "a.csv", "--locale-map", "noequals" }, "Invalid --locale-map");
            AssertInvalid(new[] { "--source", "a.csv", "--locale-map", "=value" }, "Invalid --locale-map");
            AssertInvalid(new[] { "--source", "a.csv", "--locale-map", "key=" }, "Invalid --locale-map");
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
