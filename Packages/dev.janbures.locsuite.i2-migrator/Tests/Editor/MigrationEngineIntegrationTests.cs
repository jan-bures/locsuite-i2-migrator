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

        [SetUp]
        public void SetUp()
        {
            _previousSettings = LocalizationEditorSettings.ActiveLocalizationSettings;
            _hadAddressableAssetsData = AssetDatabase.IsValidFolder("Assets/AddressableAssetsData");
            UnityEngine.Object addressableConfigObject;
            _hadAddressableConfigObject = EditorBuildSettings.TryGetConfigObject("com.unity.addressableassets", out addressableConfigObject);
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
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
            catch (Exception)
            {
                // Scene cleanup is best-effort; asset cleanup below is the deterministic part.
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
            Assert.That(first.Plan.Summary.ComponentsMigrate, Is.GreaterThanOrEqualTo(5));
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
            LocalizeSpriteEvent imageLocalizer = imageObject.GetComponent<LocalizeSpriteEvent>();
            Assert.NotNull(imageLocalizer);
            AssertPersistentSpriteListener(imageLocalizer, imageObject.GetComponent<Image>());

            GameObject spriteObject = FindChild(prefab.transform, "MigrationTarget/Sprite").gameObject;
            LocalizeSpriteEvent spriteLocalizer = spriteObject.GetComponent<LocalizeSpriteEvent>();
            Assert.NotNull(spriteLocalizer);
            Assert.That(spriteLocalizer.AssetReference.TableReference.TableCollectionName, Is.EqualTo("Sprites"));
            AssertPersistentSpriteListener(spriteLocalizer, spriteObject.GetComponent<SpriteRenderer>());

            Scene scene = EditorSceneManager.OpenScene(_scenePath, OpenSceneMode.Single);
            try
            {
                GameObject background = FindChildInScene(scene, "SceneRoot/Background");
                LocalizeSpriteEvent sceneLocalizer = background.GetComponent<LocalizeSpriteEvent>();
                Assert.NotNull(sceneLocalizer);
                AssertPersistentSpriteListener(sceneLocalizer, background.GetComponent<SpriteRenderer>());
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
            MigrationResult second = MigrationEngine.Execute(BuildSourceModel(), options);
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

            MigrationResult preserved = MigrationEngine.Execute(BuildSourceModel(), options);
            Assert.That(preserved.Succeeded, Is.True, string.Join("\n", preserved.Errors));
            Assert.That(GetTable("UI", "en").GetEntry("Menu/Title").Value, Is.EqualTo("Manual editor correction"));

            options.PreserveExistingEntriesOnRerun = false;
            MigrationResult overwritten = MigrationEngine.Execute(BuildSourceModel(), options);
            Assert.That(overwritten.Succeeded, Is.True, string.Join("\n", overwritten.Errors));
            Assert.That(GetTable("UI", "en").GetEntry("Menu/Title").Value, Is.EqualTo("Title"));
            Assert.That(GetTable("UI", "en").GetEntry("Menu/Title").GetMetadatas<Comment>().Count, Is.EqualTo(1));
        }

        [Test]
        public void Execute_RemoveI2ComponentsAfterMigration_RemovesMissingScripts()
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

            Assert.That(missingCount, Is.EqualTo(0));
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

            TMP_Settings settings = ScriptableObject.CreateInstance<TMP_Settings>();
            SerializedObject serializedSettings = new SerializedObject(settings);
            SerializedProperty assetVersion = serializedSettings.FindProperty("assetVersion");
            if (assetVersion != null)
            {
                assetVersion.stringValue = "2";
                serializedSettings.ApplyModifiedPropertiesWithoutUndo();
            }

            AssetDatabase.CreateAsset(settings, _tempRoot + "/Resources/TMP Settings.asset");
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
