using System;
using System.Collections.Generic;
using System.IO;
using LocSuite.I2Migrator.Editor.Model;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Localization.Components;
using UnityEngine.SceneManagement;

namespace LocSuite.I2Migrator.Editor.Scanning
{
    /// <summary>
    /// Combined scene/prefab scan output. Components are deterministic and contain both live
    /// SerializedObject findings and YAML-only findings from missing I2 scripts.
    /// </summary>
    public sealed class ScenePrefabScanResult
    {
        public List<PlannedComponentAction> Components { get; set; } = new List<PlannedComponentAction>();

        public List<ManualReviewItem> ManualReviewItems { get; set; } = new List<ManualReviewItem>();

        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// Project scanner for scenes, prefabs, and optional C# scripts. Scanning is strictly
    /// read-only: it never saves, dirties, opens, or otherwise mutates project assets.
    /// </summary>
    public static class ScenePrefabScanner
    {
        /// <summary>
        /// Scans every .prefab and .unity file under the configured roots, or the explicit
        /// project-relative asset paths when supplied. Explicit package paths are honored;
        /// package content discovered only through broad roots is skipped.
        /// </summary>
        public static ScenePrefabScanResult ScanAssets(
            MigrationOptions options,
            IReadOnlyList<string> explicitAssetPaths = null)
        {
            MigrationOptions effectiveOptions = options ?? new MigrationOptions();
            ScenePrefabScanResult result = new ScenePrefabScanResult();
            List<string> assetPaths = CollectAssetPaths(
                effectiveOptions,
                explicitAssetPaths,
                new[] { ".prefab", ".unity" },
                result.ManualReviewItems);

            HashSet<string> liveKeys = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> yamlKeys = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < assetPaths.Count; i++)
            {
                string assetPath = assetPaths[i];
                string fullPath = ToFullPath(assetPath);
                if (!File.Exists(fullPath))
                {
                    result.Warnings.Add("Asset not found and was skipped: " + assetPath);
                    continue;
                }

                YamlSceneScanResult yamlResult = null;
                try
                {
                    yamlResult = YamlScenePrefabScanner.ScanFile(fullPath, assetPath);
                }
                catch (Exception ex)
                {
                    result.Warnings.Add("YAML scan failed for '" + assetPath + "': " + ex.Message);
                }

                List<PlannedComponentAction> yamlComponents = new List<PlannedComponentAction>();
                if (yamlResult != null)
                {
                    for (int componentIndex = 0; componentIndex < yamlResult.Components.Count; componentIndex++)
                    {
                        PlannedComponentAction component = yamlResult.Components[componentIndex];
                        yamlKeys.Add(BuildIdentity(component));
                        yamlComponents.Add(component);
                    }

                    result.ManualReviewItems.AddRange(yamlResult.ManualReviewItems);
                    result.Warnings.AddRange(yamlResult.Warnings);
                }

                List<PlannedComponentAction> liveComponents;
                List<ManualReviewItem> liveReviews;
                bool hasMissingScripts;
                Dictionary<long, LiveLocalizerState> liveLocalizerStates;
                ScanLiveAsset(assetPath, out liveComponents, out liveReviews, out hasMissingScripts, out liveLocalizerStates);
                result.ManualReviewItems.AddRange(liveReviews);
                ApplyLiveLocalizerStates(yamlComponents, liveLocalizerStates);

                for (int componentIndex = 0; componentIndex < yamlComponents.Count; componentIndex++)
                {
                    result.Components.Add(yamlComponents[componentIndex]);
                }

                for (int componentIndex = 0; componentIndex < liveComponents.Count; componentIndex++)
                {
                    PlannedComponentAction component = liveComponents[componentIndex];
                    string identity = BuildIdentity(component);
                    if (liveKeys.Add(identity) && !yamlKeys.Contains(identity))
                    {
                        result.Components.Add(component);
                    }
                }
            }

            SortAndDeduplicate(result);
            return result;
        }

