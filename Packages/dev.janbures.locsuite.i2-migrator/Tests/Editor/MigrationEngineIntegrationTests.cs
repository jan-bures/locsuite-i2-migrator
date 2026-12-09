using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using LocSuite.I2Migrator.Editor.Execution;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.Scanning;
using LocSuite.I2Migrator.Editor.Tests.TestDoubles;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Localization;
using UnityEngine.Localization.Components;
using UnityEngine.Localization.Metadata;
using UnityEngine.Localization.Tables;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LocSuite.I2Migrator.Editor.Tests
{
    [TestFixture]
    public sealed class MigrationEngineIntegrationTests
    {
        private string _tempRoot;
        private string _prefabPath;
        private string _scenePath;
        private string _scriptPath;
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
            _tempRoot = "Assets/_LocSuiteTestTemp_" + guid;
            _prefabPath = _tempRoot + "/MigrationTarget.prefab";
            _scenePath = _tempRoot + "/MigrationTarget.unity";
            _scriptPath = _tempRoot + "/SyntheticI2Usage.cs";
            _reportDirectory = Path.Combine(Path.GetTempPath(), "LocSuiteMigrationReports_" + guid);

            Directory.CreateDirectory(Path.Combine(Directory.GetCurrentDirectory(), _tempRoot));
            CreateTmpSettingsFixture();
            CreatePrefabFixture();
            CreateSceneFixture();
            AssetDatabase.Refresh();

            File.WriteAllText(
                FullPath(_scriptPath),
                "public static class LocalizationManager\n" +
                "{\n" +
                "    public static string GetTranslation(string key) { return key; }\n" +
                "}\n" +
                "public sealed class SyntheticI2Usage\n" +
                "{\n" +
                "    public string ReadTitle() { return LocalizationManager.GetTranslation(\"UI/Menu/Title\"); }\n" +
                "}\n");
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
            else if (!string.IsNullOrEmpty(_tempRoot))
            {
                string fullTemp = FullPath(_tempRoot);
                if (Directory.Exists(fullTemp))
                {
                    Directory.Delete(fullTemp, true);
                }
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
        public void TryExtractFromSerializedObject_ScriptableObjectDoubleMatchesI2Shape()
        {
            SyntheticLocalizeStubAsset stub = ScriptableObject.CreateInstance<SyntheticLocalizeStubAsset>();
            try
            {
                stub.mTerm = "UI/Menu/Title";
                stub.mTermSecondary = "Fonts/TitleFont";
                stub.LocalizeCallBack.m_PersistentCalls.m_Calls.Add(
                    new SyntheticLocalizeStubAsset.PersistentCallShape
                    {
                        m_MethodName = "OnLocalized"
                    });

                SerializedObject serializedObject = new SerializedObject(stub);
                PlannedComponentAction action;
                List<ManualReviewItem> reviews = new List<ManualReviewItem>();
                bool extracted = ScenePrefabScanner.TryExtractFromSerializedObject(
                    serializedObject,
                    "Assets/Double.prefab",
                    "Prefab",
                    "Root/Title",
                    1234,
                    TargetComponentKind.TmpText,
                    4567,
                    false,
                    string.Empty,
                    string.Empty,
                    0,
                    out action,
                    reviews);

                Assert.That(extracted, Is.True);
                Assert.NotNull(action);
                Assert.That(action.PrimaryTerm, Is.EqualTo("UI/Menu/Title"));
                Assert.That(action.SecondaryTerm, Is.EqualTo("Fonts/TitleFont"));
                Assert.That(action.ComponentFileId, Is.EqualTo(1234));
                Assert.That(action.TargetComponentFileId, Is.EqualTo(4567));
                Assert.That(action.TargetComponentType, Is.EqualTo(TargetComponentKind.TmpText));
                Assert.That(action.TargetLocalizerType, Is.EqualTo(LocalizerComponentKind.LocalizeStringEvent));
                Assert.That(action.HasCallback, Is.True);
                Assert.That(action.ScanSource, Is.EqualTo(ComponentScanSource.SerializedObject));
                Assert.That(reviews.Any(item => item.Category == ManualReviewCategory.SecondaryTermFontOverride), Is.True);
                Assert.That(reviews.Any(item => item.Category == ManualReviewCategory.CustomCallback), Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(stub);
            }
        }

        [Test]
        public void RunDryRun_IsReadOnlyAndReportExportsAreDeterministic()
        {
            MigrationOptions options = CreateOptions();
            int assetCountBefore = AssetDatabase.FindAssets(string.Empty).Length;

            MigrationResult first = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath, _scenePath },
                new[] { _scriptPath });
            MigrationResult second = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath, _scenePath },
                new[] { _scriptPath });

            Assert.That(first.Succeeded, Is.True);
            Assert.That(first.DryRun, Is.True);
            Assert.That(LocalizationEditorSettings.ActiveLocalizationSettings, Is.Null);
            Assert.That(AssetDatabase.FindAssets(string.Empty).Length, Is.EqualTo(assetCountBefore));
            Assert.That(AssetDatabase.IsValidFolder(_tempRoot + "/Generated"), Is.False);
            Assert.That(first.Plan.Summary.ComponentsMigrate, Is.EqualTo(2));
            Assert.That(first.Plan.Summary.ComponentsSkipManualReview, Is.GreaterThanOrEqualTo(3));
            Assert.That(first.Plan.CSharpUsages.Count, Is.GreaterThanOrEqualTo(1));

            string firstJson = ReportExporter.ExportJson(first.Plan, first);
            string secondJson = ReportExporter.ExportJson(second.Plan, second);
            string firstMarkdown = ReportExporter.ExportMarkdown(first.Plan, first);
            string secondMarkdown = ReportExporter.ExportMarkdown(second.Plan, second);
            Assert.That(secondJson, Is.EqualTo(firstJson));
            Assert.That(secondMarkdown, Is.EqualTo(firstMarkdown));
        }

        [Test]
        public void Execute_CreatesUnityLocalizationAssetsMigratesPrefabAndSceneAndWritesReports()
        {
            MigrationOptions options = CreateOptions();
            MigrationResult dryRun = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath, _scenePath },
                new[] { _scriptPath });

            DeleteUnimportedScript();
            MigrationResult result = MigrationEngine.Execute(BuildSourceModel(), options, dryRun.Plan);

            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));
            Assert.NotNull(LocalizationEditorSettings.ActiveLocalizationSettings);
            Assert.That(File.Exists(FullPath(_tempRoot + "/Generated/LocalizationSettings.asset")), Is.True);
            Assert.That(LocalizationEditorSettings.GetLocale(new LocaleIdentifier("en")), Is.Not.Null);
            Assert.That(LocalizationEditorSettings.GetLocale(new LocaleIdentifier("ja")), Is.Not.Null);
            Assert.That(LocalizationEditorSettings.GetLocale(new LocaleIdentifier("fr")), Is.Not.Null);

            StringTableCollection ui = LocalizationEditorSettings.GetStringTableCollection("UI");
            StringTableCollection dialogue = LocalizationEditorSettings.GetStringTableCollection("Dialogue");
            Assert.NotNull(ui);
            Assert.NotNull(dialogue);

            StringTable uiEnglish = ui.GetTable(new LocaleIdentifier("en")) as StringTable;
            StringTable uiJapanese = ui.GetTable(new LocaleIdentifier("ja")) as StringTable;
            Assert.NotNull(uiEnglish);
            Assert.NotNull(uiJapanese);
            StringTableEntry title = uiEnglish.GetEntry("Menu/Title");
            StringTableEntry score = uiEnglish.GetEntry("HUD/Score");
            Assert.NotNull(title);
            Assert.NotNull(score);
            Assert.That(title.Value, Is.EqualTo("Title"));
            Assert.That(score.Value, Is.EqualTo("Score: {SCORE}"));
            Assert.That(score.IsSmart, Is.True);
            Comment scoreComment = score.GetMetadata<Comment>();
            Assert.NotNull(scoreComment);
            Assert.That(scoreComment.CommentText, Is.EqualTo("Score label"));
            Assert.That(uiJapanese.GetEntry("Menu/Title").Value, Is.EqualTo("タイトル"));

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath);
            Assert.NotNull(prefab);
            GameObject titleObject = FindChild(prefab.transform, "MigrationTarget/Title").gameObject;
            LocalizeStringEvent titleLocalizer = titleObject.GetComponent<LocalizeStringEvent>();
            Assert.NotNull(titleLocalizer);
            Assert.That(titleLocalizer.StringReference.TableReference.TableCollectionName, Is.EqualTo("UI"));
            Assert.That(titleLocalizer.StringReference.TableEntryReference.Key, Is.EqualTo("Menu/Title"));
            AssertPersistentStringListener(titleLocalizer, titleObject.GetComponent<TMP_Text>());

            GameObject subtitleObject = FindChild(prefab.transform, "MigrationTarget/Subtitle").gameObject;
            Assert.NotNull(subtitleObject.GetComponent<LocalizeStringEvent>());
            AssertPersistentStringListener(
                subtitleObject.GetComponent<LocalizeStringEvent>(),
                subtitleObject.GetComponent<Text>());

            GameObject imageObject = FindChild(prefab.transform, "MigrationTarget/Icon").gameObject;
            Assert.Null(imageObject.GetComponent<LocalizeSpriteEvent>(), "Unresolved sprite terms must stay skipped until an asset table exists.");

            GameObject spriteObject = FindChild(prefab.transform, "MigrationTarget/Sprite").gameObject;
            Assert.Null(spriteObject.GetComponent<LocalizeSpriteEvent>(), "Unresolved sprite terms must stay skipped until an asset table exists.");

            Scene scene = EditorSceneManager.OpenScene(_scenePath, OpenSceneMode.Single);
            try
            {
                GameObject background = FindChildInScene(scene, "SceneRoot/Background");
                Assert.Null(background.GetComponent<LocalizeSpriteEvent>(), "Unresolved scene sprite terms must stay skipped until an asset table exists.");
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            Assert.That(File.Exists(result.JsonReportPath), Is.True);
            Assert.That(File.Exists(result.MarkdownReportPath), Is.True);
            string json = File.ReadAllText(result.JsonReportPath);
            string markdown = File.ReadAllText(result.MarkdownReportPath);
            StringAssert.Contains("\"schemaVersion\": 1", json);
            StringAssert.Contains("migration-report", Path.GetFileName(result.JsonReportPath).ToLowerInvariant());
            StringAssert.Contains("# I2 Localization migration report", markdown);
            StringAssert.Contains("CSharpUsage", markdown);
            StringAssert.Contains("\"succeeded\": true", json);
            StringAssert.Contains("\"jsonReportPath\":", json);
            StringAssert.Contains("- Succeeded: yes", markdown);
            StringAssert.Contains("| Category | Severity | Asset | Object | Term | Locale | Original | Suggested Action | Details |", markdown);
            StringAssert.Contains("Components skipped (manual review)", markdown);
        }

        [Test]
        public void Execute_RerunIsIdempotentAndPreserveExistingEntriesControlsUpdates()
        {
            MigrationOptions options = CreateOptions();
            MigrationResult dryRun = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath, _scenePath },
                new[] { _scriptPath });
            DeleteUnimportedScript();
            MigrationResult first = MigrationEngine.Execute(BuildSourceModel(), options, dryRun.Plan);
            Assert.That(first.Succeeded, Is.True, string.Join("\n", first.Errors));

            int localeCount = LocalizationEditorSettings.GetLocales().Count();
            int uiEntryCount = CountEntries("UI");
            MigrationResult secondDryRun = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath, _scenePath },
                new[] { _scriptPath });
            MigrationResult second = MigrationEngine.Execute(BuildSourceModel(), options, secondDryRun.Plan);
            Assert.That(second.Succeeded, Is.True, string.Join("\n", second.Errors));

            Assert.That(LocalizationEditorSettings.GetLocales().Count(), Is.EqualTo(localeCount));
            Assert.That(CountEntries("UI"), Is.EqualTo(uiEntryCount));

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath);
            GameObject titleObject = FindChild(prefab.transform, "MigrationTarget/Title").gameObject;
            Assert.That(titleObject.GetComponents<LocalizeStringEvent>().Length, Is.EqualTo(1));
            Assert.That(titleObject.GetComponent<LocalizeStringEvent>().OnUpdateString.GetPersistentEventCount(), Is.EqualTo(1));

            StringTable table = GetTable("UI", "en");
            StringTableEntry entry = table.GetEntry("Menu/Title");
            IList<Comment> comments = entry.GetMetadatas<Comment>();
            Assert.That(comments.Count, Is.EqualTo(1));

            entry.Value = "Manual editor correction";
            EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssets();

            MigrationResult preservedDryRun = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath, _scenePath },
                new[] { _scriptPath });
            MigrationResult preserved = MigrationEngine.Execute(BuildSourceModel(), options, preservedDryRun.Plan);
            Assert.That(preserved.Succeeded, Is.True, string.Join("\n", preserved.Errors));
            Assert.That(GetTable("UI", "en").GetEntry("Menu/Title").Value, Is.EqualTo("Manual editor correction"));

            options.PreserveExistingEntriesOnRerun = false;
            MigrationResult overwriteDryRun = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath, _scenePath },
                new[] { _scriptPath });
            MigrationResult overwritten = MigrationEngine.Execute(BuildSourceModel(), options, overwriteDryRun.Plan);
            Assert.That(overwritten.Succeeded, Is.True, string.Join("\n", overwritten.Errors));
            Assert.That(GetTable("UI", "en").GetEntry("Menu/Title").Value, Is.EqualTo("Title"));
            Assert.That(GetTable("UI", "en").GetEntry("Menu/Title").GetMetadatas<Comment>().Count, Is.EqualTo(1));
        }

        [Test]
        public void Execute_RemoveI2ComponentsAfterMigration_RemovesOnlyMigratedMissingScripts()
        {
            MigrationOptions options = CreateOptions();
            options.RemoveI2ComponentsAfterMigration = true;
            MigrationResult dryRun = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath, _scenePath },
                new[] { _scriptPath });
            DeleteUnimportedScript();

            MigrationResult result = MigrationEngine.Execute(BuildSourceModel(), options, dryRun.Plan);
            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath);
            int missingCount = 0;
            foreach (Transform child in prefab.GetComponentsInChildren<Transform>(true))
            {
                missingCount += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject);
            }

            Assert.That(missingCount, Is.EqualTo(3), "Sprite/orphan I2 components that were skipped for manual review must remain intact.");
        }

        [Test]
        public void Execute_KeepsMissingScriptsAndEmitsInfoWhenRemovalIsDisabled()
        {
            MigrationOptions options = CreateOptions();
            options.RemoveI2ComponentsAfterMigration = false;
            MigrationResult dryRun = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath, _scenePath },
                new[] { _scriptPath });
            DeleteUnimportedScript();

            MigrationResult result = MigrationEngine.Execute(BuildSourceModel(), options, dryRun.Plan);
            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath);
            GameObject titleObject = FindChild(prefab.transform, "MigrationTarget/Title").gameObject;
            Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(titleObject), Is.EqualTo(1));
            Assert.That(result.ManualReviewItems.Any(item =>
                item.Category == ManualReviewCategory.YamlParseFallback &&
                item.Severity == ManualReviewSeverity.Info &&
                item.Details.IndexOf("RemoveI2ComponentsAfterMigration is false", StringComparison.Ordinal) >= 0), Is.True);
        }

        [Test]
        public void RunDryRun_EmitsAllRequiredManualReviewCategories()
        {
            MigrationResult result = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                CreateOptions(),
                new[] { _prefabPath, _scenePath },
                new[] { _scriptPath });

            AssertCategory(result.Plan, ManualReviewCategory.SecondaryTermFontOverride);
            AssertCategory(result.Plan, ManualReviewCategory.CustomCallback);
            AssertCategory(result.Plan, ManualReviewCategory.MissingComponentTarget);
            AssertCategory(result.Plan, ManualReviewCategory.CSharpUsage);
            AssertCategory(result.Plan, ManualReviewCategory.PluralRule);
            AssertCategory(result.Plan, ManualReviewCategory.NestedParameter);
            AssertCategory(result.Plan, ManualReviewCategory.UnsupportedTermType);
            AssertCategory(result.Plan, ManualReviewCategory.UnmappedLanguageCode);
        }

        [Test]
        public void RunDryRun_ConfiguredProjectIsReadOnlyAndWorksWithoutActiveSettings()
        {
            MigrationOptions options = CreateOptions();
            MigrationResult initialDry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { _prefabPath }, new[] { _scriptPath });
            MigrationResult initial = MigrationEngine.Execute(BuildSourceModel(), options, initialDry.Plan);
            Assert.That(initial.Succeeded, Is.True, string.Join("\n", initial.Errors));

            Dictionary<string, byte[]> beforeAssets = SnapshotFiles(FullPath(_tempRoot + "/Generated"));
            string editorBuildSettingsPath = Path.Combine(Directory.GetCurrentDirectory(), "ProjectSettings/EditorBuildSettings.asset");
            byte[] editorBuildSettingsBefore = File.ReadAllBytes(editorBuildSettingsPath);
            object settingsBefore = LocalizationEditorSettings.ActiveLocalizationSettings;

            MigrationResult configuredDry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { _prefabPath }, new[] { _scriptPath });
            Assert.That(configuredDry.Succeeded, Is.True);
            Assert.That(LocalizationEditorSettings.ActiveLocalizationSettings, Is.SameAs(settingsBefore));
            Assert.That(File.ReadAllBytes(editorBuildSettingsPath), Is.EqualTo(editorBuildSettingsBefore).AsCollection);
            AssertFileSnapshotsEqual(beforeAssets, SnapshotFiles(FullPath(_tempRoot + "/Generated")));

            LocalizationEditorSettings.ActiveLocalizationSettings = null;
            MigrationResult noSettingsDry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { _prefabPath }, new[] { _scriptPath });
            Assert.That(noSettingsDry.Plan.Tables.Any(table => table.TableName == "UI" && table.Action == TableActionKind.Reuse), Is.True);
            Assert.That(noSettingsDry.Plan.Entries.Any(entry => entry.TableName == "UI" && entry.EntryKey == "Menu/Title" && entry.Action != EntryActionKind.Add), Is.True);
        }

        [Test]
        public void Execute_PreservesSkippedOrphanAndUnrelatedMissingScriptsSurgically()
        {
            string keepPath = CreateSurgicalPrefab("SurgicalKeep.prefab", 9300);
            string removePath = CreateSurgicalPrefab("SurgicalRemove.prefab", 9600);

            MigrationOptions keepOptions = CreateOptions();
            keepOptions.ScanCSharpScripts = false;
            MigrationResult keepDry = MigrationEngine.RunDryRun(BuildSourceModel(), keepOptions, new[] { keepPath }, null);
            MigrationResult keep = MigrationEngine.Execute(BuildSourceModel(), keepOptions, keepDry.Plan);
            Assert.That(keep.Succeeded, Is.True, string.Join("\n", keep.Errors));
            string keepYaml = File.ReadAllText(FullPath(keepPath));
            Assert.That(keepYaml.Contains("--- !u!114 &9301"), Is.True);
            Assert.That(keepYaml.Contains("--- !u!114 &9302"), Is.True);
            Assert.That(keepYaml.Contains("--- !u!114 &9303"), Is.True);

            MigrationOptions removeOptions = CreateOptions();
            removeOptions.ScanCSharpScripts = false;
            removeOptions.RemoveI2ComponentsAfterMigration = true;
            MigrationResult removeDry = MigrationEngine.RunDryRun(BuildSourceModel(), removeOptions, new[] { removePath }, null);
            MigrationResult remove = MigrationEngine.Execute(BuildSourceModel(), removeOptions, removeDry.Plan);
            Assert.That(remove.Succeeded, Is.True, string.Join("\n", remove.Errors));
            string removeYaml = File.ReadAllText(FullPath(removePath));
            Assert.That(removeYaml.Contains("--- !u!114 &9601"), Is.False, "Only the migrated I2 document may be removed.");
            Assert.That(removeYaml.Contains("--- !u!114 &9602"), Is.True, "Skipped orphan I2 must remain.");
            Assert.That(removeYaml.Contains("--- !u!114 &9603"), Is.True, "Unrelated missing script must remain.");
        }

        [Test]
        public void Execute_NullPlanDriftedOptionsAndDirtyOpenSceneFailBeforeWritingAssets()
        {
            MigrationOptions options = CreateOptions();
            MigrationResult missingPlan = MigrationEngine.Execute(BuildSourceModel(), options);
            Assert.That(missingPlan.Succeeded, Is.False);
            Assert.That(missingPlan.Errors[0], Does.Contain("reviewed dry-run MigrationPlan is required"));
            Assert.That(AssetDatabase.IsValidFolder(_tempRoot + "/Generated"), Is.False);

            MigrationResult dry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { _prefabPath, _scenePath }, new[] { _scriptPath });
            MigrationOptions driftedOptions = CreateOptions();
            driftedOptions.DefaultTableName = "Drifted";
            MigrationResult drifted = MigrationEngine.Execute(BuildSourceModel(), driftedOptions, dry.Plan);
            Assert.That(drifted.Succeeded, Is.False);
            Assert.That(drifted.Errors[0], Does.Contain("options changed after the dry-run preview"));
            Assert.That(AssetDatabase.IsValidFolder(_tempRoot + "/Generated"), Is.False);

            Scene scene = EditorSceneManager.OpenScene(_scenePath, OpenSceneMode.Single);
            try
            {
                new GameObject("Unsaved Dirt");
                EditorSceneManager.MarkSceneDirty(scene);
                Assert.That(SceneManager.GetSceneAt(0).isDirty, Is.True);
                MigrationResult dirtyScene = MigrationEngine.Execute(BuildSourceModel(), options, dry.Plan);
                Assert.That(dirtyScene.Succeeded, Is.False);
                Assert.That(dirtyScene.Errors[0], Does.Contain("Save or discard unsaved changes"));
                Assert.That(AssetDatabase.IsValidFolder(_tempRoot + "/Generated"), Is.False);
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        [Test]
        public void Execute_PreservesEntryCreatedAfterPreviewWhenPreserveRerunIsEnabled()
        {
            MigrationOptions options = CreateOptions();
            MigrationResult dry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { _prefabPath }, new[] { _scriptPath });
            List<string> created = new List<string>();
            LocaleProvisioner.EnsureLocalizationSettings(options, created);
            List<Locale> locales = LocaleProvisioner.ProvisionLocales(dry.Plan, options, created);
            string tablesDirectory = _tempRoot + "/Generated/Tables";
            Directory.CreateDirectory(FullPath(tablesDirectory));
            AssetDatabase.Refresh();
            StringTableCollection collection = LocalizationEditorSettings.CreateStringTableCollection("UI", tablesDirectory, locales);
            StringTable table = collection.GetTable(new LocaleIdentifier("en")) as StringTable;
            if (table == null)
            {
                table = collection.AddNewTable(new LocaleIdentifier("en")) as StringTable;
            }

            table.AddEntry("Menu/Title", "Created after preview");
            EditorUtility.SetDirty(table);
            EditorUtility.SetDirty(collection.SharedData);
            AssetDatabase.SaveAssets();

            MigrationResult result = MigrationEngine.Execute(BuildSourceModel(), options, dry.Plan);
            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));
            Assert.That(GetTable("UI", "en").GetEntry("Menu/Title").Value, Is.EqualTo("Created after preview"));
            Assert.That(result.ManualReviewItems.Any(item => item.Severity == ManualReviewSeverity.Warning && item.Details.Contains("created after the preview")), Is.True);
        }

        [Test]
        public void ScanAndExecute_ResolveSameNamedSiblingsAndNeverLoseDuplicateI2Components()
        {
            string prefabPath = CreateDuplicateSiblingPrefab();
            MigrationOptions options = CreateOptions();
            options.ScanCSharpScripts = false;
            MigrationResult dry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { prefabPath }, null);

            List<PlannedComponentAction> components = dry.Plan.Components.Where(component => component.AssetPath == prefabPath).ToList();
            Assert.That(components.Count, Is.EqualTo(4), "Both I2 components on the multi-component object must survive scan deduplication.");
            Assert.That(components.Select(component => component.ComponentFileId).Distinct().Count(), Is.EqualTo(4));
            Assert.That(components.All(component => component.ComponentFileId != 0 && component.GameObjectFileId != 0), Is.True);
            Assert.That(components.Any(component => component.HasAmbiguousTarget && component.Action == ComponentActionKind.SkipManualReview), Is.True,
                string.Join(" | ", components.Select(component => component.ComponentFileId + ":" + component.TargetComponentType + ":" + component.Action + ":amb=" + component.HasAmbiguousTarget + ":path=" + component.HierarchyIndexPath)));
            Assert.That(components.Count(component => component.Action == ComponentActionKind.Migrate), Is.EqualTo(2));

            MigrationResult result = MigrationEngine.Execute(BuildSourceModel(), options, dry.Plan);
            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Transform first = prefab.transform.GetChild(0);
            Transform second = prefab.transform.GetChild(1);
            Assert.That(first.GetComponent<LocalizeStringEvent>().StringReference.TableEntryReference.Key, Is.EqualTo("Menu/Title"));
            Assert.That(second.GetComponent<LocalizeStringEvent>().StringReference.TableEntryReference.Key, Is.EqualTo("Menu/Subtitle"));
            Transform multi = prefab.transform.GetChild(2);
            Assert.That(multi.GetComponent<LocalizeStringEvent>(), Is.Null, "Colliding duplicate I2 components must be skipped instead of overwriting one another.");
        }

        [Test]
        public void Execute_RepairsWrongLocalizerAndRuntimeOnlyListenerThenRemovesI2OnLaterPass()
        {
            string prefabPath = CreateRepairPrefab();
            MigrationOptions options = CreateOptions();
            options.ScanCSharpScripts = false;
            MigrationResult dry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { prefabPath }, null);
            PlannedComponentAction action = dry.Plan.Components.Single(component => component.AssetPath == prefabPath);
            Assert.That(action.HasExistingLocalizer, Is.True);
            Assert.That(action.ExistingListenerMatchesTarget, Is.False);
            Assert.That(action.Action, Is.EqualTo(ComponentActionKind.Migrate));

            MigrationResult repaired = MigrationEngine.Execute(BuildSourceModel(), options, dry.Plan);
            Assert.That(repaired.Succeeded, Is.True, string.Join("\n", repaired.Errors));
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Text text = prefab.GetComponentInChildren<Text>();
            LocalizeStringEvent localizer = text.GetComponent<LocalizeStringEvent>();
            Assert.That(localizer.StringReference.TableEntryReference.Key, Is.EqualTo("Menu/Title"));
            AssertPersistentStringListener(localizer, text);
            Assert.That(File.ReadAllText(FullPath(prefabPath)).Contains("--- !u!114 &9501"), Is.True);

            options.RemoveI2ComponentsAfterMigration = true;
            MigrationResult cleanupDry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { prefabPath }, null);
            MigrationResult cleanup = MigrationEngine.Execute(BuildSourceModel(), options, cleanupDry.Plan);
            Assert.That(cleanup.Succeeded, Is.True, string.Join("\n", cleanup.Errors));
            Assert.That(File.ReadAllText(FullPath(prefabPath)).Contains("--- !u!114 &9501"), Is.False);
        }

        [Test]
        public void Execute_SkipsUnresolvedSpriteButMigratesSpriteWhenAssetTableEntryExists()
        {
            MigrationOptions options = CreateOptions();
            options.ScanCSharpScripts = false;
            MigrationResult unresolvedDry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { _prefabPath }, null);
            Assert.That(unresolvedDry.Plan.Components.Any(component =>
                component.PrimaryTerm == "Sprites/Icon" && component.Action == ComponentActionKind.SkipManualReview), Is.True);
            MigrationResult unresolved = MigrationEngine.Execute(BuildSourceModel(), options, unresolvedDry.Plan);
            Assert.That(unresolved.Succeeded, Is.True, string.Join("\n", unresolved.Errors));
            GameObject image = FindChild(AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath).transform, "MigrationTarget/Icon").gameObject;
            Assert.That(image.GetComponent<LocalizeSpriteEvent>(), Is.Null);

            CreateSpriteAssetTable(options, unresolvedDry.Plan);
            MigrationResult resolvedDry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { _prefabPath, _scenePath }, null);
            Assert.That(resolvedDry.Plan.Components.Any(component =>
                component.PrimaryTerm == "Sprites/Icon" && component.Action == ComponentActionKind.Migrate), Is.True);
            MigrationResult resolved = MigrationEngine.Execute(BuildSourceModel(), options, resolvedDry.Plan);
            Assert.That(resolved.Succeeded, Is.True, string.Join("\n", resolved.Errors));

            image = FindChild(AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath).transform, "MigrationTarget/Icon").gameObject;
            LocalizeSpriteEvent imageLocalizer = image.GetComponent<LocalizeSpriteEvent>();
            Assert.NotNull(imageLocalizer);
            AssertPersistentSpriteListener(imageLocalizer, image.GetComponent<Image>());

            Scene scene = EditorSceneManager.OpenScene(_scenePath, OpenSceneMode.Single);
            try
            {
                GameObject background = FindChildInScene(scene, "SceneRoot/Background");
                Assert.NotNull(background.GetComponent<LocalizeSpriteEvent>());
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        [Test]
        public void LoadSources_PreservesCallerPrecedenceAndPathOverloadsReturnStructuredMissingFileErrors()
        {
            string zPath = _tempRoot + "/Z.csv";
            string aPath = _tempRoot + "/A.csv";
            File.WriteAllText(FullPath(zPath), "Key,Type,Desc,English [en]\nUI/Menu/Title,Text,,Z wins\n");
            File.WriteAllText(FullPath(aPath), "Key,Type,Desc,English [en]\nUI/Menu/Title,Text,,A loses\n");

            I2SourceModel merged = MigrationEngine.LoadSources(new[] { zPath, aPath, zPath });
            I2TermEntry term;
            Assert.That(merged.TryGetTerm("UI/Menu/Title", out term), Is.True);
            Assert.That(term.GetTranslation(0), Is.EqualTo("Z wins"));
            Assert.That(merged.SourcePaths, Is.EqualTo(new[] { zPath, aPath }).AsCollection);

            string missingPath = _tempRoot + "/Missing.csv";
            MigrationOptions options = CreateOptions();
            MigrationResult dry = MigrationEngine.RunDryRun(new[] { missingPath }, options);
            Assert.That(dry.Succeeded, Is.False);
            Assert.That(dry.Errors[0], Does.Contain(missingPath));
            MigrationResult execute = MigrationEngine.Execute(new[] { missingPath }, options, new MigrationPlan());
            Assert.That(execute.Succeeded, Is.False);
            Assert.That(execute.Errors[0], Does.Contain(missingPath));
        }

        [Test]
        public void Execute_ReusesExistingLocaleAssetCaseInsensitivelyWithoutCreatingDuplicate()
        {
            Locale existing = Locale.CreateLocale(new LocaleIdentifier("en-US"));
            AssetDatabase.CreateAsset(existing, _tempRoot + "/en-US.asset");
            AssetDatabase.SaveAssets();

            I2SourceModel model = new I2SourceModel { SourceName = "CaseLocales", SourceKind = I2SourceKind.Csv };
            model.Languages.Add(new I2LanguageEntry { Name = "English (US)", Code = "en-us" });
            model.Terms.Add(new I2TermEntry
            {
                Term = "UI/Menu/Title",
                TermType = I2TermType.Text,
                HasExplicitTermType = true,
                Translations = new List<string> { "Title" },
                Flags = new List<byte> { 0 }
            });

            MigrationOptions options = CreateOptions();
            options.ScanScenesAndPrefabs = false;
            options.ScanCSharpScripts = false;
            MigrationResult dry = MigrationEngine.RunDryRun(model, options);
            Assert.That(dry.Plan.Locales[0].Action, Is.EqualTo(LocaleActionKind.Reuse));
            MigrationResult result = MigrationEngine.Execute(model, options, dry.Plan);
            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));

            string[] localeGuids = AssetDatabase.FindAssets("t:Locale", new[] { _tempRoot });
            List<Locale> locales = localeGuids.Select(guid => AssetDatabase.LoadAssetAtPath<Locale>(AssetDatabase.GUIDToAssetPath(guid))).Where(locale => locale != null).ToList();
            Assert.That(locales.Count(locale => string.Equals(locale.Identifier.Code, "en-US", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(1));
            Assert.That(File.Exists(FullPath(_tempRoot + "/Generated/Locales/en-us.asset")), Is.False);
        }

        [Test]
        public void Execute_DescriptionOnlyEditUpdatesExistingCommentInPlace()
        {
            MigrationOptions options = CreateOptions();
            options.PreserveExistingEntriesOnRerun = false;
            MigrationResult initialDry = MigrationEngine.RunDryRun(BuildSourceModel(), options, null, null);
            Assert.That(MigrationEngine.Execute(BuildSourceModel(), options, initialDry.Plan).Succeeded, Is.True);

            I2SourceModel edited = BuildSourceModel();
            I2TermEntry score;
            Assert.That(edited.TryGetTerm("UI/HUD/Score", out score), Is.True);
            score.Description = "Updated score description";
            MigrationResult editedDry = MigrationEngine.RunDryRun(edited, options, null, null);
            PlannedEntryAction planned = editedDry.Plan.Entries.First(entry => entry.EntryKey == "HUD/Score" && entry.LocaleCode == "en");
            Assert.That(planned.Action, Is.EqualTo(EntryActionKind.Update));

            MigrationResult result = MigrationEngine.Execute(edited, options, editedDry.Plan);
            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));
            StringTableEntry entry = GetTable("UI", "en").GetEntry("HUD/Score");
            IList<Comment> comments = entry.GetMetadatas<Comment>();
            Assert.That(comments.Count, Is.EqualTo(1));
            Assert.That(comments[0].CommentText, Is.EqualTo("Updated score description"));
        }

        [Test]
        public void Execute_UnresolvedPluralEntryKeepsDependentI2ComponentAndMigratesSiblings()
        {
            string prefabPath = CreatePluralContractPrefab();

            I2SourceModel model = new I2SourceModel
            {
                SourceName = "PluralContract",
                SourcePath = "Assets/PluralContract.asset",
                SourceKind = I2SourceKind.YamlAsset
            };
            model.Languages.Add(new I2LanguageEntry { Name = "English", Code = "en" });
            model.Languages.Add(new I2LanguageEntry { Name = "Japanese", Code = "ja" });
            model.Languages.Add(new I2LanguageEntry { Name = "French", Code = "fr" });

            model.Terms.Add(new I2TermEntry
            {
                Term = "UI/AppleCount",
                TermType = I2TermType.Text,
                HasExplicitTermType = true,
                Translations = new List<string>
                {
                    "{[COUNT]} [i2p_One] apple [i2p_Other] apples",
                    "{[COUNT]} [i2p_Other] りんご",
                    "{[COUNT]} pommes"
                }
            });
            model.Terms.Add(new I2TermEntry
            {
                Term = "UI/Title",
                TermType = I2TermType.Text,
                HasExplicitTermType = true,
                Translations = new List<string> { "Title", "タイトル", "Titre" }
            });

            MigrationOptions options = CreateOptions();
            options.ScanCSharpScripts = false;
            options.PreserveExistingEntriesOnRerun = false;
            options.RemoveI2ComponentsAfterMigration = true;

            MigrationResult dryRun = MigrationEngine.RunDryRun(model, options, new[] { prefabPath }, null);
            Assert.That(dryRun.Succeeded, Is.True, string.Join("\n", dryRun.Errors));
            Assert.That(dryRun.Plan.Summary.EntriesSkipManualReview, Is.EqualTo(2));
            Assert.That(
                dryRun.Plan.Entries.Single(entry => entry.EntryKey == "AppleCount" && entry.LocaleCode == "en").Action,
                Is.EqualTo(EntryActionKind.SkipManualReview));
            Assert.That(
                dryRun.Plan.Entries.Single(entry => entry.EntryKey == "AppleCount" && entry.LocaleCode == "fr").Action,
                Is.EqualTo(EntryActionKind.Add));
            Assert.That(
                dryRun.Plan.Components.Single(component => component.PrimaryTerm == "UI/AppleCount").Action,
                Is.EqualTo(ComponentActionKind.SkipManualReview));
            Assert.That(
                dryRun.Plan.Components.Single(component => component.PrimaryTerm == "UI/Title").Action,
                Is.EqualTo(ComponentActionKind.Migrate));

            List<string> created = new List<string>();
            LocaleProvisioner.EnsureLocalizationSettings(options, created);
            List<Locale> locales = LocaleProvisioner.ProvisionLocales(dryRun.Plan, options, created);
            string tablesDirectory = _tempRoot + "/Generated/Tables";
            Directory.CreateDirectory(FullPath(tablesDirectory));
            AssetDatabase.Refresh();
            StringTableCollection collection = LocalizationEditorSettings.CreateStringTableCollection("UI", tablesDirectory, locales);
            StringTable englishTable = collection.GetTable(new LocaleIdentifier("en")) as StringTable;
            if (englishTable == null)
            {
                englishTable = collection.AddNewTable(new LocaleIdentifier("en")) as StringTable;
            }

            StringTableEntry existing = englishTable.AddEntry("AppleCount", "{[COUNT]} existing smart string");
            existing.IsSmart = true;
            EditorUtility.SetDirty(englishTable);
            EditorUtility.SetDirty(collection.SharedData);
            AssetDatabase.SaveAssets();

            MigrationResult result = MigrationEngine.Execute(model, options, dryRun.Plan);
            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));

            StringTableEntry untouched = GetTable("UI", "en").GetEntry("AppleCount");
            Assert.NotNull(untouched);
            Assert.That(untouched.Value, Is.EqualTo("{[COUNT]} existing smart string"));
            Assert.That(untouched.IsSmart, Is.True, "A preexisting Smart String must stay untouched when its plural entry is held for review.");

            StringTableEntry frenchEntry = GetTable("UI", "fr").GetEntry("AppleCount");
            Assert.NotNull(frenchEntry);
            Assert.That(frenchEntry.Value, Is.EqualTo("{COUNT} pommes"));
            Assert.That(frenchEntry.IsSmart, Is.True, "Valid non-plural sibling entries should still convert to Smart Strings.");
            Assert.That(GetTable("UI", "en").GetEntry("Title").Value, Is.EqualTo("Title"));
            Assert.That(GetTable("UI", "fr").GetEntry("Title").Value, Is.EqualTo("Titre"));
            Assert.That(GetTable("UI", "ja").GetEntry("AppleCount"), Is.Null, "A missing plural entry must not be added.");

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            GameObject appleObject = FindChild(prefab.transform, "PluralContract/Apple").gameObject;
            Assert.That(appleObject.GetComponent<LocalizeStringEvent>(), Is.Null);
            Assert.That(
                GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(appleObject),
                Is.EqualTo(1),
                "The dependent I2 component must stay intact while its plural entry needs review.");

            GameObject titleObject = FindChild(prefab.transform, "PluralContract/Title").gameObject;
            LocalizeStringEvent titleLocalizer = titleObject.GetComponent<LocalizeStringEvent>();
            Assert.NotNull(titleLocalizer);
            Assert.That(titleLocalizer.StringReference.TableEntryReference.Key, Is.EqualTo("Title"));
            AssertPersistentStringListener(titleLocalizer, titleObject.GetComponent<Text>());
            Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(titleObject), Is.EqualTo(0));
        }

        [Test]
        public void UnityLocalizationSnapshot_BrokenTableReferenceInCollection_DoesNotDirtyCollection()
        {
            MigrationOptions options = CreateOptions();
            List<string> created = new List<string>();
            MigrationResult dry = MigrationEngine.RunDryRun(BuildSourceModel(), options, null, null);
            List<Locale> locales = LocaleProvisioner.ProvisionLocales(dry.Plan, options, created);
            string tablesDir = _tempRoot + "/Generated/Tables";
            Directory.CreateDirectory(FullPath(tablesDir));
            AssetDatabase.Refresh();

            StringTableCollection collection = LocalizationEditorSettings.CreateStringTableCollection("UI", tablesDir, locales);
            AssetDatabase.SaveAssets();

            string englishTablePath = tablesDir + "/UI_en.asset";
            if (AssetDatabase.DeleteAsset(englishTablePath))
            {
                AssetDatabase.Refresh();
            }

            EditorUtility.ClearDirty(collection);
            Assert.That(EditorUtility.IsDirty(collection), Is.False);

            UnityLocalizationSnapshot snapshot = new UnityLocalizationSnapshot();
            Assert.That(snapshot.HasStringTableCollection("UI"), Is.True);
            string val;
            bool smart;
            Assert.That(snapshot.TryGetStringEntry("UI", "en", "Menu/Title", out val, out smart), Is.False);
            Assert.That(EditorUtility.IsDirty(collection), Is.False,
                "Snapshot must not call collection.Tables (which runs RemoveBrokenTables + SetDirty) during dry run.");
        }

        [Test]
        public void UnityLocalizationSnapshot_AssetTableRequiresLocalizedEntryGuidNotJustSharedKey()
        {
            MigrationOptions options = CreateOptions();
            List<string> created = new List<string>();
            MigrationResult dry = MigrationEngine.RunDryRun(BuildSourceModel(), options, null, null);
            List<Locale> locales = LocaleProvisioner.ProvisionLocales(dry.Plan, options, created);
            string assetDir = _tempRoot + "/Generated/AssetTables";
            Directory.CreateDirectory(FullPath(assetDir));
            AssetDatabase.Refresh();

            AssetTableCollection collection = LocalizationEditorSettings.CreateAssetTableCollection("Sprites", assetDir, locales);
            collection.SharedData.AddKey("Icon");
            EditorUtility.SetDirty(collection.SharedData);
            AssetDatabase.SaveAssets();

            UnityLocalizationSnapshot snapshot = new UnityLocalizationSnapshot();
            Assert.That(snapshot.HasAssetTableEntry("Sprites", "Icon"), Is.False,
                "A SharedData key with no populated locale AssetTable entry must not resolve Sprite components.");

            Texture2D texture = new Texture2D(1, 1);
            texture.SetPixel(0, 0, Color.white);
            texture.Apply();
            AssetDatabase.CreateAsset(texture, assetDir + "/SpriteTex.asset");
            collection.AddAssetToTable(new LocaleIdentifier("en"), "Icon", texture);
            AssetDatabase.SaveAssets();

            UnityLocalizationSnapshot refreshed = new UnityLocalizationSnapshot();
            Assert.That(refreshed.HasAssetTableEntry("Sprites", "Icon"), Is.True);
        }

        [Test]
        public void Execute_PrefabPreservesMissingScriptWithValidFileGuidAndInvalidScriptFileId()
        {
            string prefabPath = _tempRoot + "/ValidGuidInvalidFileId.prefab";
            GameObject root = new GameObject("Root");
            GameObject target = CreateChild<Text>(root.transform, "Label").gameObject;
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            UnityEngine.Object.DestroyImmediate(root);

            string stubAssetPath = _tempRoot + "/StubHolder.asset";
            SyntheticLocalizeStubAsset stubHolder = ScriptableObject.CreateInstance<SyntheticLocalizeStubAsset>();
            AssetDatabase.CreateAsset(stubHolder, stubAssetPath);
            AssetDatabase.SaveAssets();
            string validGuid = AssetDatabase.AssetPathToGUID(stubAssetPath);
            Assert.That(string.IsNullOrEmpty(validGuid), Is.False);

            InjectI2Components(prefabPath, new[]
            {
                new InjectionSpec("Label", 9701, "UI/Menu/Title", string.Empty, false)
            });

            string fullPath = FullPath(prefabPath);
            string yaml = File.ReadAllText(fullPath);
            string targetGoId = FindGameObjectFileId(yaml, "Label");
            Assert.NotNull(targetGoId);
            yaml = Regex.Replace(
                yaml,
                "(?ms)(^--- !u!1 &" + Regex.Escape(targetGoId) + "\\r?\\n.*?^  m_Component:\\r?\\n)",
                "$1  - component: {fileID: 9702}\n");
            yaml +=
                "--- !u!114 &9702\n" +
                "MonoBehaviour:\n" +
                "  m_ObjectHideFlags: 0\n" +
                "  m_CorrespondingSourceObject: {fileID: 0}\n" +
                "  m_PrefabInstance: {fileID: 0}\n" +
                "  m_PrefabAsset: {fileID: 0}\n" +
                "  m_GameObject: {fileID: " + targetGoId + "}\n" +
                "  m_Enabled: 1\n" +
                "  m_EditorHideFlags: 0\n" +
                "  m_Script: {fileID: 9999999, guid: " + validGuid + ", type: 3}\n" +
                "  m_Name: \n" +
                "  m_EditorClassIdentifier: \n" +
                "  unrelatedValue: 42\n";
            File.WriteAllText(fullPath, yaml, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceUpdate);

            MigrationOptions options = CreateOptions();
            options.ScanCSharpScripts = false;
            options.RemoveI2ComponentsAfterMigration = true;
            MigrationResult dry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { prefabPath }, null);
            MigrationResult result = MigrationEngine.Execute(BuildSourceModel(), options, dry.Plan);
            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));

            string afterYaml = File.ReadAllText(fullPath);
            Assert.That(afterYaml.Contains("--- !u!114 &9701"), Is.False, "Migrated I2 component must be removed.");
            Assert.That(afterYaml.Contains("--- !u!114 &9702"), Is.True,
                "Missing script with valid file GUID and invalid script fileID must still be preserved.");
            Assert.That(afterYaml.Contains("{fileID: 9702}"), Is.True,
                "GameObject m_Component reference for preserved missing script 9702 must remain intact.");
        }

        [Test]
        public void Execute_MissingNonZeroLiveComponentFileId_DoesNotTouchSiblingWithSameTerm()
        {
            long[] fileIds = { 100L, 9802L, 9803L };
            bool[] i2Shapes = { false, true, true };
            string[] terms = { string.Empty, "UI/Menu/Title", "UI/Menu/Title" };

            PlannedComponentAction staleAction = new PlannedComponentAction
            {
                AssetPath = _tempRoot + "/NonExistent.prefab",
                HierarchyPath = "LiveHost",
                GameObjectFileId = 10L,
                ComponentFileId = 9899L,
                PrimaryTerm = "UI/Menu/Title",
                ScanSource = ComponentScanSource.SerializedObject
            };

            int resolvedMissing = ComponentMigrator.ResolveI2ComponentIndex(
                3,
                delegate (int i) { return false; },
                delegate (int i) { return fileIds[i]; },
                delegate (int i) { return i2Shapes[i]; },
                delegate (int i) { return terms[i]; },
                staleAction,
                string.Empty);
            Assert.That(resolvedMissing, Is.EqualTo(-1),
                "A non-zero ComponentFileId that no longer resolves must never fall back to another live I2 sibling sharing the same mTerm.");

            PlannedComponentAction exactAction = new PlannedComponentAction
            {
                ComponentFileId = 9802L,
                PrimaryTerm = "UI/Menu/Title"
            };
            int resolvedExact = ComponentMigrator.ResolveI2ComponentIndex(
                3,
                delegate (int i) { return false; },
                delegate (int i) { return fileIds[i]; },
                delegate (int i) { return i2Shapes[i]; },
                delegate (int i) { return terms[i]; },
                exactAction,
                string.Empty);
            Assert.That(resolvedExact, Is.EqualTo(1));

            PlannedComponentAction zeroIdAmbiguous = new PlannedComponentAction
            {
                ComponentFileId = 0L,
                PrimaryTerm = "UI/Menu/Title"
            };
            Assert.That(
                ComponentMigrator.ResolveI2ComponentIndex(
                    3,
                    delegate (int i) { return false; },
                    delegate (int i) { return fileIds[i]; },
                    delegate (int i) { return i2Shapes[i]; },
                    delegate (int i) { return terms[i]; },
                    zeroIdAmbiguous,
                    string.Empty),
                Is.EqualTo(-1));

            terms[2] = "UI/Menu/Subtitle";
            Assert.That(
                ComponentMigrator.ResolveI2ComponentIndex(
                    3,
                    delegate (int i) { return false; },
                    delegate (int i) { return fileIds[i]; },
                    delegate (int i) { return i2Shapes[i]; },
                    delegate (int i) { return terms[i]; },
                    zeroIdAmbiguous,
                    string.Empty),
                Is.EqualTo(1));

            string shiftedSlotYaml =
                "--- !u!1 &10\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 100}\n" +
                "  - component: {fileID: 9899}\n" +
                "  - component: {fileID: 9803}\n";
            Assert.That(
                ComponentMigrator.ResolveI2ComponentIndex(
                    3,
                    delegate (int i) { return false; },
                    delegate (int i) { return fileIds[i]; },
                    delegate (int i) { return i2Shapes[i]; },
                    delegate (int i) { return terms[i]; },
                    staleAction,
                    shiftedSlotYaml),
                Is.EqualTo(-1),
                "A YAML slot whose live component has a different persistent fileID must never be matched.");

            string siblingScenePath = _tempRoot + "/StaleNonZeroSibling.unity";
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject host = new GameObject("SiblingHost");
            host.AddComponent<Text>();
            EditorSceneManager.SaveScene(scene, siblingScenePath);

            InjectI2Components(siblingScenePath, new[]
            {
                new InjectionSpec("SiblingHost", 9802, "UI/Menu/Title", string.Empty, false)
            });
            AssetDatabase.ImportAsset(siblingScenePath, ImportAssetOptions.ForceUpdate);

            string siblingYaml = File.ReadAllText(FullPath(siblingScenePath));
            long hostGoId = long.Parse(FindGameObjectFileId(siblingYaml, "SiblingHost"));

            MigrationPlan manualPlan = new MigrationPlan();
            manualPlan.Components.Add(new PlannedComponentAction
            {
                AssetPath = siblingScenePath,
                HierarchyPath = "SiblingHost",
                HierarchyIndexPath = "0",
                GameObjectFileId = hostGoId,
                ComponentFileId = 9899,
                PrimaryTerm = "UI/Menu/Title",
                TargetComponentType = TargetComponentKind.LegacyText,
                TargetLocalizerType = LocalizerComponentKind.LocalizeStringEvent,
                TargetTableName = "UI",
                TargetEntryKey = "Menu/Title",
                ScanSource = ComponentScanSource.SerializedObject,
                Action = ComponentActionKind.Migrate
            });

            MigrationOptions removeOptions = CreateOptions();
            removeOptions.RemoveI2ComponentsAfterMigration = true;
            List<string> mutatedAssets = new List<string>();
            List<ManualReviewItem> runtimeReviews = new List<ManualReviewItem>();
            int modifiedComponents;
            ComponentMigrator.MigrateComponents(
                manualPlan,
                removeOptions,
                mutatedAssets,
                runtimeReviews,
                out modifiedComponents);

            string afterSceneYaml = File.ReadAllText(FullPath(siblingScenePath));
            Assert.That(afterSceneYaml.Contains("--- !u!114 &9802"), Is.True,
                "A stale non-zero SerializedObject ID must not remove a sibling I2 component with the same term.");
            Assert.That(runtimeReviews.Any(item =>
                item.Category == ManualReviewCategory.YamlParseFallback &&
                item.Severity == ManualReviewSeverity.Warning), Is.True);
        }

        [Test]
        public void Execute_RefusesComponentWhoseTermChangedOnDiskAfterPreview()
        {
            MigrationOptions options = CreateOptions();
            options.RemoveI2ComponentsAfterMigration = true;

            MigrationResult dry = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath },
                null);
            Assert.That(dry.Succeeded, Is.True, string.Join("\n", dry.Errors));
            PlannedComponentAction titleAction = dry.Plan.Components.Single(component =>
                component.AssetPath == _prefabPath &&
                component.PrimaryTerm == "UI/Menu/Title" &&
                component.TargetLocalizerType == LocalizerComponentKind.LocalizeStringEvent);
            Assert.That(titleAction.Action, Is.EqualTo(ComponentActionKind.Migrate));

            string prefabFullPath = FullPath(_prefabPath);
            string editedYaml = File.ReadAllText(prefabFullPath)
                .Replace("mTerm: UI/Menu/Title", "mTerm: UI/Menu/Renamed");
            File.WriteAllText(prefabFullPath, editedYaml, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(_prefabPath, ImportAssetOptions.ForceUpdate);

            MigrationResult result = MigrationEngine.Execute(BuildSourceModel(), options, dry.Plan);

            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));
            string afterYaml = File.ReadAllText(prefabFullPath);
            Assert.That(afterYaml.Contains("--- !u!114 &9101"), Is.True,
                "A term edit after the preview must keep the I2 component in place.");
            Assert.That(result.ManualReviewItems.Any(item =>
                item.Category == ManualReviewCategory.MissingComponentTarget &&
                item.Severity == ManualReviewSeverity.ActionRequired &&
                item.Details.Contains("expected 'UI/Menu/Title', found 'UI/Menu/Renamed'")), Is.True,
                "A term edit after the preview must produce one action-required review item.");

            GameObject contents = PrefabUtility.LoadPrefabContents(_prefabPath);
            try
            {
                Transform title = FindChild(contents.transform, "MigrationTarget/Title");
                Assert.That(title.GetComponent<LocalizeStringEvent>(), Is.Null,
                    "No localizer may be wired when the I2 term changed after the preview.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        [Test]
        public void Execute_RefusesComponentWhoseYamlTermWasClearedToEmptyAfterPreview()
        {
            MigrationOptions options = CreateOptions();
            options.RemoveI2ComponentsAfterMigration = true;

            MigrationResult dry = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath },
                null);
            Assert.That(dry.Succeeded, Is.True, string.Join("\n", dry.Errors));
            PlannedComponentAction titleAction = dry.Plan.Components.Single(component =>
                component.AssetPath == _prefabPath &&
                component.PrimaryTerm == "UI/Menu/Title" &&
                component.TargetLocalizerType == LocalizerComponentKind.LocalizeStringEvent);
            Assert.That(titleAction.Action, Is.EqualTo(ComponentActionKind.Migrate));

            string prefabFullPath = FullPath(_prefabPath);
            string editedYaml = File.ReadAllText(prefabFullPath)
                .Replace("mTerm: UI/Menu/Title", "mTerm:");
            File.WriteAllText(prefabFullPath, editedYaml, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(_prefabPath, ImportAssetOptions.ForceUpdate);

            MigrationResult result = MigrationEngine.Execute(BuildSourceModel(), options, dry.Plan);

            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));
            string afterYaml = File.ReadAllText(prefabFullPath);
            Assert.That(afterYaml.Contains("--- !u!114 &9101"), Is.True,
                "Clearing mTerm to empty in YAML after preview must keep the I2 component in place.");
            Assert.That(result.ManualReviewItems.Any(item =>
                item.Category == ManualReviewCategory.MissingComponentTarget &&
                item.Severity == ManualReviewSeverity.ActionRequired &&
                item.Details.Contains("expected 'UI/Menu/Title', found ''")), Is.True,
                "Clearing mTerm to empty in YAML after preview must emit an ActionRequired drift review.");

            GameObject contents = PrefabUtility.LoadPrefabContents(_prefabPath);
            try
            {
                Transform title = FindChild(contents.transform, "MigrationTarget/Title");
                Assert.That(title.GetComponent<LocalizeStringEvent>(), Is.Null,
                    "No localizer may be wired when the I2 YAML term was cleared to empty after preview.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        [Test]
        public void Execute_AllowsUnchangedCrlfYamlComponentAndRefusesClearedCrlfYamlTerm()
        {
            MigrationOptions options = CreateOptions();
            options.RemoveI2ComponentsAfterMigration = true;

            string prefabFullPath = FullPath(_prefabPath);
            string crlfYaml = File.ReadAllText(prefabFullPath)
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Replace("\n", "\r\n");
            File.WriteAllText(prefabFullPath, crlfYaml, new UTF8Encoding(false));
            Assert.That(File.ReadAllText(prefabFullPath).Contains("\r\n"), Is.True);
            AssetDatabase.ImportAsset(_prefabPath, ImportAssetOptions.ForceUpdate);

            MigrationResult dry = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { _prefabPath },
                null);
            Assert.That(dry.Succeeded, Is.True, string.Join("\n", dry.Errors));

            MigrationResult result = MigrationEngine.Execute(BuildSourceModel(), options, dry.Plan);
            Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors));
            Assert.That(result.CreatedLocaleAssets.Count, Is.EqualTo(3),
                "CreatedLocaleAssets must report the 3 Locale assets only, excluding LocalizationSettings.asset.");
            Assert.That(result.CreatedLocaleAssets.All(path => !path.EndsWith("LocalizationSettings.asset", StringComparison.OrdinalIgnoreCase)), Is.True);
            Assert.That(result.ManualReviewItems.Any(item =>
                item.Category == ManualReviewCategory.MissingComponentTarget &&
                item.Details.Contains("fileID 9101")), Is.False,
                "An unchanged CRLF mTerm must never trigger a false drift refusal.");

            string afterCrlfYaml = File.ReadAllText(prefabFullPath);
            Assert.That(afterCrlfYaml.Contains("--- !u!114 &9101"), Is.False,
                "An unchanged CRLF component must still be removed after wiring when removal is enabled.");

            GameObject contents = PrefabUtility.LoadPrefabContents(_prefabPath);
            try
            {
                Transform title = FindChild(contents.transform, "MigrationTarget/Title");
                Assert.That(title.GetComponent<LocalizeStringEvent>(), Is.Not.Null,
                    "An unchanged CRLF component must wire LocalizeStringEvent normally.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }

            string clearedPrefabPath = _tempRoot + "/ClearedCrlfTarget.prefab";
            GameObject clearedRoot = new GameObject("ClearedCrlfTarget");
            try
            {
                CreateChild<TextMeshPro>(clearedRoot.transform, "Title");
                PrefabUtility.SaveAsPrefabAsset(clearedRoot, clearedPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(clearedRoot);
            }

            InjectI2Components(clearedPrefabPath, new[]
            {
                new InjectionSpec("Title", 9201, "UI/Menu/Title", string.Empty, false)
            });

            string clearedFullPath = FullPath(clearedPrefabPath);
            string clearedCrlfYaml = File.ReadAllText(clearedFullPath)
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Replace("\n", "\r\n");
            File.WriteAllText(clearedFullPath, clearedCrlfYaml, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(clearedPrefabPath, ImportAssetOptions.ForceUpdate);

            MigrationResult clearedDry = MigrationEngine.RunDryRun(
                BuildSourceModel(),
                options,
                new[] { clearedPrefabPath },
                null);
            Assert.That(clearedDry.Succeeded, Is.True, string.Join("\n", clearedDry.Errors));

            string mutatedCrlfYaml = File.ReadAllText(clearedFullPath)
                .Replace("mTerm: UI/Menu/Title\r\n", "mTerm:\r\n");
            Assert.That(mutatedCrlfYaml.Contains("mTerm:\r\n"), Is.True);
            File.WriteAllText(clearedFullPath, mutatedCrlfYaml, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(clearedPrefabPath, ImportAssetOptions.ForceUpdate);

            MigrationResult clearedResult = MigrationEngine.Execute(BuildSourceModel(), options, clearedDry.Plan);
            Assert.That(clearedResult.Succeeded, Is.True, string.Join("\n", clearedResult.Errors));
            Assert.That(File.ReadAllText(clearedFullPath).Contains("--- !u!114 &9201"), Is.True,
                "Clearing mTerm to empty in CRLF YAML must keep the I2 component in place.");
            Assert.That(clearedResult.ManualReviewItems.Any(item =>
                item.Category == ManualReviewCategory.MissingComponentTarget &&
                item.Severity == ManualReviewSeverity.ActionRequired &&
                item.Details.Contains("expected 'UI/Menu/Title', found ''")), Is.True,
                "Clearing mTerm to empty in CRLF YAML must emit an ActionRequired drift review.");

            GameObject clearedContents = PrefabUtility.LoadPrefabContents(clearedPrefabPath);
            try
            {
                Transform title = FindChild(clearedContents.transform, "ClearedCrlfTarget/Title");
                Assert.That(title.GetComponent<LocalizeStringEvent>(), Is.Null,
                    "No localizer may be wired when the CRLF YAML term was cleared to empty after preview.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(clearedContents);
            }
        }

        [Test]
        public void Execute_ReportOutputDirectoryPointsAtFile_FailsBeforeWritingAssets()
        {
            Directory.CreateDirectory(_reportDirectory);
            string blockingFile = Path.Combine(_reportDirectory, "blocker.txt");
            File.WriteAllText(blockingFile, "not a directory");

            MigrationOptions options = CreateOptions();
            options.ReportOutputDirectory = blockingFile;

            MigrationResult dry = MigrationEngine.RunDryRun(BuildSourceModel(), options, new[] { _prefabPath }, null);
            Assert.That(dry.Succeeded, Is.True, string.Join("\n", dry.Errors));

            MigrationResult result = MigrationEngine.Execute(BuildSourceModel(), options, dry.Plan);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Errors.Any(error => error.Contains("existing file")), Is.True,
                string.Join("\n", result.Errors));
            Assert.That(result.CreatedLocaleAssets, Is.Empty);
            Assert.That(result.CreatedTableAssets, Is.Empty);
            Assert.That(Directory.Exists(FullPath(options.OutputDirectory)), Is.False,
                "The report-path preflight must run before any locale or table asset is created.");
        }

        [Test]
        public void ScanAssets_RejectsAssetSearchRootOutsideAssets()
        {
            string outsideName = "LocSuiteOutside_" + Guid.NewGuid().ToString("N");
            string outsideRoot = Path.Combine(Directory.GetCurrentDirectory(), outsideName);
            Directory.CreateDirectory(outsideRoot);
            File.WriteAllText(Path.Combine(outsideRoot, "Outside.prefab"), "not a real prefab");

            try
            {
                string rejectedRoot = "Assets/../" + outsideName;
                MigrationOptions options = CreateOptions();
                options.AssetSearchRoots = new List<string> { rejectedRoot };

                ScenePrefabScanResult rejected = ScenePrefabScanner.ScanAssets(options);

                Assert.That(rejected.Components, Is.Empty);
                Assert.That(rejected.ManualReviewItems.Any(item =>
                    item.Category == ManualReviewCategory.InvalidConfiguration &&
                    item.Severity == ManualReviewSeverity.ActionRequired &&
                    item.OriginalValue == rejectedRoot), Is.True);

                options.AssetSearchRoots = new List<string> { _tempRoot };
                ScenePrefabScanResult valid = ScenePrefabScanner.ScanAssets(options);
                Assert.That(valid.ManualReviewItems.Any(item =>
                    item.Category == ManualReviewCategory.InvalidConfiguration), Is.False);
            }
            finally
            {
                if (Directory.Exists(outsideRoot))
                {
                    Directory.Delete(outsideRoot, true);
                }
            }
        }

        [Test]
        public void RunDryRun_MultiSourceAttributesPluralReviewToSecondSource()
        {
            string sourceDirectory = Path.Combine(
                Path.GetTempPath(),
                "LocSuiteMultiSource_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sourceDirectory);
            string firstSource = Path.Combine(sourceDirectory, "first.csv");
            string secondSource = Path.Combine(sourceDirectory, "second.csv");
            File.WriteAllText(firstSource, "Key,English [en]\nDialogue/AppleCount,\n");
            File.WriteAllText(
                secondSource,
                "Key,English [en]\nDialogue/AppleCount,{[COUNT]} [i2p_One] apple [i2p_Other] apples\n");

            try
            {
                MigrationOptions options = CreateOptions();
                options.ScanScenesAndPrefabs = false;
                options.ScanCSharpScripts = false;
                options.ReportOutputDirectory = string.Empty;

                MigrationResult dry = MigrationEngine.RunDryRun(new[] { firstSource, secondSource }, options);

                Assert.That(dry.Succeeded, Is.True, string.Join("\n", dry.Errors));
                ManualReviewItem pluralReview = dry.Plan.ManualReviewItems.Single(item =>
                    item.Category == ManualReviewCategory.PluralRule &&
                    item.TermKey == "Dialogue/AppleCount");
                Assert.That(pluralReview.SourcePath, Is.EqualTo(secondSource));
            }
            finally
            {
                if (Directory.Exists(sourceDirectory))
                {
                    Directory.Delete(sourceDirectory, true);
                }
            }
        }

        private MigrationOptions CreateOptions()
        {
            return new MigrationOptions
            {
                OutputDirectory = _tempRoot + "/Generated",
                AssetSearchRoots = new List<string> { _tempRoot },
                ScanScenesAndPrefabs = true,
                ScanCSharpScripts = true,
                ReportOutputDirectory = _reportDirectory,
                PreserveExistingEntriesOnRerun = true,
                RemoveI2ComponentsAfterMigration = false
            };
        }

        private static I2SourceModel BuildSourceModel()
        {
            I2SourceModel model = new I2SourceModel
            {
                SourceName = "SyntheticIntegration",
                SourcePath = "Assets/SyntheticIntegration.asset",
                SourceKind = I2SourceKind.YamlAsset
            };
            model.Languages.Add(new I2LanguageEntry { Name = "English", Code = "en" });
            model.Languages.Add(new I2LanguageEntry { Name = "Japanese", Code = "ja" });
            model.Languages.Add(new I2LanguageEntry { Name = "French", Code = "fr" });
            model.Languages.Add(new I2LanguageEntry { Name = "Unknown Tongue", Code = string.Empty, HasExplicitCode = false });

            AddTextTerm(model, "UI/Menu/Title", "Title", "タイトル", "Titre", string.Empty, "Title label");
            AddTextTerm(model, "UI/Menu/Subtitle", "Subtitle", "サブタイトル", "Sous-titre", string.Empty, string.Empty);
            AddTextTerm(model, "UI/HUD/Score", "Score: {[SCORE]}", "スコア: {[SCORE]}", "Score: {[SCORE]}", string.Empty, "Score label");
            AddTextTerm(model, "Dialogue/AppleCount", "{[COUNT]} [i2p_One] apple [i2p_Other] apples", string.Empty, string.Empty, string.Empty, string.Empty);
            AddTextTerm(model, "Dialogue/Nested", "Nested {[{[INNER]}]} value", string.Empty, string.Empty, string.Empty, string.Empty);
            AddTerm(model, "Sprites/Icon", I2TermType.Sprite, "Icon", string.Empty, string.Empty, string.Empty, string.Empty);
            AddTerm(model, "Sprites/Background", I2TermType.Sprite, "Background", string.Empty, string.Empty, string.Empty, string.Empty);
            AddTerm(model, "UI/Orphan/Text", I2TermType.Text, "Orphan", string.Empty, string.Empty, string.Empty, string.Empty);
            return model;
        }

        private static void AddTextTerm(
            I2SourceModel model,
            string term,
            string en,
            string ja,
            string fr,
            string unknown,
            string description)
        {
            AddTerm(model, term, I2TermType.Text, en, ja, fr, unknown, description);
        }

        private static void AddTerm(
            I2SourceModel model,
            string term,
            I2TermType type,
            string en,
            string ja,
            string fr,
            string unknown,
            string description)
        {
            model.Terms.Add(new I2TermEntry
            {
                Term = term,
                TermType = type,
                HasExplicitTermType = true,
                Description = description ?? string.Empty,
                Translations = new List<string> { en ?? string.Empty, ja ?? string.Empty, fr ?? string.Empty, unknown ?? string.Empty },
                TranslationsTouch = new List<string> { string.Empty, string.Empty, string.Empty, string.Empty },
                Flags = new List<byte> { 0, 0, 0, 0 },
                SourceOrigin = "test"
            });
        }

        private void CreateTmpSettingsFixture()
        {
            string resourcesDirectory = Path.Combine(FullPath(_tempRoot), "Resources");
            Directory.CreateDirectory(resourcesDirectory);
            AssetDatabase.Refresh();

            Texture2D atlas = new Texture2D(1, 1, TextureFormat.Alpha8, false);
            atlas.name = "SyntheticFontAtlas";
            atlas.SetPixel(0, 0, Color.white);
            atlas.Apply();

            Shader sdfShader = Shader.Find("TextMeshPro/Mobile/Distance Field")
                ?? Shader.Find("UI/Default")
                ?? Shader.Find("Hidden/Internal-Colored");
            Material fontMaterial = new Material(sdfShader);
            fontMaterial.name = "SyntheticFontMaterial";
            fontMaterial.SetTexture("_MainTex", atlas);

            TMP_FontAsset fontAsset = ScriptableObject.CreateInstance<TMP_FontAsset>();
            fontAsset.name = "SyntheticFont";
            fontAsset.atlasPopulationMode = AtlasPopulationMode.Static;
            fontAsset.atlasTextures = new[] { atlas };
            fontAsset.material = fontMaterial;

            SerializedObject serializedFont = new SerializedObject(fontAsset);
            SerializedProperty fontVersion = serializedFont.FindProperty("m_Version");
            if (fontVersion != null)
            {
                fontVersion.stringValue = "1.1.0";
                serializedFont.ApplyModifiedPropertiesWithoutUndo();
            }

            string fontAssetPath = _tempRoot + "/Resources/SyntheticFont.asset";
            AssetDatabase.CreateAsset(fontAsset, fontAssetPath);
            AssetDatabase.AddObjectToAsset(atlas, fontAsset);
            AssetDatabase.AddObjectToAsset(fontMaterial, fontAsset);
            fontAsset.ReadFontAssetDefinition();
            EditorUtility.SetDirty(fontAsset);

            TMP_Settings settings = ScriptableObject.CreateInstance<TMP_Settings>();
            SerializedObject serializedSettings = new SerializedObject(settings);
            SerializedProperty assetVersion = serializedSettings.FindProperty("assetVersion");
            if (assetVersion != null)
            {
                assetVersion.stringValue = "2";
            }

            SerializedProperty defaultFont = serializedSettings.FindProperty("m_defaultFontAsset");
            if (defaultFont != null)
            {
                defaultFont.objectReferenceValue = fontAsset;
            }

            serializedSettings.ApplyModifiedPropertiesWithoutUndo();

            AssetDatabase.CreateAsset(settings, _tempRoot + "/Resources/TMP Settings.asset");
            AssetDatabase.SaveAssets();
        }

        private void CreatePrefabFixture()
        {
            GameObject root = new GameObject("Root");
            try
            {
                CreateChild<TextMeshPro>(root.transform, "Title");
                CreateChild<Text>(root.transform, "Subtitle");
                CreateChild<Image>(root.transform, "Icon");
                CreateChild<SpriteRenderer>(root.transform, "Sprite");
                CreateChild<Transform>(root.transform, "Orphan");
                PrefabUtility.SaveAsPrefabAsset(root, _prefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            InjectI2Components(_prefabPath, new[]
            {
                new InjectionSpec("Title", 9101, "UI/Menu/Title", "Fonts/TitleFont", false),
                new InjectionSpec("Subtitle", 9102, "UI/Menu/Subtitle", string.Empty, true),
                new InjectionSpec("Icon", 9103, "Sprites/Icon", string.Empty, false),
                new InjectionSpec("Sprite", 9104, "Sprites/Icon", string.Empty, false),
                new InjectionSpec("Orphan", 9105, "UI/Orphan/Text", string.Empty, false)
            });
            AssetDatabase.ImportAsset(_prefabPath, ImportAssetOptions.ForceUpdate);
        }

        private void CreateSceneFixture()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject root = new GameObject("SceneRoot");
            CreateChild<SpriteRenderer>(root.transform, "Background");
            EditorSceneManager.SaveScene(scene, _scenePath);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            InjectI2Components(_scenePath, new[]
            {
                new InjectionSpec("Background", 9201, "Sprites/Background", string.Empty, false)
            });
            AssetDatabase.ImportAsset(_scenePath, ImportAssetOptions.ForceUpdate);
        }

        private static Dictionary<string, byte[]> SnapshotFiles(string directory)
        {
            Dictionary<string, byte[]> snapshot = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(directory))
            {
                return snapshot;
            }

            foreach (string file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                snapshot[file.Substring(directory.Length).Replace('\\', '/')] = File.ReadAllBytes(file);
            }

            return snapshot;
        }

        private static void AssertFileSnapshotsEqual(Dictionary<string, byte[]> expected, Dictionary<string, byte[]> actual)
        {
            Assert.That(actual.Keys.OrderBy(key => key, StringComparer.Ordinal), Is.EqualTo(expected.Keys.OrderBy(key => key, StringComparer.Ordinal)).AsCollection);
            foreach (KeyValuePair<string, byte[]> pair in expected)
            {
                Assert.That(actual[pair.Key], Is.EqualTo(pair.Value).AsCollection, pair.Key);
            }
        }

        private string CreateSurgicalPrefab(string fileName, int baseFileId)
        {
            string path = _tempRoot + "/" + fileName;
            GameObject root = new GameObject("Root");
            try
            {
                CreateChild<Text>(root.transform, "Target");
                CreateChild<Transform>(root.transform, "Orphan");
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            InjectI2Components(path, new[]
            {
                new InjectionSpec("Target", baseFileId + 1, "UI/Menu/Title", string.Empty, false),
                new InjectionSpec("Orphan", baseFileId + 2, "UI/Orphan/Text", string.Empty, false)
            });
            InjectMissingScriptDocument(path, "Orphan", baseFileId + 3);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return path;
        }

        private static void InjectMissingScriptDocument(string assetPath, string objectName, int componentFileId)
        {
            string fullPath = FullPath(assetPath);
            string yaml = File.ReadAllText(fullPath);
            string gameObjectFileId = FindGameObjectFileId(yaml, objectName);
            Assert.NotNull(gameObjectFileId);
            string documentPattern = "(?ms)^--- !u!1 &" + Regex.Escape(gameObjectFileId) + "\\r?\\n.*?(?=^--- !u!|\\z)";
            Match document = Regex.Match(yaml, documentPattern);
            string updatedDocument = Regex.Replace(
                document.Value,
                "(?m)^(  m_Component:\\r?\\n)",
                "$1  - component: {fileID: " + componentFileId + "}\n");
            yaml = yaml.Substring(0, document.Index) + updatedDocument + yaml.Substring(document.Index + document.Length);
            yaml +=
                "--- !u!114 &" + componentFileId + "\n" +
                "MonoBehaviour:\n" +
                "  m_ObjectHideFlags: 0\n" +
                "  m_CorrespondingSourceObject: {fileID: 0}\n" +
                "  m_PrefabInstance: {fileID: 0}\n" +
                "  m_PrefabAsset: {fileID: 0}\n" +
                "  m_GameObject: {fileID: " + gameObjectFileId + "}\n" +
                "  m_Enabled: 1\n" +
                "  m_EditorHideFlags: 0\n" +
                "  m_Script: {fileID: 11500000, guid: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, type: 3}\n" +
                "  m_Name:\n" +
                "  m_EditorClassIdentifier:\n";
            File.WriteAllText(fullPath, yaml, new UTF8Encoding(false));
        }

        private string CreatePluralContractPrefab()
        {
            string path = _tempRoot + "/PluralContract.prefab";
            GameObject root = new GameObject("Root");
            try
            {
                CreateChild<Text>(root.transform, "Apple");
                CreateChild<Text>(root.transform, "Title");
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            InjectI2Components(path, new[]
            {
                new InjectionSpec("Apple", 9901, "UI/AppleCount", string.Empty, false),
                new InjectionSpec("Title", 9902, "UI/Title", string.Empty, false)
            });
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return path;
        }

        private string CreateDuplicateSiblingPrefab()
        {
            string path = _tempRoot + "/DuplicateSiblings.prefab";
            GameObject root = new GameObject("Root");
            try
            {
                CreateChild<Text>(root.transform, "First");
                CreateChild<Text>(root.transform, "Second");
                GameObject multi = CreateChild<Text>(root.transform, "Multi").gameObject;
                multi.AddComponent<SpriteRenderer>();
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            InjectI2Components(path, new[]
            {
                new InjectionSpec("First", 9701, "UI/Menu/Title", string.Empty, false),
                new InjectionSpec("Second", 9702, "UI/Menu/Subtitle", string.Empty, false),
                new InjectionSpec("Multi", 9703, "UI/Menu/Title", string.Empty, false),
                new InjectionSpec("Multi", 9704, "UI/Menu/Subtitle", string.Empty, false)
            });
            string fullPath = FullPath(path);
            string yaml = File.ReadAllText(fullPath);
            yaml = Regex.Replace(yaml, "(?m)^  m_Name: First$", "  m_Name: Item", RegexOptions.Multiline);
            yaml = Regex.Replace(yaml, "(?m)^  m_Name: Second$", "  m_Name: Item", RegexOptions.Multiline);
            File.WriteAllText(fullPath, yaml, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return path;
        }

        private string CreateRepairPrefab()
        {
            string path = _tempRoot + "/Repair.prefab";
            GameObject root = new GameObject("Root");
            try
            {
                CreateChild<Text>(root.transform, "Target");
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Text text = prefabRoot.GetComponentInChildren<Text>();
                LocalizeStringEvent localizer = text.gameObject.AddComponent<LocalizeStringEvent>();
                localizer.StringReference.SetReference("UI", "Wrong/Key");
                System.Reflection.MethodInfo textSetter = typeof(Text).GetMethod(
                    "set_text",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                UnityAction<string> callback = (UnityAction<string>)Delegate.CreateDelegate(typeof(UnityAction<string>), text, textSetter);
                UnityEventTools.AddPersistentListener(localizer.OnUpdateString, callback);
                localizer.OnUpdateString.SetPersistentListenerState(0, UnityEventCallState.EditorAndRuntime);
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            string repairYamlPath = FullPath(path);
            string repairYaml = File.ReadAllText(repairYamlPath);
            int callStateIndex = repairYaml.IndexOf("m_CallState: 1", StringComparison.Ordinal);
            Assert.That(callStateIndex, Is.GreaterThanOrEqualTo(0), "The repair fixture must contain a serialized persistent listener.");
            repairYaml = repairYaml.Substring(0, callStateIndex) + "m_CallState: 2" + repairYaml.Substring(callStateIndex + "m_CallState: 1".Length);
            File.WriteAllText(repairYamlPath, repairYaml, new UTF8Encoding(false));

            InjectI2Components(path, new[]
            {
                new InjectionSpec("Target", 9501, "UI/Menu/Title", string.Empty, false)
            });
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return path;
        }

        private void CreateSpriteAssetTable(MigrationOptions options, MigrationPlan plan)
        {
            List<string> created = new List<string>();
            LocaleProvisioner.EnsureLocalizationSettings(options, created);
            List<Locale> locales = LocaleProvisioner.ProvisionLocales(plan, options, created);
            string assetDirectory = _tempRoot + "/Generated/AssetTables";
            Directory.CreateDirectory(FullPath(assetDirectory));
            AssetDatabase.Refresh();

            Texture2D texture = new Texture2D(1, 1);
            texture.SetPixel(0, 0, Color.white);
            texture.Apply();
            AssetDatabase.CreateAsset(texture, assetDirectory + "/IconSource.asset");
            AssetTableCollection collection = LocalizationEditorSettings.CreateAssetTableCollection("Sprites", assetDirectory, locales);
            LocaleIdentifier english = new LocaleIdentifier("en");
            collection.AddAssetToTable(english, "Icon", texture);
            collection.AddAssetToTable(english, "Background", texture);
            EditorUtility.SetDirty(collection.SharedData);
            AssetDatabase.SaveAssets();
        }

        private static T CreateChild<T>(Transform parent, string name) where T : Component
        {
            GameObject child = new GameObject(name);
            child.transform.SetParent(parent, false);
            if (typeof(T) == typeof(Transform))
            {
                return child.transform as T;
            }

            return child.AddComponent<T>();
        }

        private static void InjectI2Components(string assetPath, InjectionSpec[] specs)
        {
            string fullPath = FullPath(assetPath);
            string yaml = File.ReadAllText(fullPath);
            StringBuilder additions = new StringBuilder();

            for (int i = 0; i < specs.Length; i++)
            {
                InjectionSpec spec = specs[i];
                string gameObjectFileId = FindGameObjectFileId(yaml, spec.ObjectName);
                Assert.NotNull(gameObjectFileId, "Could not find GameObject '" + spec.ObjectName + "' in " + assetPath);

                string documentPattern = "(?ms)^--- !u!1 &" + Regex.Escape(gameObjectFileId) + "\\r?\\n.*?(?=^--- !u!|\\z)";
                Match document = Regex.Match(yaml, documentPattern);
                Assert.That(document.Success, Is.True, "Could not isolate GameObject document " + gameObjectFileId);

                string updatedDocument = Regex.Replace(
                    document.Value,
                    "(?m)^(  m_Component:\\r?\\n)",
                    "$1  - component: {fileID: " + spec.ComponentFileId + "}\n",
                    RegexOptions.Multiline);
                yaml = yaml.Substring(0, document.Index) + updatedDocument + yaml.Substring(document.Index + document.Length);
                additions.Append(BuildI2Document(spec, gameObjectFileId));
            }

            yaml += additions.ToString();
            File.WriteAllText(fullPath, yaml, new UTF8Encoding(false));
        }

        private static string FindGameObjectFileId(string yaml, string objectName)
        {
            Regex documentRegex = new Regex(
                "(?ms)^--- !u!1 &(\\d+)\\r?\\n(.*?)(?=^--- !u!|\\z)");
            MatchCollection matches = documentRegex.Matches(yaml);
            for (int i = 0; i < matches.Count; i++)
            {
                string body = matches[i].Groups[2].Value;
                if (Regex.IsMatch(
                        body,
                        "(?m)^  m_Name: " + Regex.Escape(objectName) + "\\r?$",
                        RegexOptions.Multiline))
                {
                    return matches[i].Groups[1].Value;
                }
            }

            return null;
        }

        private static string BuildI2Document(InjectionSpec spec, string gameObjectFileId)
        {
            string callback;
            if (spec.HasCallback)
            {
                callback =
                    "  LocalizeCallBack:\n" +
                    "    m_PersistentCalls:\n" +
                    "      m_Calls:\n" +
                    "      - m_Target: {fileID: 0}\n" +
                    "        m_MethodName: OnLocalized\n" +
                    "        m_CallState: 2\n";
            }
            else
            {
                callback =
                    "  LocalizeCallBack:\n" +
                    "    m_PersistentCalls:\n" +
                    "      m_Calls: []\n";
            }

            return
                "--- !u!114 &" + spec.ComponentFileId + "\n" +
                "MonoBehaviour:\n" +
                "  m_ObjectHideFlags: 0\n" +
                "  m_CorrespondingSourceObject: {fileID: 0}\n" +
                "  m_PrefabInstance: {fileID: 0}\n" +
                "  m_PrefabAsset: {fileID: 0}\n" +
                "  m_GameObject: {fileID: " + gameObjectFileId + "}\n" +
                "  m_Enabled: 1\n" +
                "  m_EditorHideFlags: 0\n" +
                "  m_Script: {fileID: 11500000, guid: 0123456789abcdeffedcba9876543210, type: 3}\n" +
                "  m_Name:\n" +
                "  m_EditorClassIdentifier:\n" +
                "  mTerm: " + spec.Term + "\n" +
                "  mTermSecondary: " + spec.SecondaryTerm + "\n" +
                "  PrimaryTermModifier:\n" +
                callback +
                "  CorrectRTL: 0\n" +
                "  mLocalizeOnAwake: 1\n" +
                "  FinalTerm:\n";
        }

        private static Transform FindChild(Transform root, string hierarchyPath)
        {
            List<string> actualPaths = new List<string>();
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                string actualPath = BuildHierarchyPath(transform);
                actualPaths.Add(actualPath);
                if (string.Equals(actualPath, hierarchyPath, StringComparison.Ordinal))
                {
                    return transform;
                }
            }

            Assert.Fail("Could not find '" + hierarchyPath + "' in prefab. Actual paths: " + string.Join(", ", actualPaths));
            return null;
        }

        private static GameObject FindChildInScene(Scene scene, string hierarchyPath)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                foreach (Transform transform in roots[i].GetComponentsInChildren<Transform>(true))
                {
                    if (string.Equals(BuildHierarchyPath(transform), hierarchyPath, StringComparison.Ordinal))
                    {
                        return transform.gameObject;
                    }
                }
            }

            Assert.Fail("Could not find '" + hierarchyPath + "' in scene.");
            return null;
        }

        private static string BuildHierarchyPath(Transform transform)
        {
            string path = transform.name;
            Transform current = transform.parent;
            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }

            return path;
        }

        private static void AssertPersistentStringListener(LocalizeStringEvent localizer, Component target)
        {
            Assert.That(localizer.OnUpdateString.GetPersistentEventCount(), Is.EqualTo(1));
            Assert.That(localizer.OnUpdateString.GetPersistentTarget(0), Is.SameAs(target));
            Assert.That(localizer.OnUpdateString.GetPersistentMethodName(0), Is.EqualTo("set_text"));
            Assert.That(localizer.OnUpdateString.GetPersistentListenerState(0), Is.EqualTo(UnityEventCallState.EditorAndRuntime));
        }

        private static void AssertPersistentSpriteListener(LocalizeSpriteEvent localizer, Component target)
        {
            Assert.That(localizer.OnUpdateAsset.GetPersistentEventCount(), Is.EqualTo(1));
            Assert.That(localizer.OnUpdateAsset.GetPersistentTarget(0), Is.SameAs(target));
            Assert.That(localizer.OnUpdateAsset.GetPersistentMethodName(0), Is.EqualTo("set_sprite"));
            Assert.That(localizer.OnUpdateAsset.GetPersistentListenerState(0), Is.EqualTo(UnityEventCallState.EditorAndRuntime));
        }

        private static StringTable GetTable(string collectionName, string localeCode)
        {
            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(collectionName);
            Assert.NotNull(collection, "Missing table collection " + collectionName);
            StringTable table = collection.GetTable(new LocaleIdentifier(localeCode)) as StringTable;
            Assert.NotNull(table, "Missing table " + collectionName + "/" + localeCode);
            return table;
        }

        private static int CountEntries(string collectionName)
        {
            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(collectionName);
            int count = 0;
            foreach (Locale locale in LocalizationEditorSettings.GetLocales())
            {
                StringTable table = collection.GetTable(locale.Identifier) as StringTable;
                if (table != null)
                {
                    count += table.Count;
                }
            }

            return count;
        }

        private static void AssertCategory(MigrationPlan plan, ManualReviewCategory category)
        {
            Assert.That(plan.ManualReviewItems.Any(item => item.Category == category), Is.True,
                "Missing manual review category " + category + ". Categories: " +
                string.Join(", ", plan.ManualReviewItems.Select(item => item.Category.ToString()).Distinct()));
        }

        private void DeleteUnimportedScript()
        {
            string fullPath = FullPath(_scriptPath);
            if (File.Exists(fullPath))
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

        private sealed class InjectionSpec
        {
            public readonly string ObjectName;
            public readonly int ComponentFileId;
            public readonly string Term;
            public readonly string SecondaryTerm;
            public readonly bool HasCallback;

            public InjectionSpec(string objectName, int componentFileId, string term, string secondaryTerm, bool hasCallback)
            {
                ObjectName = objectName;
                ComponentFileId = componentFileId;
                Term = term;
                SecondaryTerm = secondaryTerm ?? string.Empty;
                HasCallback = hasCallback;
            }
        }
    }
}
