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
        public void Scan_AssignsDistinctIndexPathsToSameNamedSiblings()
        {
            const string yaml =
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1 &100\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 400}\n" +
                "  m_Name: Root\n" +
                "--- !u!1 &101\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 401}\n" +
                "  - component: {fileID: 500}\n" +
                "  - component: {fileID: 600}\n" +
                "  m_Name: Item\n" +
                "--- !u!1 &102\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 402}\n" +
                "  - component: {fileID: 501}\n" +
                "  - component: {fileID: 601}\n" +
                "  m_Name: Item\n" +
                "--- !u!4 &400\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Children:\n" +
                "  - {fileID: 401}\n" +
                "  - {fileID: 402}\n" +
                "  m_Father: {fileID: 0}\n" +
                "  m_RootOrder: 0\n" +
                "--- !u!4 &401\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 101}\n" +
                "  m_Father: {fileID: 400}\n" +
                "  m_RootOrder: 0\n" +
                "--- !u!4 &402\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 102}\n" +
                "  m_Father: {fileID: 400}\n" +
                "  m_RootOrder: 1\n" +
                "--- !u!114 &500\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 101}\n" +
                "  mTerm: UI/Item\n" +
                "  mLocalizeOnAwake: 1\n" +
                "--- !u!114 &501\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 102}\n" +
                "  mTerm: UI/Item\n" +
                "  mLocalizeOnAwake: 1\n" +
                "--- !u!114 &600\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 101}\n" +
                "  m_text: First\n" +
                "  m_fontAsset: {fileID: 0}\n" +
                "--- !u!114 &601\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 102}\n" +
                "  m_text: Second\n" +
                "  m_fontAsset: {fileID: 0}\n";

            YamlSceneScanResult result = YamlScenePrefabScanner.Scan(yaml, "Assets/Siblings.prefab");

            Assert.That(result.Components.Count, Is.EqualTo(2));

            PlannedComponentAction first = result.Components[0];
            PlannedComponentAction second = result.Components[1];
            Assert.That(first.HierarchyPath, Is.EqualTo("Root/Item"));
            Assert.That(second.HierarchyPath, Is.EqualTo("Root/Item"));
            Assert.That(first.ComponentFileId, Is.EqualTo(500));
            Assert.That(first.GameObjectFileId, Is.EqualTo(101));
            Assert.That(first.HierarchyIndexPath, Is.EqualTo("0/0"));
            Assert.That(second.ComponentFileId, Is.EqualTo(501));
            Assert.That(second.GameObjectFileId, Is.EqualTo(102));
            Assert.That(second.HierarchyIndexPath, Is.EqualTo("0/1"));
        }

        [Test]
        public void Scan_OrdersRootsByFileIdWhenRootOrderIsMissing()
        {
            const string yaml =
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1 &100\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 400}\n" +
                "  - component: {fileID: 500}\n" +
                "  - component: {fileID: 600}\n" +
                "  m_Name: First\n" +
                "--- !u!1 &200\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 401}\n" +
                "  - component: {fileID: 501}\n" +
                "  - component: {fileID: 601}\n" +
                "  m_Name: Second\n" +
                "--- !u!4 &400\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Father: {fileID: 0}\n" +
                "--- !u!4 &401\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 200}\n" +
                "  m_Father: {fileID: 0}\n" +
                "--- !u!114 &500\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  mTerm: Sprites/One\n" +
                "  mLocalizeOnAwake: 1\n" +
                "--- !u!114 &501\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 200}\n" +
                "  mTerm: Sprites/Two\n" +
                "  mLocalizeOnAwake: 1\n" +
                "--- !u!212 &600\n" +
                "SpriteRenderer:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Sprite: {fileID: 0}\n" +
                "--- !u!212 &601\n" +
                "SpriteRenderer:\n" +
                "  m_GameObject: {fileID: 200}\n" +
                "  m_Sprite: {fileID: 0}\n";

            YamlSceneScanResult result = YamlScenePrefabScanner.Scan(yaml, "Assets/Roots.prefab");

            Assert.That(result.Components.Count, Is.EqualTo(2));
            Assert.That(result.Components[0].HierarchyPath, Is.EqualTo("First"));
            Assert.That(result.Components[0].HierarchyIndexPath, Is.EqualTo("0"));
            Assert.That(result.Components[1].HierarchyPath, Is.EqualTo("Second"));
            Assert.That(result.Components[1].HierarchyIndexPath, Is.EqualTo("1"));
        }

        [Test]
        public void Scan_FlagsAmbiguousTargetsWhenSiblingsCompete()
        {
            const string yaml =
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1 &100\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 400}\n" +
                "  - component: {fileID: 500}\n" +
                "  - component: {fileID: 600}\n" +
                "  - component: {fileID: 601}\n" +
                "  m_Name: Root\n" +
                "--- !u!4 &400\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Father: {fileID: 0}\n" +
                "--- !u!114 &500\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  mTerm: UI/Title\n" +
                "  mLocalizeOnAwake: 1\n" +
                "--- !u!114 &600\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_text: Title\n" +
                "  m_fontAsset: {fileID: 0}\n" +
                "--- !u!114 &601\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Sprite: {fileID: 0}\n" +
                "  m_Type: 0\n" +
                "  m_PreserveAspect: 0\n";

            YamlSceneScanResult result = YamlScenePrefabScanner.Scan(yaml, "Assets/Ambiguous.prefab");

            Assert.That(result.Components.Count, Is.EqualTo(1));
            PlannedComponentAction component = result.Components[0];
            Assert.That(component.HasAmbiguousTarget, Is.True);
            Assert.That(component.TargetComponentType, Is.EqualTo(TargetComponentKind.TmpText));
            Assert.That(component.TargetComponentFileId, Is.EqualTo(600));
            Assert.That(HasReview(result, ManualReviewCategory.MissingComponentTarget, "Root"), Is.True);

            bool severityChecked = false;
            for (int i = 0; i < result.ManualReviewItems.Count; i++)
            {
                ManualReviewItem item = result.ManualReviewItems[i];
                if (item.Category == ManualReviewCategory.MissingComponentTarget)
                {
                    Assert.That(item.Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
                    severityChecked = true;
                }
            }

            Assert.That(severityChecked, Is.True);
        }

        [Test]
        public void Scan_ListenerMatchesOnlyWhenMethodCallStateAndTargetAlign()
        {
            PlannedComponentAction matching = ScanListener("set_text", "1", 600);
            Assert.That(matching.HasExistingLocalizer, Is.True);
            Assert.That(matching.ExistingLocalizerType, Is.EqualTo(LocalizerComponentKind.LocalizeStringEvent));
            Assert.That(matching.ExistingLocalizerTable, Is.EqualTo("UI"));
            Assert.That(matching.ExistingLocalizerKey, Is.EqualTo("Menu/Play"));
            Assert.That(matching.ExistingListenerCount, Is.EqualTo(1));
            Assert.That(matching.ExistingListenerMatchesTarget, Is.True);

            Assert.That(ScanListener("set_sprite", "1", 600).ExistingListenerMatchesTarget, Is.False);
            Assert.That(ScanListener("set_text", "2", 600).ExistingListenerMatchesTarget, Is.False);
            Assert.That(ScanListener("set_text", "0", 600).ExistingListenerMatchesTarget, Is.False);
            Assert.That(ScanListener("set_text", "1", 999).ExistingListenerMatchesTarget, Is.False);
            Assert.That(ScanListener("set_text", null, 600).ExistingListenerMatchesTarget, Is.False);
        }

        [Test]
        public void Scan_SpriteTargetReadsOnlyTheSpriteLocalizer()
        {
            const string yaml =
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1 &100\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 400}\n" +
                "  - component: {fileID: 500}\n" +
                "  - component: {fileID: 600}\n" +
                "  - component: {fileID: 700}\n" +
                "  - component: {fileID: 701}\n" +
                "  m_Name: Root\n" +
                "--- !u!4 &400\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Father: {fileID: 0}\n" +
                "--- !u!114 &500\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  mTerm: Sprites/Icon\n" +
                "  mLocalizeOnAwake: 1\n" +
                "--- !u!212 &600\n" +
                "SpriteRenderer:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Sprite: {fileID: 0}\n" +
                "--- !u!114 &700\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_StringReference:\n" +
                "    m_TableReference:\n" +
                "      m_TableCollectionName: UI\n" +
                "    m_TableEntryReference:\n" +
                "      m_Key: WrongKind\n" +
                "  m_UpdateString:\n" +
                "    m_PersistentCalls:\n" +
                "      m_Calls: []\n" +
                "--- !u!114 &701\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_AssetReference:\n" +
                "    m_TableReference:\n" +
                "      m_TableCollectionName: Sprites\n" +
                "    m_TableEntryReference:\n" +
                "      m_Key: Icon\n" +
                "  m_UpdateAsset:\n" +
                "    m_PersistentCalls:\n" +
                "      m_Calls:\n" +
                "      - m_Target: {fileID: 600}\n" +
                "        m_MethodName: set_sprite\n" +
                "        m_Mode: 6\n" +
                "        m_CallState: 1\n";

            YamlSceneScanResult result = YamlScenePrefabScanner.Scan(yaml, "Assets/Sprite.prefab");

            PlannedComponentAction component = result.Components[0];
            Assert.That(component.TargetLocalizerType, Is.EqualTo(LocalizerComponentKind.LocalizeSpriteEvent));
            Assert.That(component.HasExistingLocalizer, Is.True);
            Assert.That(component.ExistingLocalizerType, Is.EqualTo(LocalizerComponentKind.LocalizeSpriteEvent));
            Assert.That(component.ExistingLocalizerTable, Is.EqualTo("Sprites"));
            Assert.That(component.ExistingLocalizerKey, Is.EqualTo("Icon"));
            Assert.That(component.ExistingListenerMatchesTarget, Is.True);
        }

        private static PlannedComponentAction ScanListener(string methodName, string callState, long targetFileId)
        {
            string callStateLine = callState == null
                ? string.Empty
                : "        m_CallState: " + callState + "\n";

            string yaml =
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1 &100\n" +
                "GameObject:\n" +
                "  m_Component:\n" +
                "  - component: {fileID: 400}\n" +
                "  - component: {fileID: 500}\n" +
                "  - component: {fileID: 600}\n" +
                "  - component: {fileID: 700}\n" +
                "  m_Name: Root\n" +
                "--- !u!4 &400\n" +
                "Transform:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_Father: {fileID: 0}\n" +
                "--- !u!114 &500\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  mTerm: UI/Play\n" +
                "  mLocalizeOnAwake: 1\n" +
                "--- !u!114 &600\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_text: Play\n" +
                "  m_fontAsset: {fileID: 0}\n" +
                "--- !u!114 &700\n" +
                "MonoBehaviour:\n" +
                "  m_GameObject: {fileID: 100}\n" +
                "  m_StringReference:\n" +
                "    m_TableReference:\n" +
                "      m_TableCollectionName: UI\n" +
                "    m_TableEntryReference:\n" +
                "      m_Key: Menu/Play\n" +
                "  m_UpdateString:\n" +
                "    m_PersistentCalls:\n" +
                "      m_Calls:\n" +
                "      - m_Target: {fileID: " + targetFileId + "}\n" +
                "        m_MethodName: " + methodName + "\n" +
                "        m_Mode: 6\n" +
                callStateLine;

            YamlSceneScanResult result = YamlScenePrefabScanner.Scan(yaml, "Assets/Listener.prefab");
            Assert.That(result.Components.Count, Is.EqualTo(1));
            return result.Components[0];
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