        /// <summary>
        /// Extracts the I2 Localize shape from any live SerializedObject. The object is treated
        /// purely by serialized field names and types, so no I2 assembly reference is needed.
        /// </summary>
        internal static bool TryExtractFromSerializedObject(
            SerializedObject so,
            string assetPath,
            string assetKind,
            string hierarchyPath,
            long componentFileId,
            TargetComponentKind targetKind,
            long targetComponentFileId,
            bool hasExistingLocalizer,
            string existingTable,
            string existingKey,
            int existingListenerCount,
            out PlannedComponentAction action,
            List<ManualReviewItem> reviewItems)
        {
            LocalizerComponentKind existingType = hasExistingLocalizer
                ? (targetKind == TargetComponentKind.UiImage || targetKind == TargetComponentKind.SpriteRenderer
                    ? LocalizerComponentKind.LocalizeSpriteEvent
                    : targetKind == TargetComponentKind.Unknown
                        ? LocalizerComponentKind.None
                        : LocalizerComponentKind.LocalizeStringEvent)
                : LocalizerComponentKind.None;
            return TryExtractFromSerializedObject(
                so,
                assetPath,
                assetKind,
                hierarchyPath,
                componentFileId,
                targetKind,
                targetComponentFileId,
                hasExistingLocalizer,
                existingTable,
                existingKey,
                existingListenerCount,
                out action,
                reviewItems,
                existingType,
                false);
        }

        internal static bool TryExtractFromSerializedObject(
            SerializedObject so,
            string assetPath,
            string assetKind,
            string hierarchyPath,
            long componentFileId,
            TargetComponentKind targetKind,
            long targetComponentFileId,
            bool hasExistingLocalizer,
            string existingTable,
            string existingKey,
            int existingListenerCount,
            out PlannedComponentAction action,
            List<ManualReviewItem> reviewItems,
            LocalizerComponentKind existingLocalizerType,
            bool existingListenerMatchesTarget)
        {
            action = null;
            if (so == null)
            {
                return false;
            }

            SerializedProperty termProperty = so.FindProperty("mTerm");
            SerializedProperty secondaryProperty = so.FindProperty("mTermSecondary");
            if (termProperty == null ||
                termProperty.propertyType != SerializedPropertyType.String ||
                secondaryProperty == null ||
                secondaryProperty.propertyType != SerializedPropertyType.String)
            {
                return false;
            }

            string primaryTerm = termProperty.stringValue ?? string.Empty;
            string secondaryTerm = secondaryProperty.stringValue ?? string.Empty;
            bool hasCallback = CountPersistentListeners(so.FindProperty("LocalizeCallBack")) > 0;

            action = new PlannedComponentAction
            {
                AssetPath = assetPath ?? string.Empty,
                AssetKind = assetKind ?? string.Empty,
                HierarchyPath = hierarchyPath ?? string.Empty,
                ComponentFileId = componentFileId,
                TargetComponentFileId = targetComponentFileId,
                PrimaryTerm = primaryTerm,
                SecondaryTerm = secondaryTerm,
                TargetComponentType = targetKind,
                TargetLocalizerType = targetKind == TargetComponentKind.UiImage ||
                                      targetKind == TargetComponentKind.SpriteRenderer
                    ? LocalizerComponentKind.LocalizeSpriteEvent
                    : targetKind == TargetComponentKind.Unknown
                        ? LocalizerComponentKind.None
                        : LocalizerComponentKind.LocalizeStringEvent,
                HasCallback = hasCallback,
                ScanSource = ComponentScanSource.SerializedObject,
                HasExistingLocalizer = hasExistingLocalizer,
                ExistingLocalizerType = existingLocalizerType,
                ExistingListenerMatchesTarget = existingListenerMatchesTarget,
                ExistingLocalizerTable = existingTable ?? string.Empty,
                ExistingLocalizerKey = existingKey ?? string.Empty,
                ExistingListenerCount = existingListenerCount
            };

            if (!string.IsNullOrEmpty(secondaryTerm))
            {
                reviewItems?.Add(new ManualReviewItem(
                    ManualReviewCategory.SecondaryTermFontOverride,
                    ManualReviewSeverity.ActionRequired,
                    assetPath ?? string.Empty,
                    hierarchyPath ?? string.Empty,
                    primaryTerm,
                    string.Empty,
                    secondaryTerm,
                    "Rebuild the per-language font or sprite swap with a LocSuite asset table or a LocalizedFont variable.",
                    "I2 switches fonts through mTermSecondary. Unity Localization has no direct equivalent, " +
                    "so this object needs a per-language font asset before the I2 component can be removed."));
            }

            if (hasCallback)
            {
                reviewItems?.Add(new ManualReviewItem(
                    ManualReviewCategory.CustomCallback,
                    ManualReviewSeverity.ActionRequired,
                    assetPath ?? string.Empty,
                    hierarchyPath ?? string.Empty,
                    primaryTerm,
                    string.Empty,
                    "LocalizeCallBack",
                    "Move the callback to the StringChanged or AssetChanged event of the new localizer.",
                    "I2 LocalizeCallBack listeners run after the term changes. The replacement event fires " +
                    "with a different signature, so the handler needs a manual review."));
            }

            if (targetKind == TargetComponentKind.Unknown)
            {
                reviewItems?.Add(new ManualReviewItem(
                    ManualReviewCategory.MissingComponentTarget,
                    ManualReviewSeverity.ActionRequired,
                    assetPath ?? string.Empty,
                    hierarchyPath ?? string.Empty,
                    primaryTerm,
                    string.Empty,
                    primaryTerm,
                    "Add a TMP_Text, UI.Text, UI.Image, or SpriteRenderer to the object before migrating.",
                    "No sibling component on this GameObject can receive a localized value, so the I2 " +
                    "Localize component cannot be replaced automatically."));
            }

            return true;
        }

