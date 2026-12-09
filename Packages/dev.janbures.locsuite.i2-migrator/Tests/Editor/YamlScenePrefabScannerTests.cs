using System;
using System.Collections.Generic;
using System.IO;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.Scanning;
using NUnit.Framework;

namespace LocSuite.I2Migrator.Editor.Tests
{
    [TestFixture]
    public sealed class YamlScenePrefabScannerTests
    {
        private static string FixturePath(string fileName)
        {
            string relative = Path.Combine(
                "Packages",
                "dev.janbures.locsuite.i2-migrator",
                "Tests",
                "Editor",
                "Fixtures",
                fileName);

            string resolved = Path.GetFullPath(relative);
            if (File.Exists(resolved))
            {
                return resolved;
            }

            string directory = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(directory))
            {
                string candidate = Path.Combine(directory, relative);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                DirectoryInfo parent = Directory.GetParent(directory);
                if (parent == null)
                {
                    break;
                }

                directory = parent.FullName;
            }

            return resolved;
        }

        private static YamlSceneScanResult ScanPrefab()
        {
            return YamlScenePrefabScanner.ScanFile(
                FixturePath("synthetic_localize_panel.prefab"),
                "Assets/Synthetic/SyntheticLocalizePanel.prefab");
        }

        private static PlannedComponentAction Find(YamlSceneScanResult result, string hierarchyPath)
        {
            for (int i = 0; i < result.Components.Count; i++)
            {
                if (string.Equals(result.Components[i].HierarchyPath, hierarchyPath, StringComparison.Ordinal))
                {
                    return result.Components[i];
                }
            }

            Assert.Fail("No component found for hierarchy path '" + hierarchyPath + "'.");
            return null;
        }