        /// <summary>
        /// Scans .cs files under the configured roots or explicit paths and returns one merged
        /// usage result. Package scripts are only scanned when explicitly targeted.
        /// </summary>
        public static CSharpUsageScanResult ScanCSharpScripts(
            MigrationOptions options,
            IReadOnlyList<string> explicitScriptPaths = null)
        {
            MigrationOptions effectiveOptions = options ?? new MigrationOptions();
            CSharpUsageScanResult merged = new CSharpUsageScanResult();
            List<string> paths = CollectAssetPaths(
                effectiveOptions,
                explicitScriptPaths,
                new[] { ".cs" },
                merged.ManualReviewItems);

            for (int i = 0; i < paths.Count; i++)
            {
                string assetPath = paths[i];
                string fullPath = ToFullPath(assetPath);
                if (!File.Exists(fullPath))
                {
                    AddCSharpScanWarning(merged, assetPath, "C# script not found and was skipped: " + assetPath);
                    continue;
                }

                try
                {
                    CSharpUsageScanResult result = CSharpUsageScanner.ScanFile(fullPath, assetPath);
                    merged.Usages.AddRange(result.Usages);
                    merged.ManualReviewItems.AddRange(result.ManualReviewItems);
                    merged.Warnings.AddRange(result.Warnings);
                }
                catch (Exception ex)
                {
                    AddCSharpScanWarning(
                        merged,
                        assetPath,
                        "C# scan failed for '" + assetPath + "': " + ex.Message);
                }
            }

            merged.Usages.Sort(CompareUsages);
            merged.ManualReviewItems.Sort(CompareReviewItems);
            merged.Warnings.Sort(StringComparer.Ordinal);
            return merged;
        }

        private static void AddCSharpScanWarning(
            CSharpUsageScanResult merged,
            string assetPath,
            string warning)
        {
            if (merged == null || string.IsNullOrEmpty(warning))
            {
                return;
            }

            merged.Warnings.Add(warning);
            merged.ManualReviewItems.Add(new ManualReviewItem(
                ManualReviewCategory.YamlParseFallback,
                ManualReviewSeverity.Warning,
                assetPath ?? string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                warning,
                "Inspect the unreadable script manually for I2 Localization API usage.",
                "The C# scanner could not read this file, so I2 API calls in it may have been missed."));
        }

        internal static string ToFullPath(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return string.Empty;
            }

            string normalized = assetPath.Replace('\\', '/');
            if (Path.IsPathRooted(normalized))
            {
                return Path.GetFullPath(normalized);
            }

            return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), normalized));
        }

        internal static string ToProjectRelativePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            string normalized = path.Replace('\\', '/');
            if (!Path.IsPathRooted(normalized))
            {
                return normalized.TrimStart('/');
            }

            string projectRoot = Directory.GetCurrentDirectory().Replace('\\', '/').TrimEnd('/') + "/";
            string full = Path.GetFullPath(normalized).Replace('\\', '/');
            if (full.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
            {
                return full.Substring(projectRoot.Length);
            }

            return full;
        }

        private static List<string> CollectAssetPaths(
            MigrationOptions options,
            IReadOnlyList<string> explicitPaths,
            string[] extensions,
            List<ManualReviewItem> reviewItems = null)
        {
            SortedSet<string> paths = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            if (explicitPaths != null && explicitPaths.Count > 0)
            {
                for (int i = 0; i < explicitPaths.Count; i++)
                {
                    AddPathOrChildren(paths, explicitPaths[i], extensions, true, reviewItems);
                }
            }
            else
            {
                List<string> roots = options.AssetSearchRoots ?? new List<string>();
                for (int i = 0; i < roots.Count; i++)
                {
                    AddPathOrChildren(paths, roots[i], extensions, false, reviewItems);
                }
            }

            return new List<string>(paths);
        }

        private static void AddPathOrChildren(
            SortedSet<string> paths,
            string inputPath,
            string[] extensions,
            bool explicitTarget,
            List<ManualReviewItem> reviewItems = null)
        {
            if (string.IsNullOrEmpty(inputPath))
            {
                return;
            }

            if (!explicitTarget)
            {
                string rejectionReason;
                if (!TryValidateAssetSearchRoot(inputPath, out rejectionReason))
                {
                    reviewItems?.Add(new ManualReviewItem(
                        ManualReviewCategory.InvalidConfiguration,
                        ManualReviewSeverity.ActionRequired,
                        inputPath,
                        string.Empty,
                        string.Empty,
                        string.Empty,
                        inputPath,
                        "Use a project-relative folder under 'Assets', such as 'Assets' or 'Assets/Subfolder', then rerun the scan.",
                        "The asset search root '" + inputPath + "' " + rejectionReason +
                        ", so it was rejected before any file was scanned."));
                    return;
                }
            }

            string projectRelative = ToProjectRelativePath(inputPath);
            if (!explicitTarget && projectRelative.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string fullPath = ToFullPath(projectRelative);
            if (File.Exists(fullPath))
            {
                if (HasExtension(fullPath, extensions))
                {
                    paths.Add(ToProjectRelativePath(fullPath));
                }

                return;
            }

            if (!Directory.Exists(fullPath))
            {
                return;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(fullPath, "*", SearchOption.AllDirectories);
            }
            catch (Exception)
            {
                return;
            }

            for (int i = 0; i < files.Length; i++)
            {
                string relative = ToProjectRelativePath(files[i]);
                if (!explicitTarget && relative.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (HasExtension(files[i], extensions))
                {
                    paths.Add(relative);
                }
            }
        }

        private static bool TryValidateAssetSearchRoot(string inputPath, out string rejectionReason)
        {
            rejectionReason = null;
            string normalized = (inputPath ?? string.Empty).Replace('\\', '/').Trim();
            if (normalized.Length == 0)
            {
                rejectionReason = "is empty";
                return false;
            }

            string[] segments = normalized.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                if (string.Equals(segments[i], "..", StringComparison.Ordinal))
                {
                    rejectionReason = "contains a '..' segment";
                    return false;
                }
            }

            string candidate;
            string assetsRoot;
            try
            {
                string projectRoot = Path.GetFullPath(Directory.GetCurrentDirectory());
                assetsRoot = Path.GetFullPath(Path.Combine(projectRoot, "Assets"));
                candidate = Path.IsPathRooted(normalized)
                    ? Path.GetFullPath(normalized)
                    : Path.GetFullPath(Path.Combine(projectRoot, normalized));
            }
            catch (Exception ex)
            {
                rejectionReason = "is not a valid path (" + ex.Message + ")";
                return false;
            }

            if (!IsInsideDirectory(candidate, assetsRoot))
            {
                rejectionReason = "resolves outside the project Assets folder";
                return false;
            }

            return true;
        }

        private static bool IsInsideDirectory(string candidate, string directory)
        {
            string root = (directory ?? string.Empty).Replace('\\', '/').TrimEnd('/');
            string full = (candidate ?? string.Empty).Replace('\\', '/').TrimEnd('/');
            return string.Equals(full, root, StringComparison.OrdinalIgnoreCase) ||
                   full.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasExtension(string path, string[] extensions)
        {
            string extension = Path.GetExtension(path);
            for (int i = 0; i < extensions.Length; i++)
            {
                if (string.Equals(extension, extensions[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static void ScanLiveAsset(
            string assetPath,
            out List<PlannedComponentAction> components,
            out List<ManualReviewItem> reviewItems,
            out bool hasMissingScripts,
            out Dictionary<long, LiveLocalizerState> localizerStates)
        {
            components = new List<PlannedComponentAction>();
            reviewItems = new List<ManualReviewItem>();
            localizerStates = new Dictionary<long, LiveLocalizerState>();
            hasMissingScripts = false;

            string extension = Path.GetExtension(assetPath);
            if (string.Equals(extension, ".prefab", StringComparison.OrdinalIgnoreCase))
            {
                GameObject root = AssetDatabase.LoadMainAssetAtPath(assetPath) as GameObject;
                if (root != null)
                {
                    string rootIndex = root.transform.GetSiblingIndex().ToString();
                    ScanGameObjectTree(root.transform, assetPath, "Prefab", components, reviewItems, ref hasMissingScripts, rootIndex, localizerStates);
                }

                return;
            }

            if (!string.Equals(extension, ".unity", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.IsValid() ||
                    !string.Equals(scene.path, assetPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                GameObject[] roots = scene.GetRootGameObjects();
                for (int rootIndex = 0; rootIndex < roots.Length; rootIndex++)
                {
                    ScanGameObjectTree(roots[rootIndex].transform, assetPath, "Scene", components, reviewItems, ref hasMissingScripts, rootIndex.ToString(), localizerStates);
                }
            }
        }

        private static void ScanGameObjectTree(
            Transform transform,
            string assetPath,
            string assetKind,
            List<PlannedComponentAction> components,
            List<ManualReviewItem> reviewItems,
            ref bool hasMissingScripts,
            string hierarchyIndexPath,
            Dictionary<long, LiveLocalizerState> localizerStates = null)
        {
            GameObject gameObject = transform.gameObject;
            string hierarchyPath = BuildHierarchyPath(transform);

            Component[] allComponents = gameObject.GetComponents<Component>();
            TargetComponentKind targetKind = TargetComponentKind.Unknown;
            Component targetComponent = null;
            int compatibleTargetCount = 0;
            for (int i = 0; i < allComponents.Length; i++)
            {
                Component component = allComponents[i];
                if (component == null)
                {
                    hasMissingScripts = true;
                    continue;
                }

                TargetComponentKind kind = ClassifyTargetComponent(component);
                if (kind == TargetComponentKind.Unknown)
                {
                    continue;
                }

                compatibleTargetCount++;
                if (targetComponent == null)
                {
                    targetKind = kind;
                    targetComponent = component;
                }
            }

            bool hasAmbiguousTarget = compatibleTargetCount > 1;
            long gameObjectFileId = GetPersistentFileId(gameObject);
            long targetComponentFileId = GetPersistentFileId(targetComponent);

            bool hasLocalizer;
            LocalizerComponentKind existingLocalizerType;
            string existingTable;
            string existingKey;
            int listenerCount;
            bool existingListenerMatchesTarget;
            ReadExistingLocalizer(
                allComponents,
                targetKind,
                targetComponent,
                targetComponentFileId,
                out hasLocalizer,
                out existingLocalizerType,
                out existingTable,
                out existingKey,
                out listenerCount,
                out existingListenerMatchesTarget);

            if (hasLocalizer && gameObjectFileId != 0 && localizerStates != null)
            {
                localizerStates[gameObjectFileId] = new LiveLocalizerState
                {
                    ExistingLocalizerType = existingLocalizerType,
                    Table = existingTable,
                    Key = existingKey,
                    ListenerCount = listenerCount,
                    ListenerMatchesTarget = existingListenerMatchesTarget
                };
            }

            bool ambiguityReviewAdded = false;
            MonoBehaviour[] behaviours = gameObject.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour == null)
                {
                    hasMissingScripts = true;
                    continue;
                }

                SerializedObject serializedObject;
                try
                {
                    serializedObject = new SerializedObject(behaviour);
                }
                catch (Exception)
                {
                    continue;
                }

                PlannedComponentAction action;
                if (TryExtractFromSerializedObject(
                        serializedObject,
                        assetPath,
                        assetKind,
                        hierarchyPath,
                        GetPersistentFileId(behaviour),
                        targetKind,
                        targetComponentFileId,
                        hasLocalizer,
                        existingTable,
                        existingKey,
                        listenerCount,
                        out action,
                        reviewItems,
                        existingLocalizerType,
                        existingListenerMatchesTarget))
                {
                    action.GameObjectFileId = gameObjectFileId;
                    action.HierarchyIndexPath = hierarchyIndexPath ?? string.Empty;
                    action.HasAmbiguousTarget = hasAmbiguousTarget;
                    components.Add(action);

                    if (hasAmbiguousTarget && !ambiguityReviewAdded)
                    {
                        ambiguityReviewAdded = true;
                        reviewItems?.Add(new ManualReviewItem(
                            ManualReviewCategory.MissingComponentTarget,
                            ManualReviewSeverity.ActionRequired,
                            assetPath ?? string.Empty,
                            hierarchyPath ?? string.Empty,
                            action.PrimaryTerm,
                            string.Empty,
                            targetKind.ToString(),
                            "Keep exactly one compatible target component on this GameObject, then re-run the scan.",
                            "More than one compatible target component (TMP_Text, UI.Text, UI.Image, or " +
                            "SpriteRenderer) sits on this GameObject, so the migrator cannot pick a sibling safely."));
                    }
                }
            }

            for (int childIndex = 0; childIndex < transform.childCount; childIndex++)
            {
                Transform child = transform.GetChild(childIndex);
                string childIndexPath = (hierarchyIndexPath ?? string.Empty) + "/" + child.GetSiblingIndex().ToString();
                ScanGameObjectTree(
                    child,
                    assetPath,
                    assetKind,
                    components,
                    reviewItems,
                    ref hasMissingScripts,
                    childIndexPath,
                    localizerStates);
            }
        }

        private static void ApplyLiveLocalizerStates(
            List<PlannedComponentAction> yamlComponents,
            Dictionary<long, LiveLocalizerState> localizerStates)
        {
            if (yamlComponents == null || localizerStates == null || localizerStates.Count == 0)
            {
                return;
            }

            for (int i = 0; i < yamlComponents.Count; i++)
            {
                PlannedComponentAction component = yamlComponents[i];
                LiveLocalizerState state;
                if (component == null ||
                    component.GameObjectFileId == 0 ||
                    !localizerStates.TryGetValue(component.GameObjectFileId, out state))
                {
                    continue;
                }

                component.HasExistingLocalizer = true;
                component.ExistingLocalizerType = state.ExistingLocalizerType;
                component.ExistingLocalizerTable = state.Table ?? string.Empty;
                component.ExistingLocalizerKey = state.Key ?? string.Empty;
                component.ExistingListenerCount = state.ListenerCount;
                component.ExistingListenerMatchesTarget = state.ListenerMatchesTarget;
            }
        }

        private sealed class LiveLocalizerState
        {
            public LocalizerComponentKind ExistingLocalizerType { get; set; }
            public string Table { get; set; }
            public string Key { get; set; }
            public int ListenerCount { get; set; }
            public bool ListenerMatchesTarget { get; set; }
        }

        private static long GetPersistentFileId(UnityEngine.Object unityObject)
        {
            if (unityObject == null)
            {
                return 0;
            }

            string ignoredGuid;
            long localId;
            return AssetDatabase.TryGetGUIDAndLocalFileIdentifier(unityObject, out ignoredGuid, out localId)
                ? localId
                : 0;
        }

        private static TargetComponentKind ClassifyTargetComponent(Component component)
        {
            string typeName = component.GetType().FullName ?? string.Empty;
            if (typeName == "TMPro.TMP_Text" || component is TMPro.TMP_Text)
            {
                return TargetComponentKind.TmpText;
            }

            if (typeName == "UnityEngine.UI.Text" || component is UnityEngine.UI.Text)
            {
                return TargetComponentKind.LegacyText;
            }

            if (typeName == "UnityEngine.UI.Image" || component is UnityEngine.UI.Image)
            {
                return TargetComponentKind.UiImage;
            }

            if (component is SpriteRenderer)
            {
                return TargetComponentKind.SpriteRenderer;
            }

            return TargetComponentKind.Unknown;
        }

        private static void ReadExistingLocalizer(
            Component[] components,
            TargetComponentKind targetKind,
            Component targetComponent,
            long targetFileId,
            out bool hasLocalizer,
            out LocalizerComponentKind localizerType,
            out string table,
            out string key,
            out int listenerCount,
            out bool listenerMatchesTarget)
        {
            hasLocalizer = false;
            localizerType = LocalizerComponentKind.None;
            table = string.Empty;
            key = string.Empty;
            listenerCount = 0;
            listenerMatchesTarget = false;

            LocalizerComponentKind desired =
                targetKind == TargetComponentKind.UiImage || targetKind == TargetComponentKind.SpriteRenderer
                    ? LocalizerComponentKind.LocalizeSpriteEvent
                    : targetKind == TargetComponentKind.TmpText || targetKind == TargetComponentKind.LegacyText
                        ? LocalizerComponentKind.LocalizeStringEvent
                        : LocalizerComponentKind.None;
            if (desired == LocalizerComponentKind.None)
            {
                return;
            }

            for (int i = 0; i < components.Length; i++)
            {
                Component component = components[i];
                if (component == null)
                {
                    continue;
                }

                LocalizeStringEvent stringLocalizer = component as LocalizeStringEvent;
                LocalizeSpriteEvent spriteLocalizer = component as LocalizeSpriteEvent;
                LocalizerComponentKind candidateKind = stringLocalizer != null
                    ? LocalizerComponentKind.LocalizeStringEvent
                    : spriteLocalizer != null
                        ? LocalizerComponentKind.LocalizeSpriteEvent
                        : LocalizerComponentKind.None;
                if (candidateKind != desired)
                {
                    continue;
                }

                SerializedObject serializedObject = new SerializedObject(component);
                string referencePath = candidateKind == LocalizerComponentKind.LocalizeStringEvent
                    ? "m_StringReference"
                    : "m_AssetReference";
                string eventPath = candidateKind == LocalizerComponentKind.LocalizeStringEvent
                    ? "m_UpdateString"
                    : "m_UpdateAsset";
                string candidateTable = FindNestedString(serializedObject, referencePath, "m_TableReference.m_TableCollectionName");
                string candidateKey = FindNestedString(serializedObject, referencePath, "m_TableEntryReference.m_Key");
                int candidateListenerCount = CountPersistentListeners(serializedObject.FindProperty(eventPath));

                UnityEventBase unityEvent = stringLocalizer != null
                    ? (UnityEventBase)stringLocalizer.OnUpdateString
                    : spriteLocalizer.OnUpdateAsset;
                string expectedMethod = candidateKind == LocalizerComponentKind.LocalizeSpriteEvent
                    ? "set_sprite"
                    : "set_text";
                bool candidateMatches = HasMatchingLiveListener(
                    unityEvent,
                    targetComponent,
                    targetFileId,
                    expectedMethod);

                // Prefer the localizer that already drives the scanned target, but still inspect
                // every same-kind localizer before choosing. This keeps same-name sibling objects
                // and multi-localizer objects deterministic.
                if (!hasLocalizer || (candidateMatches && !listenerMatchesTarget))
                {
                    hasLocalizer = true;
                    localizerType = candidateKind;
                    table = candidateTable;
                    key = candidateKey;
                    listenerCount = candidateListenerCount;
                    listenerMatchesTarget = candidateMatches;
                }
            }
        }

        private static bool HasMatchingLiveListener(
            UnityEventBase unityEvent,
            Component targetComponent,
            long targetFileId,
            string expectedMethod)
        {
            if (unityEvent == null)
            {
                return false;
            }

            for (int i = 0; i < unityEvent.GetPersistentEventCount(); i++)
            {
                if (unityEvent.GetPersistentListenerState(i) != UnityEventCallState.EditorAndRuntime ||
                    !string.Equals(unityEvent.GetPersistentMethodName(i), expectedMethod, StringComparison.Ordinal))
                {
                    continue;
                }

                UnityEngine.Object persistentTarget = unityEvent.GetPersistentTarget(i);
                if (persistentTarget == null)
                {
                    continue;
                }

                if (targetComponent != null && persistentTarget == targetComponent)
                {
                    return true;
                }

                if (targetFileId != 0 && GetPersistentFileId(persistentTarget) == targetFileId)
                {
                    return true;
                }
            }

            return false;
        }

        private static string FindNestedString(SerializedObject serializedObject, string rootPath, string nestedPath)
        {
            SerializedProperty root = serializedObject.FindProperty(rootPath);
            if (root == null)
            {
                return string.Empty;
            }

            string[] parts = nestedPath.Split('.');
            SerializedProperty current = root;
            for (int i = 0; i < parts.Length; i++)
            {
                current = current.FindPropertyRelative(parts[i]);
                if (current == null)
                {
                    return string.Empty;
                }
            }

            return current.propertyType == SerializedPropertyType.String ? current.stringValue ?? string.Empty : string.Empty;
        }

        private static int CountPersistentListeners(SerializedProperty unityEventProperty)
        {
            if (unityEventProperty == null)
            {
                return 0;
            }

            SerializedProperty calls = unityEventProperty.FindPropertyRelative("m_PersistentCalls.m_Calls");
            return calls != null && calls.isArray ? calls.arraySize : 0;
        }

        private static string BuildHierarchyPath(Transform transform)
        {
            if (transform == null)
            {
                return string.Empty;
            }

            string path = transform.name;
            Transform current = transform.parent;
            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }

            return path;
        }

        private static string BuildIdentity(PlannedComponentAction component)
        {
            if (component == null)
            {
                return string.Empty;
            }

            if (component.ComponentFileId != 0)
            {
                return component.AssetPath + "|file:" + component.ComponentFileId;
            }

            string objectKey = !string.IsNullOrEmpty(component.HierarchyIndexPath)
                ? "index:" + component.HierarchyIndexPath
                : "path:" + component.HierarchyPath;
            return component.AssetPath + "|" + objectKey + "|term:" + component.PrimaryTerm;
        }

        private static void SortAndDeduplicate(ScenePrefabScanResult result)
        {
            Dictionary<string, PlannedComponentAction> unique = new Dictionary<string, PlannedComponentAction>(StringComparer.Ordinal);
            for (int i = 0; i < result.Components.Count; i++)
            {
                PlannedComponentAction component = result.Components[i];
                if (component == null)
                {
                    continue;
                }

                string key = BuildIdentity(component);
                PlannedComponentAction existing;
                if (!unique.TryGetValue(key, out existing) ||
                    existing.ScanSource == ComponentScanSource.YamlFallback)
                {
                    unique[key] = component;
                }
            }

            result.Components.Clear();
            result.Components.AddRange(unique.Values);
            result.Components.Sort(CompareComponents);
            result.ManualReviewItems.Sort(CompareReviewItems);
            result.Warnings.Sort(StringComparer.Ordinal);
        }

        private static int CompareComponents(PlannedComponentAction left, PlannedComponentAction right)
        {
            int compare = string.CompareOrdinal(left.AssetPath, right.AssetPath);
            if (compare != 0)
            {
                return compare;
            }

            compare = CompareHierarchyIndexPaths(left.HierarchyIndexPath, right.HierarchyIndexPath);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.HierarchyPath, right.HierarchyPath);
            if (compare != 0)
            {
                return compare;
            }

            compare = left.ComponentFileId.CompareTo(right.ComponentFileId);
            if (compare != 0)
            {
                return compare;
            }

            return string.CompareOrdinal(left.PrimaryTerm, right.PrimaryTerm);
        }

        private static int CompareHierarchyIndexPaths(string left, string right)
        {
            if (string.IsNullOrEmpty(left) && string.IsNullOrEmpty(right))
            {
                return 0;
            }

            if (string.IsNullOrEmpty(left))
            {
                return 1;
            }

            if (string.IsNullOrEmpty(right))
            {
                return -1;
            }

            string[] leftParts = left.Split('/');
            string[] rightParts = right.Split('/');
            int count = leftParts.Length < rightParts.Length ? leftParts.Length : rightParts.Length;
            for (int i = 0; i < count; i++)
            {
                int leftNumber;
                int rightNumber;
                bool leftNumeric = int.TryParse(leftParts[i], out leftNumber);
                bool rightNumeric = int.TryParse(rightParts[i], out rightNumber);
                int compare;
                if (leftNumeric && rightNumeric)
                {
                    compare = leftNumber.CompareTo(rightNumber);
                }
                else
                {
                    compare = string.CompareOrdinal(leftParts[i], rightParts[i]);
                }

                if (compare != 0)
                {
                    return compare;
                }
            }

            return leftParts.Length.CompareTo(rightParts.Length);
        }

        private static int CompareUsages(PlannedCSharpUsage left, PlannedCSharpUsage right)
        {
            int compare = string.CompareOrdinal(left.AssetPath, right.AssetPath);
            if (compare != 0)
            {
                return compare;
            }

            compare = left.LineNumber.CompareTo(right.LineNumber);
            if (compare != 0)
            {
                return compare;
            }

            return string.CompareOrdinal(left.Symbol, right.Symbol);
        }

        private static int CompareReviewItems(ManualReviewItem left, ManualReviewItem right)
        {
            int compare = left.Category.CompareTo(right.Category);
            if (compare != 0)
            {
                return compare;
            }

            compare = left.Severity.CompareTo(right.Severity);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.SourcePath, right.SourcePath);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.ObjectPath, right.ObjectPath);
            if (compare != 0)
            {
                return compare;
            }

            return string.CompareOrdinal(left.TermKey, right.TermKey);
        }
    }
}