        private static bool HasReview(
            YamlSceneScanResult result,
            ManualReviewCategory category,
            string hierarchyPath)
        {
            for (int i = 0; i < result.ManualReviewItems.Count; i++)
            {
                ManualReviewItem item = result.ManualReviewItems[i];
                if (item.Category == category &&
                    string.Equals(item.ObjectPath, hierarchyPath, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        [Test]
        public void ScanFile_Prefab_FindsEveryLocalizeComponent()
        {
            YamlSceneScanResult result = ScanPrefab();

            Assert.That(result.Components.Count, Is.EqualTo(6));
            Assert.That(result.AssetPath, Is.EqualTo("Assets/Synthetic/SyntheticLocalizePanel.prefab"));
            Assert.That(result.AssetKind, Is.EqualTo("Prefab"));
        }

        [Test]
        public void ScanFile_Prefab_SetsYamlFallbackScanSource()
        {
            YamlSceneScanResult result = ScanPrefab();

            for (int i = 0; i < result.Components.Count; i++)
            {
                Assert.That(result.Components[i].ScanSource, Is.EqualTo(ComponentScanSource.YamlFallback));
                Assert.That(result.Components[i].AssetPath, Is.EqualTo("Assets/Synthetic/SyntheticLocalizePanel.prefab"));
                Assert.That(result.Components[i].AssetKind, Is.EqualTo("Prefab"));
            }
        }

        [Test]
        public void ScanFile_Prefab_ReconstructsHierarchyPaths()
        {
            YamlSceneScanResult result = ScanPrefab();

            Assert.That(Find(result, "Root/Panel/Title").ComponentFileId, Is.EqualTo(5002));
            Assert.That(Find(result, "Root/Panel/Subtitle").ComponentFileId, Is.EqualTo(5003));
            Assert.That(Find(result, "Root/Panel/Icon").ComponentFileId, Is.EqualTo(5004));
            Assert.That(Find(result, "Root/Panel/Caption").ComponentFileId, Is.EqualTo(5005));
            Assert.That(Find(result, "Root/Panel/Orphan").ComponentFileId, Is.EqualTo(5006));
            Assert.That(Find(result, "Root/Panel/Button").ComponentFileId, Is.EqualTo(5007));
        }

        [Test]
        public void ScanFile_Prefab_ClassifiesTextImageAndSpriteTargets()
        {
            YamlSceneScanResult result = ScanPrefab();

            PlannedComponentAction title = Find(result, "Root/Panel/Title");
            Assert.That(title.TargetComponentType, Is.EqualTo(TargetComponentKind.TmpText));
            Assert.That(title.TargetLocalizerType, Is.EqualTo(LocalizerComponentKind.LocalizeStringEvent));
            Assert.That(title.PrimaryTerm, Is.EqualTo("UI/Menu/Title"));
            Assert.That(title.SecondaryTerm, Is.EqualTo("Fonts/TitleFont"));

            PlannedComponentAction subtitle = Find(result, "Root/Panel/Subtitle");
            Assert.That(subtitle.TargetComponentType, Is.EqualTo(TargetComponentKind.LegacyText));
            Assert.That(subtitle.TargetLocalizerType, Is.EqualTo(LocalizerComponentKind.LocalizeStringEvent));

            PlannedComponentAction icon = Find(result, "Root/Panel/Icon");
            Assert.That(icon.TargetComponentType, Is.EqualTo(TargetComponentKind.SpriteRenderer));
            Assert.That(icon.TargetLocalizerType, Is.EqualTo(LocalizerComponentKind.LocalizeSpriteEvent));

            PlannedComponentAction caption = Find(result, "Root/Panel/Caption");
            Assert.That(caption.TargetComponentType, Is.EqualTo(TargetComponentKind.UiImage));
            Assert.That(caption.TargetLocalizerType, Is.EqualTo(LocalizerComponentKind.LocalizeSpriteEvent));
        }

        [Test]
        public void ScanFile_Prefab_FlagsSecondaryTermFontOverride()
        {
            YamlSceneScanResult result = ScanPrefab();

            Assert.That(HasReview(result, ManualReviewCategory.SecondaryTermFontOverride, "Root/Panel/Title"), Is.True);

            bool severityChecked = false;
            for (int i = 0; i < result.ManualReviewItems.Count; i++)
            {
                ManualReviewItem item = result.ManualReviewItems[i];
                if (item.Category == ManualReviewCategory.SecondaryTermFontOverride)
                {
                    Assert.That(item.Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
                    Assert.That(item.OriginalValue, Is.EqualTo("Fonts/TitleFont"));
                    severityChecked = true;
                }
            }

            Assert.That(severityChecked, Is.True);
            Assert.That(HasReview(result, ManualReviewCategory.SecondaryTermFontOverride, "Root/Panel/Subtitle"), Is.False);
        }

        [Test]
        public void ScanFile_Prefab_FlagsCustomCallback()
        {
            YamlSceneScanResult result = ScanPrefab();

            Assert.That(HasReview(result, ManualReviewCategory.CustomCallback, "Root/Panel/Caption"), Is.True);
            Assert.That(HasReview(result, ManualReviewCategory.CustomCallback, "Root/Panel/Subtitle"), Is.False);
        }

        [Test]
        public void ScanFile_Prefab_FlagsMissingComponentTarget()
        {
            YamlSceneScanResult result = ScanPrefab();

            PlannedComponentAction orphan = Find(result, "Root/Panel/Orphan");
            Assert.That(orphan.TargetComponentType, Is.EqualTo(TargetComponentKind.Unknown));
            Assert.That(orphan.TargetLocalizerType, Is.EqualTo(LocalizerComponentKind.None));
            Assert.That(HasReview(result, ManualReviewCategory.MissingComponentTarget, "Root/Panel/Orphan"), Is.True);
            Assert.That(result.Warnings.Count, Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void ScanFile_Prefab_ReadsExistingLocalizeStringEvent()
        {
            YamlSceneScanResult result = ScanPrefab();

            PlannedComponentAction button = Find(result, "Root/Panel/Button");
            Assert.That(button.HasExistingLocalizer, Is.True);
            Assert.That(button.ExistingLocalizerTable, Is.EqualTo("UI"));
            Assert.That(button.ExistingLocalizerKey, Is.EqualTo("Menu/Play"));
            Assert.That(button.ExistingListenerCount, Is.EqualTo(1));

            PlannedComponentAction title = Find(result, "Root/Panel/Title");
            Assert.That(title.HasExistingLocalizer, Is.False);
            Assert.That(title.ExistingLocalizerTable, Is.EqualTo(string.Empty));
            Assert.That(title.ExistingLocalizerKey, Is.EqualTo(string.Empty));
            Assert.That(title.ExistingListenerCount, Is.EqualTo(0));
        }

        [Test]
        public void ScanFile_Prefab_SortsComponentsDeterministically()
        {
            YamlSceneScanResult result = ScanPrefab();

            List<string> paths = new List<string>();
            for (int i = 0; i < result.Components.Count; i++)
            {
                paths.Add(result.Components[i].HierarchyPath);
            }

            Assert.That(paths, Is.EqualTo(new[]
            {
                "Root/Panel/Button",
                "Root/Panel/Caption",
                "Root/Panel/Icon",
                "Root/Panel/Orphan",
                "Root/Panel/Subtitle",
                "Root/Panel/Title"
            }));
        }

        [Test]
        public void ScanFile_Prefab_ProducesNoWarningsForWellFormedAsset()
        {
            YamlSceneScanResult result = ScanPrefab();

            Assert.That(result.Warnings, Is.Empty);
        }

        [Test]
        public void ScanFile_Scene_ClassifiesSpriteRendererTarget()
        {
            YamlSceneScanResult result = YamlScenePrefabScanner.ScanFile(
                FixturePath("synthetic_localize_scene.unity"),
                "Assets/Synthetic/SyntheticLocalizeScene.unity");

            Assert.That(result.AssetKind, Is.EqualTo("Scene"));
            Assert.That(result.Components.Count, Is.EqualTo(1));
            Assert.That(result.Components[0].HierarchyPath, Is.EqualTo("SceneRoot/Background"));
            Assert.That(result.Components[0].PrimaryTerm, Is.EqualTo("Sprites/Background"));
            Assert.That(result.Components[0].TargetComponentType, Is.EqualTo(TargetComponentKind.SpriteRenderer));
            Assert.That(result.Components[0].TargetLocalizerType, Is.EqualTo(LocalizerComponentKind.LocalizeSpriteEvent));
        }

        [Test]
        public void Scan_SkipsStrippedDocuments()
        {
            const string yaml =
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1 &100\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 400}\n" +
                "  - component: {fileID: 500}\n" +
                "  m_Name: StrippedTarget\n" +
                "--- !u!4 &400\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Father: {fileID: 0}\n" +
                "--- !u!114 &500 stripped\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Script: {fileID: 11500000, guid: 11112222333344445555666677778888, type: 3}\n" +
                "  mTerm: UI/Stripped\n" +
                "  mTermSecondary: Fonts/Stripped\n" +
                "  mLocalizeOnAwake: 1\n";

            YamlSceneScanResult result = YamlScenePrefabScanner.Scan(yaml, "Assets/Scene.unity");

            Assert.That(result.Components, Is.Empty);
            Assert.That(result.ManualReviewItems, Is.Empty);
        }

        [Test]
        public void Scan_ParsesNegativeFileIds()
        {
            const string yaml =
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1 &-100\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: -400}\n" +
                "  - component: {fileID: -500}\n" +
                "  - component: {fileID: -600}\n" +
                "  m_Name: Negative\n" +
                "--- !u!224 &-400\n" +
                "RectTransform:\n" +
                "  m_GameObject: {fileID: -100}\n" +
                "  m_Father: {fileID: 0}\n" +
                "--- !u!114 &-500\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: -100}\n" +
                "  m_Script: {fileID: 11500000, guid: 11112222333344445555666677778888, type: 3}\n" +
                "  mTerm: UI/Negative\n" +
                "  mLocalizeOnAwake: 1\n" +
                "--- !u!114 &-600\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: -100}\n" +
                "  m_Text: Legacy\n" +
                "  m_FontData: {}\n";

            YamlSceneScanResult result = YamlScenePrefabScanner.Scan(yaml, "Assets/Negative.prefab");

            Assert.That(result.Components.Count, Is.EqualTo(1));
            Assert.That(result.Components[0].ComponentFileId, Is.EqualTo(-500));
            Assert.That(result.Components[0].HierarchyPath, Is.EqualTo("Negative"));
            Assert.That(result.Components[0].TargetComponentType, Is.EqualTo(TargetComponentKind.LegacyText));
        }

        [Test]
        public void Scan_DetectsHierarchyCyclesWithoutHanging()
        {
            const string yaml =
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1 &100\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 400}\n" +
                "  - component: {fileID: 500}\n" +
                "  m_Name: CycleA\n" +
                "--- !u!1 &101\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 401}\n" +
                "  m_Name: CycleB\n" +
                "--- !u!4 &400\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Father: {fileID: 401}\n" +
                "--- !u!4 &401\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 101}\n" +
                "  m_Father: {fileID: 400}\n" +
                "--- !u!212 &500\n" +
                "SpriteRenderer:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "--- !u!114 &501\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  mTerm: UI/Cycle\n" +
                "  mLocalizeOnAwake: 1\n";

            YamlSceneScanResult result = YamlScenePrefabScanner.Scan(yaml, "Assets/Cycle.prefab");

            Assert.That(result.Components.Count, Is.EqualTo(1));
            Assert.That(result.Components[0].HierarchyPath, Is.Not.Empty);
            Assert.That(result.Warnings.Count, Is.GreaterThan(0));
        }

        [Test]
        public void Scan_IgnoresMonoBehavioursWithoutLocalizeMarkers()
        {
            const string yaml =
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1 &100\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 400}\n" +
                "  - component: {fileID: 500}\n" +
                "  m_Name: Plain\n" +
                "--- !u!4 &400\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Father: {fileID: 0}\n" +
                "--- !u!114 &500\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  mTermReferenceOnly: UI/NotLocalize\n" +
                "  m_Name: \n";

            YamlSceneScanResult result = YamlScenePrefabScanner.Scan(yaml, "Assets/Plain.prefab");

            Assert.That(result.Components, Is.Empty);
        }

        [Test]
        public void Scan_NullContent_Throws()
        {
            Assert.Throws<ArgumentNullException>(delegate
            {
                YamlScenePrefabScanner.Scan(null);
            });
        }

        [Test]
        public void ScanFile_MissingPath_Throws()
        {
            Assert.Throws<ArgumentException>(delegate
            {
                YamlScenePrefabScanner.ScanFile(string.Empty);
            });
        }
    }
}
