using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using LocSuite.I2Migrator.Editor.Model;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Localization.Components;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LocSuite.I2Migrator.Editor.Execution
{
    /// <summary>
    /// Applies planned component migrations to prefabs and scenes. I2 components are handled
    /// only through their serialized shape or as missing-script slots; this class never needs
    /// an I2 assembly to compile or run.
    /// </summary>
    public static class ComponentMigrator
    {
        private const string DirtySceneMessage =
            "Save or discard unsaved changes in open scenes before migrating scene assets.";

        public static void MigrateComponents(
            MigrationPlan plan,
            MigrationOptions options,
            List<string> mutatedAssets,
            List<ManualReviewItem> runtimeReviewItems,
            out int modifiedComponents)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            modifiedComponents = 0;
            MigrationOptions effectiveOptions = options ?? new MigrationOptions();
            Dictionary<string, List<PlannedComponentAction>> byAsset = GroupActions(plan);
            ThrowIfSceneMigrationHasDirtyOpenScene(byAsset);

            List<string> assetPaths = new List<string>(byAsset.Keys);
            assetPaths.Sort(StringComparer.Ordinal);

            for (int i = 0; i < assetPaths.Count; i++)
            {
                string assetPath = assetPaths[i];
                if (assetPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                {
                    MigratePrefab(assetPath, byAsset[assetPath], effectiveOptions, mutatedAssets, runtimeReviewItems, ref modifiedComponents);
                }
                else if (assetPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                {
                    MigrateScene(assetPath, byAsset[assetPath], effectiveOptions, mutatedAssets, runtimeReviewItems, ref modifiedComponents);
                }
            }
        }

        private static Dictionary<string, List<PlannedComponentAction>> GroupActions(MigrationPlan plan)
        {
            Dictionary<string, List<PlannedComponentAction>> grouped =
                new Dictionary<string, List<PlannedComponentAction>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < plan.Components.Count; i++)
            {
                PlannedComponentAction action = plan.Components[i];
                if (action == null || action.Action != ComponentActionKind.Migrate || string.IsNullOrEmpty(action.AssetPath))
                {
                    continue;
                }

                List<PlannedComponentAction> list;
                if (!grouped.TryGetValue(action.AssetPath, out list))
                {
                    list = new List<PlannedComponentAction>();
                    grouped[action.AssetPath] = list;
                }

                list.Add(action);
            }

            return grouped;
        }

        private static void ThrowIfSceneMigrationHasDirtyOpenScene(
            Dictionary<string, List<PlannedComponentAction>> byAsset)
        {
            bool touchesScene = false;
            foreach (KeyValuePair<string, List<PlannedComponentAction>> pair in byAsset)
            {
                if (pair.Key.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) && pair.Value.Count > 0)
                {
                    touchesScene = true;
                    break;
                }
            }

            if (!touchesScene)
            {
                return;
            }

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.IsValid() && scene.isDirty)
                {
                    throw new InvalidOperationException(DirtySceneMessage);
                }
            }
        }

        private static void MigratePrefab(
            string assetPath,
            List<PlannedComponentAction> actions,
            MigrationOptions options,
            List<string> mutatedAssets,
            List<ManualReviewItem> runtimeReviewItems,
            ref int modifiedComponents)
        {
            string fullPath = ToFullPath(assetPath);
            string originalYaml = File.Exists(fullPath) ? File.ReadAllText(fullPath) : string.Empty;
            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(assetPath);
                bool changed = false;
                HashSet<long> removedI2FileIds = new HashSet<long>();
                List<GameObject> roots = new List<GameObject> { root };

                for (int i = 0; i < actions.Count; i++)
                {
                    bool migrationSucceeded;
                    bool actionChanged = MigrateActionOnRoots(
                        roots,
                        actions[i],
                        options,
                        assetPath,
                        originalYaml,
                        runtimeReviewItems,
                        removedI2FileIds,
                        out migrationSucceeded);

                    if (migrationSucceeded &&
                        options.RemoveI2ComponentsAfterMigration &&
                        actions[i] != null &&
                        actions[i].ScanSource == ComponentScanSource.YamlFallback &&
                        actions[i].ComponentFileId != 0)
                    {
                        removedI2FileIds.Add(actions[i].ComponentFileId);
                        actionChanged = true;
                    }

                    if (actionChanged)
                    {
                        changed = true;
                        modifiedComponents++;
                    }
                }

                if (changed)
                {
                    // Unity refuses SaveAsPrefabAsset while any missing-script slot exists.
                    // They are removed only for the in-memory save; every vanished MonoBehaviour
                    // document whose owning GameObject remains is reinserted below except the exact
                    // migrated I2 components in removedI2FileIds.
                    RemoveMissingScriptsRecursive(root);
                    PrefabUtility.SaveAsPrefabAsset(root, assetPath);
                    AddUnique(mutatedAssets, assetPath);
                    ReinsertYamlMissingScripts(assetPath, originalYaml, removedI2FileIds);
                }
            }
            finally
            {
                if (root != null)
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }

        private static bool RemoveMissingScriptsRecursive(GameObject root)
        {
            if (root == null)
            {
                return false;
            }

            bool removed = false;
            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                if (GameObjectUtility.RemoveMonoBehavioursWithMissingScript(transforms[i].gameObject) > 0)
                {
                    removed = true;
                }
            }

            return removed;
        }

        private static void MigrateScene(
            string assetPath,
            List<PlannedComponentAction> actions,
            MigrationOptions options,
            List<string> mutatedAssets,
            List<ManualReviewItem> runtimeReviewItems,
            ref int modifiedComponents)
        {
            SceneSetup[] originalSetup = EditorSceneManager.GetSceneManagerSetup();
            Scene scene = new Scene();
            bool changed = false;
            HashSet<long> removedYamlComponentIds = new HashSet<long>();
            string fullPath = ToFullPath(assetPath);
            string originalYaml = File.Exists(fullPath) ? File.ReadAllText(fullPath) : string.Empty;

            try
            {
                scene = EditorSceneManager.OpenScene(assetPath, OpenSceneMode.Single);
                GameObject[] sceneRoots = scene.GetRootGameObjects();
                List<GameObject> roots = new List<GameObject>(sceneRoots);

                for (int i = 0; i < actions.Count; i++)
                {
                    bool migrationSucceeded;
                    bool actionChanged = MigrateActionOnRoots(
                        roots,
                        actions[i],
                        options,
                        assetPath,
                        originalYaml,
                        runtimeReviewItems,
                        removedYamlComponentIds,
                        out migrationSucceeded);

                    if (migrationSucceeded &&
                        options.RemoveI2ComponentsAfterMigration &&
                        actions[i] != null &&
                        actions[i].ScanSource == ComponentScanSource.YamlFallback &&
                        actions[i].ComponentFileId != 0)
                    {
                        removedYamlComponentIds.Add(actions[i].ComponentFileId);
                        actionChanged = true;
                    }

                    if (actionChanged)
                    {
                        changed = true;
                        modifiedComponents++;
                    }
                }

                if (changed)
                {
                    // SaveScene preserves unrelated missing scripts by itself. Only after this
                    // save do we remove the exact YAML documents for migrated missing I2 scripts.
                    EditorSceneManager.SaveScene(scene);
                    AddUnique(mutatedAssets, assetPath);
                    if (removedYamlComponentIds.Count > 0)
                    {
                        RemoveYamlMonoBehaviourDocuments(assetPath, removedYamlComponentIds);
                    }
                }
            }
            finally
            {
                if (originalSetup != null && originalSetup.Length > 0)
                {
                    EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
                }
                else
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
            }
        }

        private static bool MigrateActionOnRoots(
            IList<GameObject> roots,
            PlannedComponentAction action,
            MigrationOptions options,
            string assetPath,
            string originalYaml,
            List<ManualReviewItem> runtimeReviewItems,
            HashSet<long> removedComponentFileIds,
            out bool migrationSucceeded)
        {
            migrationSucceeded = false;
            if (roots == null || roots.Count == 0 || action == null)
            {
                return false;
            }

            GameObject targetObject = ResolveTargetObject(roots, action, assetPath, runtimeReviewItems);
            if (targetObject == null)
            {
                return false;
            }

            if (!I2TermStillMatchesPlan(targetObject, action, assetPath, originalYaml, runtimeReviewItems))
            {
                // The I2 component's term changed on disk after the dry run. Wiring a localizer
                // or removing the I2 component here would migrate the wrong text, so leave both
                // sides untouched and report the drift for manual review.
                return false;
            }

            Component target = ResolveTargetComponent(targetObject, action, originalYaml);
            if (target == null)
            {
                runtimeReviewItems?.Add(new ManualReviewItem(
                    ManualReviewCategory.MissingComponentTarget,
                    ManualReviewSeverity.Warning,
                    assetPath,
                    action.HierarchyPath,
                    action.PrimaryTerm,
                    string.Empty,
                    action.TargetComponentType.ToString(),
                    "Add the expected text or sprite target component, then rerun the migration.",
                    "The scanned target component was not present or could not be matched unambiguously when the migration was applied."));
                return false;
            }

            bool changed = false;
            if (action.TargetLocalizerType == LocalizerComponentKind.LocalizeSpriteEvent)
            {
                LocalizeSpriteEvent localizer;
                changed = MigrateSpriteTarget(targetObject, target, action, out localizer);
                migrationSucceeded = IsSpriteLocalizerWired(localizer, target, action);
            }
            else if (action.TargetLocalizerType == LocalizerComponentKind.LocalizeStringEvent)
            {
                LocalizeStringEvent localizer;
                changed = MigrateStringTarget(targetObject, target, action, out localizer);
                migrationSucceeded = IsStringLocalizerWired(localizer, target, action);
            }

            if (!migrationSucceeded)
            {
                runtimeReviewItems?.Add(new ManualReviewItem(
                    ManualReviewCategory.MissingComponentTarget,
                    ManualReviewSeverity.Warning,
                    assetPath,
                    action.HierarchyPath,
                    action.PrimaryTerm,
                    string.Empty,
                    action.TargetTableName + "/" + action.TargetEntryKey,
                    "Inspect the localizer reference and its persistent listener before removing the I2 component.",
                    "The replacement localizer could not be verified as wired to the scanned target, so the I2 component was left untouched."));
                return changed;
            }

            changed = HandleI2Components(
                targetObject,
                options,
                assetPath,
                originalYaml,
                action,
                runtimeReviewItems,
                removedComponentFileIds) || changed;
            if (changed)
            {
                EditorUtility.SetDirty(targetObject);
            }

            return changed;
        }

        private static bool I2TermStillMatchesPlan(
            GameObject targetObject,
            PlannedComponentAction action,
            string assetPath,
            string originalYaml,
            List<ManualReviewItem> runtimeReviewItems)
        {
            if (action == null || action.ComponentFileId == 0)
            {
                // Without a component fileID the scanner only has a term match; there is no
                // stable identity to re-check at apply time.
                return true;
            }

            string currentTerm;
            if (!TryReadCurrentI2Term(targetObject, action, originalYaml, out currentTerm))
            {
                // The exact component is no longer present. The exact-ID resolver below never
                // falls back to a term-only match, so an unrelated sibling cannot be removed.
                return true;
            }

            if (TermsMatch(currentTerm, action.PrimaryTerm))
            {
                return true;
            }

            runtimeReviewItems?.Add(new ManualReviewItem(
                ManualReviewCategory.MissingComponentTarget,
                ManualReviewSeverity.ActionRequired,
                assetPath,
                action.HierarchyPath,
                action.PrimaryTerm,
                string.Empty,
                DescribeI2TermDrift(action, currentTerm),
                "Rebuild the plan so the preview matches the current term, or restore the I2 term on disk.",
                "The I2 component's term changed on disk after the preview (expected '" +
                (action.PrimaryTerm ?? string.Empty) + "', found '" + (currentTerm ?? string.Empty) +
                "'), so the component was left untouched and was neither wired nor removed."));
            return false;
        }

        private static string DescribeI2TermDrift(PlannedComponentAction action, string currentTerm)
        {
            return "fileID " + action.ComponentFileId.ToString(CultureInfo.InvariantCulture) +
                   ": expected '" + (action.PrimaryTerm ?? string.Empty) +
                   "', found '" + (currentTerm ?? string.Empty) + "'";
        }

        private static bool TryReadCurrentI2Term(
            GameObject targetObject,
            PlannedComponentAction action,
            string originalYaml,
            out string currentTerm)
        {
            currentTerm = string.Empty;
            Component liveComponent = ResolveI2ComponentByFileId(targetObject, action.ComponentFileId);
            if (liveComponent != null)
            {
                currentTerm = ReadStringSerializedProperty(liveComponent, "mTerm");
                return true;
            }

            return TryReadYamlI2Term(originalYaml, action.GameObjectFileId, action.ComponentFileId, out currentTerm);
        }

        private static Component ResolveI2ComponentByFileId(GameObject targetObject, long componentFileId)
        {
            if (targetObject == null || componentFileId == 0)
            {
                return null;
            }

            Component[] components = targetObject.GetComponents<Component>();
            Component match = null;
            int matchCount = 0;
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null &&
                    GetPersistentFileId(components[i]) == componentFileId &&
                    HasI2SerializedShape(components[i]))
                {
                    match = components[i];
                    matchCount++;
                }
            }

            return matchCount == 1 ? match : null;
        }

        private static bool TryReadYamlI2Term(
            string yaml,
            long gameObjectFileId,
            long componentFileId,
            out string term)
        {
            term = string.Empty;
            if (string.IsNullOrEmpty(yaml) || componentFileId == 0)
            {
                return false;
            }

            List<YamlDocumentInfo> documents = ParseYamlDocuments(yaml);
            for (int i = 0; i < documents.Count; i++)
            {
                YamlDocumentInfo document = documents[i];
                if (document.ClassId != 114 || document.FileId != componentFileId)
                {
                    continue;
                }

                if (gameObjectFileId != 0 &&
                    document.GameObjectFileId != 0 &&
                    document.GameObjectFileId != gameObjectFileId)
                {
                    continue;
                }

                string normalizedBody = (document.Body ?? string.Empty)
                    .Replace("\r\n", "\n")
                    .Replace('\r', '\n');
                Match match = Regex.Match(normalizedBody, "(?m)^  mTerm:[ \\t]*(?<value>[^\\n]*)$");
                if (!match.Success)
                {
                    // The exact MonoBehaviour document still exists, but its mTerm field is missing.
                    // Report an empty current term so I2TermStillMatchesPlan treats this as drift
                    // instead of allowing wiring or removal to proceed.
                    term = string.Empty;
                    return true;
                }

                term = UnquoteYamlScalar(match.Groups["value"].Value.Trim());
                return true;
            }

            return false;
        }

        private static string UnquoteYamlScalar(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length < 2)
            {
                return value ?? string.Empty;
            }

            if (value[0] == '\'' && value[value.Length - 1] == '\'')
            {
                return value.Substring(1, value.Length - 2).Replace("''", "'");
            }

            if (value[0] == '"' && value[value.Length - 1] == '"')
            {
                return value.Substring(1, value.Length - 2)
                    .Replace("\\\"", "\"")
                    .Replace("\\\\", "\\");
            }

            return value;
        }

        private static bool TermsMatch(string left, string right)
        {
            return string.Equals(
                (left ?? string.Empty).Trim(),
                (right ?? string.Empty).Trim(),
                StringComparison.Ordinal);
        }

        private static GameObject ResolveTargetObject(
            IList<GameObject> roots,
            PlannedComponentAction action,
            string assetPath,
            List<ManualReviewItem> runtimeReviewItems)
        {
            GameObject byIndex = FindByHierarchyIndexPath(roots, action.HierarchyIndexPath);
            if (byIndex != null)
            {
                return byIndex;
            }

            List<GameObject> matches = new List<GameObject>();
            if (!string.IsNullOrEmpty(action.HierarchyPath))
            {
                for (int i = 0; i < roots.Count; i++)
                {
                    CollectByHierarchyPath(roots[i].transform, action.HierarchyPath, matches);
                }
            }

            if (matches.Count == 1)
            {
                return matches[0];
            }

            if (matches.Count > 1)
            {
                runtimeReviewItems?.Add(new ManualReviewItem(
                    ManualReviewCategory.MissingComponentTarget,
                    ManualReviewSeverity.Warning,
                    assetPath,
                    action.HierarchyPath,
                    action.PrimaryTerm,
                    string.Empty,
                    action.HierarchyPath,
                    "Use the structural sibling-index path or rename the duplicate objects, then rebuild the plan.",
                    "Multiple sibling GameObjects share this hierarchy path and the structural index path did not resolve, so the migration skipped the object instead of guessing."));
                return null;
            }

            runtimeReviewItems?.Add(new ManualReviewItem(
                ManualReviewCategory.MissingComponentTarget,
                ManualReviewSeverity.Warning,
                assetPath,
                action.HierarchyPath,
                action.PrimaryTerm,
                string.Empty,
                action.HierarchyPath,
                "Check whether the object was renamed or removed before rerunning the migration.",
                "The object recorded by the scan was not found while applying the migration."));
            return null;
        }

        private static GameObject FindByHierarchyIndexPath(IList<GameObject> roots, string hierarchyIndexPath)
        {
            if (roots == null || string.IsNullOrEmpty(hierarchyIndexPath))
            {
                return null;
            }

            string[] parts = hierarchyIndexPath.Split('/');
            if (parts.Length == 0)
            {
                return null;
            }

            int rootIndex;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out rootIndex) ||
                rootIndex < 0 ||
                rootIndex >= roots.Count)
            {
                return null;
            }

            Transform current = roots[rootIndex] != null ? roots[rootIndex].transform : null;
            if (current == null)
            {
                return null;
            }

            for (int i = 1; i < parts.Length; i++)
            {
                int childIndex;
                if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out childIndex) ||
                    childIndex < 0 ||
                    childIndex >= current.childCount)
                {
                    return null;
                }

                current = current.GetChild(childIndex);
            }

            return current.gameObject;
        }

        private static void CollectByHierarchyPath(Transform current, string hierarchyPath, List<GameObject> matches)
        {
            if (current == null)
            {
                return;
            }

            if (string.Equals(BuildHierarchyPath(current), hierarchyPath, StringComparison.Ordinal))
            {
                matches.Add(current.gameObject);
            }

            for (int i = 0; i < current.childCount; i++)
            {
                CollectByHierarchyPath(current.GetChild(i), hierarchyPath, matches);
            }
        }

        private static Component ResolveTargetComponent(
            GameObject targetObject,
            PlannedComponentAction action,
            string originalYaml)
        {
            Component[] components = targetObject.GetComponents<Component>();
            if (action.TargetComponentFileId != 0)
            {
                Component direct = null;
                int directCount = 0;
                for (int i = 0; i < components.Length; i++)
                {
                    if (components[i] != null &&
                        GetPersistentFileId(components[i]) == action.TargetComponentFileId &&
                        ClassifyTargetComponent(components[i]) == action.TargetComponentType)
                    {
                        direct = components[i];
                        directCount++;
                    }
                }

                if (directCount == 1)
                {
                    return direct;
                }

                int yamlSlot;
                if (TryGetYamlComponentSlot(
                        originalYaml,
                        action.GameObjectFileId,
                        action.TargetComponentFileId,
                        out yamlSlot) &&
                    yamlSlot >= 0 &&
                    yamlSlot < components.Length &&
                    components[yamlSlot] != null &&
                    ClassifyTargetComponent(components[yamlSlot]) == action.TargetComponentType)
                {
                    return components[yamlSlot];
                }
            }

            Component fallback = null;
            int fallbackCount = 0;
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null && ClassifyTargetComponent(components[i]) == action.TargetComponentType)
                {
                    fallback = components[i];
                    fallbackCount++;
                }
            }

            return fallbackCount == 1 ? fallback : null;
        }

        private static bool MigrateStringTarget(
            GameObject owner,
            Component target,
            PlannedComponentAction action,
            out LocalizeStringEvent localizer)
        {
            localizer = owner.GetComponent<LocalizeStringEvent>();
            bool changed = false;
            if (localizer == null)
            {
                localizer = owner.AddComponent<LocalizeStringEvent>();
                changed = true;
            }

            if (!string.Equals(GetStringReferenceTable(localizer), action.TargetTableName, StringComparison.Ordinal) ||
                !string.Equals(GetStringReferenceKey(localizer), action.TargetEntryKey, StringComparison.Ordinal))
            {
                localizer.StringReference.SetReference(action.TargetTableName, action.TargetEntryKey);
                changed = true;
            }

            changed = WireStringListener(localizer, target) || changed;
            if (changed)
            {
                EditorUtility.SetDirty(localizer);
            }

            return changed;
        }

        private static bool MigrateSpriteTarget(
            GameObject owner,
            Component target,
            PlannedComponentAction action,
            out LocalizeSpriteEvent localizer)
        {
            localizer = owner.GetComponent<LocalizeSpriteEvent>();
            bool changed = false;
            if (localizer == null)
            {
                localizer = owner.AddComponent<LocalizeSpriteEvent>();
                changed = true;
            }

            if (!string.Equals(GetAssetReferenceTable(localizer), action.TargetTableName, StringComparison.Ordinal) ||
                !string.Equals(GetAssetReferenceKey(localizer), action.TargetEntryKey, StringComparison.Ordinal))
            {
                localizer.AssetReference.SetReference(action.TargetTableName, action.TargetEntryKey);
                changed = true;
            }

            changed = WireSpriteListener(localizer, target) || changed;
            if (changed)
            {
                EditorUtility.SetDirty(localizer);
            }

            return changed;
        }

        private static string GetStringReferenceTable(LocalizeStringEvent localizer)
        {
            return localizer == null || localizer.StringReference == null
                ? string.Empty
                : localizer.StringReference.TableReference.TableCollectionName ?? string.Empty;
        }

        private static string GetStringReferenceKey(LocalizeStringEvent localizer)
        {
            return localizer == null || localizer.StringReference == null
                ? string.Empty
                : localizer.StringReference.TableEntryReference.Key ?? string.Empty;
        }

        private static string GetAssetReferenceTable(LocalizeSpriteEvent localizer)
        {
            return localizer == null || localizer.AssetReference == null
                ? string.Empty
                : localizer.AssetReference.TableReference.TableCollectionName ?? string.Empty;
        }

        private static string GetAssetReferenceKey(LocalizeSpriteEvent localizer)
        {
            return localizer == null || localizer.AssetReference == null
                ? string.Empty
                : localizer.AssetReference.TableEntryReference.Key ?? string.Empty;
        }

        private static bool IsStringLocalizerWired(
            LocalizeStringEvent localizer,
            Component target,
            PlannedComponentAction action)
        {
            return localizer != null &&
                   string.Equals(GetStringReferenceTable(localizer), action.TargetTableName, StringComparison.Ordinal) &&
                   string.Equals(GetStringReferenceKey(localizer), action.TargetEntryKey, StringComparison.Ordinal) &&
                   HasPersistentListener(localizer.OnUpdateString, target, "set_text", true);
        }

        private static bool IsSpriteLocalizerWired(
            LocalizeSpriteEvent localizer,
            Component target,
            PlannedComponentAction action)
        {
            return localizer != null &&
                   string.Equals(GetAssetReferenceTable(localizer), action.TargetTableName, StringComparison.Ordinal) &&
                   string.Equals(GetAssetReferenceKey(localizer), action.TargetEntryKey, StringComparison.Ordinal) &&
                   HasPersistentListener(localizer.OnUpdateAsset, target, "set_sprite", true);
        }

        private static bool WireStringListener(LocalizeStringEvent localizer, Component target)
        {
            if (localizer == null || target == null)
            {
                return false;
            }

            if (HasPersistentListener(localizer.OnUpdateString, target, "set_text", false))
            {
                return EnsureListenerState(localizer.OnUpdateString, target, "set_text");
            }

            MethodInfo setter = target.GetType().GetMethod("set_text", BindingFlags.Instance | BindingFlags.Public);
            if (setter == null)
            {
                return false;
            }

            UnityAction<string> callback = (UnityAction<string>)Delegate.CreateDelegate(
                typeof(UnityAction<string>), target, setter);
            UnityEventTools.AddPersistentListener(localizer.OnUpdateString, callback);
            int index = localizer.OnUpdateString.GetPersistentEventCount() - 1;
            if (index >= 0)
            {
                localizer.OnUpdateString.SetPersistentListenerState(index, UnityEventCallState.EditorAndRuntime);
            }

            return true;
        }

        private static bool WireSpriteListener(LocalizeSpriteEvent localizer, Component target)
        {
            if (localizer == null || target == null)
            {
                return false;
            }

            if (HasPersistentListener(localizer.OnUpdateAsset, target, "set_sprite", false))
            {
                return EnsureListenerState(localizer.OnUpdateAsset, target, "set_sprite");
            }

            MethodInfo setter = target.GetType().GetMethod("set_sprite", BindingFlags.Instance | BindingFlags.Public);
            if (setter == null)
            {
                return false;
            }

            UnityAction<Sprite> callback = (UnityAction<Sprite>)Delegate.CreateDelegate(
                typeof(UnityAction<Sprite>), target, setter);
            UnityEventTools.AddPersistentListener(localizer.OnUpdateAsset, callback);
            int index = localizer.OnUpdateAsset.GetPersistentEventCount() - 1;
            if (index >= 0)
            {
                localizer.OnUpdateAsset.SetPersistentListenerState(index, UnityEventCallState.EditorAndRuntime);
            }

            return true;
        }

        private static bool HasPersistentListener(
            UnityEventBase unityEvent,
            UnityEngine.Object target,
            string methodName,
            bool requireEditorAndRuntime)
        {
            for (int i = 0; i < unityEvent.GetPersistentEventCount(); i++)
            {
                if (unityEvent.GetPersistentTarget(i) == target &&
                    string.Equals(unityEvent.GetPersistentMethodName(i), methodName, StringComparison.Ordinal) &&
                    (!requireEditorAndRuntime ||
                     unityEvent.GetPersistentListenerState(i) == UnityEventCallState.EditorAndRuntime))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool EnsureListenerState(UnityEventBase unityEvent, UnityEngine.Object target, string methodName)
        {
            bool changed = false;
            for (int i = 0; i < unityEvent.GetPersistentEventCount(); i++)
            {
                if (unityEvent.GetPersistentTarget(i) == target &&
                    string.Equals(unityEvent.GetPersistentMethodName(i), methodName, StringComparison.Ordinal) &&
                    unityEvent.GetPersistentListenerState(i) != UnityEventCallState.EditorAndRuntime)
                {
                    unityEvent.SetPersistentListenerState(i, UnityEventCallState.EditorAndRuntime);
                    changed = true;
                }
            }

            return changed;
        }

        private static bool HandleI2Components(
            GameObject targetObject,
            MigrationOptions options,
            string assetPath,
            string originalYaml,
            PlannedComponentAction action,
            List<ManualReviewItem> runtimeReviewItems,
            HashSet<long> removedComponentFileIds)
        {
            Component i2Component = ResolveI2Component(targetObject, action, originalYaml);
            bool changed = false;

            if (options.RemoveI2ComponentsAfterMigration)
            {
                if (i2Component != null)
                {
                    long removedId = GetPersistentFileId(i2Component);
                    if (removedId == 0 && action.ComponentFileId != 0)
                    {
                        removedId = action.ComponentFileId;
                    }

                    if (removedId != 0 && removedComponentFileIds != null)
                    {
                        removedComponentFileIds.Add(removedId);
                    }

                    UnityEngine.Object.DestroyImmediate(i2Component, true);
                    changed = true;
                }

                if (action.ScanSource == ComponentScanSource.YamlFallback && action.ComponentFileId != 0)
                {
                    // Missing-script MonoBehaviours cannot be destroyed through the object model.
                    // The caller removes this exact YAML document after a successful save.
                    return true;
                }

                if (i2Component == null)
                {
                    AddUnresolvedI2Review(runtimeReviewItems, assetPath, action);
                }

                return changed;
            }

            if (i2Component != null)
            {
                Behaviour behaviour = i2Component as Behaviour;
                if (behaviour != null && behaviour.enabled)
                {
                    behaviour.enabled = false;
                    EditorUtility.SetDirty(behaviour);
                    changed = true;
                }
            }
            else if (action.ScanSource == ComponentScanSource.YamlFallback)
            {
                runtimeReviewItems?.Add(new ManualReviewItem(
                    ManualReviewCategory.YamlParseFallback,
                    ManualReviewSeverity.Info,
                    assetPath,
                    action.HierarchyPath,
                    action.PrimaryTerm,
                    string.Empty,
                    action.PrimaryTerm,
                    "Keep the missing I2 script until verification is complete, then rerun with removal enabled.",
                    "Missing I2 script kept intact because RemoveI2ComponentsAfterMigration is false."));
            }
            else
            {
                AddUnresolvedI2Review(runtimeReviewItems, assetPath, action);
            }

            return changed;
        }

        private static void AddUnresolvedI2Review(
            List<ManualReviewItem> runtimeReviewItems,
            string assetPath,
            PlannedComponentAction action)
        {
            runtimeReviewItems?.Add(new ManualReviewItem(
                ManualReviewCategory.YamlParseFallback,
                ManualReviewSeverity.Warning,
                assetPath,
                action.HierarchyPath,
                action.PrimaryTerm,
                string.Empty,
                action.PrimaryTerm,
                "Inspect the object and remove the matching I2 component by hand if verification is complete.",
                "The exact I2 component recorded by the scan could not be matched unambiguously, so no sibling component was removed or disabled."));
        }

        internal static Component ResolveI2Component(
            GameObject targetObject,
            PlannedComponentAction action,
            string originalYaml)
        {
            if (targetObject == null || action == null)
            {
                return null;
            }

            Component[] components = targetObject.GetComponents<Component>();
            int index = ResolveI2ComponentIndex(
                components.Length,
                delegate (int i) { return components[i] == null; },
                delegate (int i) { return GetPersistentFileId(components[i]); },
                delegate (int i) { return HasI2SerializedShape(components[i]); },
                delegate (int i) { return ReadStringSerializedProperty(components[i], "mTerm"); },
                action,
                originalYaml);
            return index >= 0 && index < components.Length ? components[index] : null;
        }

        internal static int ResolveI2ComponentIndex(
            int componentCount,
            Func<int, bool> isNull,
            Func<int, long> getFileId,
            Func<int, bool> isI2Shape,
            Func<int, string> readTerm,
            PlannedComponentAction action,
            string originalYaml)
        {
            if (action == null || componentCount <= 0 || isNull == null || getFileId == null || isI2Shape == null || readTerm == null)
            {
                return -1;
            }

            if (action.ComponentFileId != 0)
            {
                int directIndex = -1;
                int directCount = 0;
                for (int i = 0; i < componentCount; i++)
                {
                    if (!isNull(i) &&
                        getFileId(i) == action.ComponentFileId &&
                        isI2Shape(i))
                    {
                        directIndex = i;
                        directCount++;
                    }
                }

                if (directCount == 1)
                {
                    return directIndex;
                }

                int yamlSlot;
                if (TryGetYamlComponentSlot(
                        originalYaml,
                        action.GameObjectFileId,
                        action.ComponentFileId,
                        out yamlSlot) &&
                    yamlSlot >= 0 &&
                    yamlSlot < componentCount &&
                    !isNull(yamlSlot) &&
                    isI2Shape(yamlSlot))
                {
                    long slotId = getFileId(yamlSlot);
                    if (slotId == 0 || slotId == action.ComponentFileId)
                    {
                        return yamlSlot;
                    }
                }

                return -1;
            }

            int fallbackIndex = -1;
            int fallbackCount = 0;
            for (int i = 0; i < componentCount; i++)
            {
                if (isNull(i) || !isI2Shape(i))
                {
                    continue;
                }

                string term = readTerm(i) ?? string.Empty;
                if (!string.IsNullOrEmpty(action.PrimaryTerm) &&
                    !string.Equals(term, action.PrimaryTerm, StringComparison.Ordinal))
                {
                    continue;
                }

                fallbackIndex = i;
                fallbackCount++;
            }

            return fallbackCount == 1 ? fallbackIndex : -1;
        }

        private static string ReadStringSerializedProperty(Component component, string propertyName)
        {
            try
            {
                SerializedObject serializedObject = new SerializedObject(component);
                SerializedProperty property = serializedObject.FindProperty(propertyName);
                return property != null && property.propertyType == SerializedPropertyType.String
                    ? property.stringValue ?? string.Empty
                    : string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private static bool HasI2SerializedShape(Component component)
        {
            MonoBehaviour behaviour = component as MonoBehaviour;
            if (behaviour == null)
            {
                return false;
            }

            string typeName = behaviour.GetType().FullName ?? string.Empty;
            if (typeName.IndexOf("I2.Loc.Localize", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            try
            {
                SerializedObject serializedObject = new SerializedObject(behaviour);
                SerializedProperty term = serializedObject.FindProperty("mTerm");
                SerializedProperty secondary = serializedObject.FindProperty("mTermSecondary");
                return term != null && term.propertyType == SerializedPropertyType.String &&
                       secondary != null && secondary.propertyType == SerializedPropertyType.String;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static TargetComponentKind ClassifyTargetComponent(Component component)
        {
            if (component is TMP_Text)
            {
                return TargetComponentKind.TmpText;
            }

            if (component is Text)
            {
                return TargetComponentKind.LegacyText;
            }

            if (component is Image)
            {
                return TargetComponentKind.UiImage;
            }

            if (component is SpriteRenderer)
            {
                return TargetComponentKind.SpriteRenderer;
            }

            return TargetComponentKind.Unknown;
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

        private static void ReinsertYamlMissingScripts(
            string assetPath,
            string originalYaml,
            HashSet<long> removedI2FileIds)
        {
            if (string.IsNullOrEmpty(originalYaml))
            {
                return;
            }

            string fullPath = ToFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                return;
            }

            string updatedYaml = File.ReadAllText(fullPath);
            List<YamlDocumentInfo> originalDocuments = ParseYamlDocuments(originalYaml);
            List<YamlDocumentInfo> updatedDocuments = ParseYamlDocuments(updatedYaml);

            Dictionary<long, YamlDocumentInfo> originalById = new Dictionary<long, YamlDocumentInfo>();
            for (int i = 0; i < originalDocuments.Count; i++)
            {
                if (!originalById.ContainsKey(originalDocuments[i].FileId))
                {
                    originalById.Add(originalDocuments[i].FileId, originalDocuments[i]);
                }
            }

            HashSet<long> updatedFileIds = new HashSet<long>();
            HashSet<long> updatedGameObjectIds = new HashSet<long>();
            for (int i = 0; i < updatedDocuments.Count; i++)
            {
                updatedFileIds.Add(updatedDocuments[i].FileId);
                if (updatedDocuments[i].ClassId == 1)
                {
                    updatedGameObjectIds.Add(updatedDocuments[i].FileId);
                }
            }

            Dictionary<long, List<YamlDocumentInfo>> missingByGameObject = new Dictionary<long, List<YamlDocumentInfo>>();
            List<long> gameObjectIds = new List<long>();
            for (int i = 0; i < originalDocuments.Count; i++)
            {
                YamlDocumentInfo document = originalDocuments[i];
                if (document.ClassId != 114 ||
                    document.GameObjectFileId == 0 ||
                    !updatedGameObjectIds.Contains(document.GameObjectFileId) ||
                    updatedFileIds.Contains(document.FileId))
                {
                    continue;
                }

                if (removedI2FileIds != null && removedI2FileIds.Contains(document.FileId))
                {
                    continue;
                }

                List<YamlDocumentInfo> list;
                if (!missingByGameObject.TryGetValue(document.GameObjectFileId, out list))
                {
                    list = new List<YamlDocumentInfo>();
                    missingByGameObject[document.GameObjectFileId] = list;
                    gameObjectIds.Add(document.GameObjectFileId);
                }

                list.Add(document);
            }

            if (gameObjectIds.Count == 0)
            {
                return;
            }

            gameObjectIds.Sort();
            StringBuilder additions = new StringBuilder();
            bool changed = false;

            for (int i = 0; i < gameObjectIds.Count; i++)
            {
                long gameObjectId = gameObjectIds[i];
                YamlDocumentInfo originalGameObject;
                if (!originalById.TryGetValue(gameObjectId, out originalGameObject))
                {
                    continue;
                }

                List<long> originalOrder = ParseComponentOrder(originalGameObject.Body);
                List<YamlDocumentInfo> documents = missingByGameObject[gameObjectId];
                documents.Sort(delegate (YamlDocumentInfo left, YamlDocumentInfo right)
                {
                    return originalOrder.IndexOf(left.FileId).CompareTo(originalOrder.IndexOf(right.FileId));
                });

                List<long> insertIds = new List<long>();
                for (int documentIndex = 0; documentIndex < documents.Count; documentIndex++)
                {
                    insertIds.Add(documents[documentIndex].FileId);
                }

                string nextYaml = InsertComponentReferences(updatedYaml, gameObjectId, originalOrder, insertIds);
                if (!string.Equals(nextYaml, updatedYaml, StringComparison.Ordinal))
                {
                    updatedYaml = nextYaml;
                    for (int documentIndex = 0; documentIndex < documents.Count; documentIndex++)
                    {
                        additions.Append(documents[documentIndex].Text);
                        if (!documents[documentIndex].Text.EndsWith("\n", StringComparison.Ordinal))
                        {
                            additions.Append('\n');
                        }
                    }

                    changed = true;
                }
            }

            if (!changed)
            {
                return;
            }

            if (!updatedYaml.EndsWith("\n", StringComparison.Ordinal))
            {
                updatedYaml += "\n";
            }

            File.WriteAllText(fullPath, updatedYaml + additions.ToString(), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        }

        private static string InsertComponentReferences(
            string yaml,
            long gameObjectId,
            List<long> originalOrder,
            List<long> insertIds)
        {
            if (string.IsNullOrEmpty(yaml) || insertIds == null || insertIds.Count == 0)
            {
                return yaml;
            }

            Match gameObjectDocument = FindYamlDocument(yaml, 1, gameObjectId);
            if (!gameObjectDocument.Success)
            {
                return yaml;
            }

            Match componentBlock = Regex.Match(
                gameObjectDocument.Value,
                "(?ms)^  m_Component:\\r?\\n(?:  - component: \\{fileID: -?\\d+\\}\\r?\\n)*");
            if (!componentBlock.Success)
            {
                return yaml;
            }

            List<long> mergedOrder = ParseComponentOrder(componentBlock.Value);
            HashSet<long> insertSet = new HashSet<long>(insertIds);
            for (int originalIndex = originalOrder.Count - 1; originalIndex >= 0; originalIndex--)
            {
                long fileId = originalOrder[originalIndex];
                if (!insertSet.Contains(fileId) || mergedOrder.Contains(fileId))
                {
                    continue;
                }

                int insertIndex = mergedOrder.Count;
                for (int following = originalIndex + 1; following < originalOrder.Count; following++)
                {
                    int followingIndex = mergedOrder.IndexOf(originalOrder[following]);
                    if (followingIndex >= 0)
                    {
                        insertIndex = followingIndex;
                        break;
                    }
                }

                mergedOrder.Insert(insertIndex, fileId);
            }

            string newLine = gameObjectDocument.Value.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            StringBuilder replacement = new StringBuilder();
            replacement.Append("  m_Component:").Append(newLine);
            for (int i = 0; i < mergedOrder.Count; i++)
            {
                replacement.Append("  - component: {fileID: ")
                    .Append(mergedOrder[i].ToString(CultureInfo.InvariantCulture))
                    .Append("}").Append(newLine);
            }

            string updatedDocument = gameObjectDocument.Value.Substring(0, componentBlock.Index) +
                                     replacement.ToString() +
                                     gameObjectDocument.Value.Substring(componentBlock.Index + componentBlock.Length);
            return yaml.Substring(0, gameObjectDocument.Index) +
                   updatedDocument +
                   yaml.Substring(gameObjectDocument.Index + gameObjectDocument.Length);
        }

        private static void RemoveYamlMonoBehaviourDocuments(string assetPath, HashSet<long> fileIds)
        {
            if (fileIds == null || fileIds.Count == 0)
            {
                return;
            }

            string fullPath = ToFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                return;
            }

            string yaml = File.ReadAllText(fullPath);
            bool changed = false;
            List<long> ordered = new List<long>(fileIds);
            ordered.Sort();
            for (int i = 0; i < ordered.Count; i++)
            {
                long fileId = ordered[i];
                Match document = FindYamlDocument(yaml, 114, fileId);
                if (!document.Success)
                {
                    continue;
                }

                yaml = yaml.Substring(0, document.Index) + yaml.Substring(document.Index + document.Length);
                string referencePattern = "(?m)^  - component: \\{fileID: " + Regex.Escape(fileId.ToString(CultureInfo.InvariantCulture)) + "\\}\\r?\\n";
                yaml = Regex.Replace(yaml, referencePattern, string.Empty, RegexOptions.Multiline);
                changed = true;
            }

            if (!changed)
            {
                return;
            }

            File.WriteAllText(fullPath, yaml, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        }

        private static bool TryGetYamlComponentSlot(
            string yaml,
            long gameObjectFileId,
            long componentFileId,
            out int slot)
        {
            slot = -1;
            if (string.IsNullOrEmpty(yaml) || gameObjectFileId == 0 || componentFileId == 0)
            {
                return false;
            }

            Match document = FindYamlDocument(yaml, 1, gameObjectFileId);
            if (!document.Success)
            {
                return false;
            }

            List<long> order = ParseComponentOrder(document.Value);
            slot = order.IndexOf(componentFileId);
            return slot >= 0;
        }

        private static List<long> ParseComponentOrder(string gameObjectDocument)
        {
            List<long> order = new List<long>();
            if (string.IsNullOrEmpty(gameObjectDocument))
            {
                return order;
            }

            MatchCollection matches = Regex.Matches(
                gameObjectDocument,
                "(?m)^  - component: \\{fileID: (?<id>-?\\d+)\\}");
            for (int i = 0; i < matches.Count; i++)
            {
                long fileId;
                if (long.TryParse(matches[i].Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out fileId))
                {
                    order.Add(fileId);
                }
            }

            return order;
        }

        private static List<YamlDocumentInfo> ParseYamlDocuments(string yaml)
        {
            List<YamlDocumentInfo> documents = new List<YamlDocumentInfo>();
            if (string.IsNullOrEmpty(yaml))
            {
                return documents;
            }

            MatchCollection matches = Regex.Matches(
                yaml,
                "(?ms)^--- !u!(?<class>\\d+) &(?<id>-?\\d+)(?: stripped)?\\r?\\n(?<body>.*?)(?=^--- !u!|\\z)");
            for (int i = 0; i < matches.Count; i++)
            {
                long classId;
                long fileId;
                if (!long.TryParse(matches[i].Groups["class"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out classId) ||
                    !long.TryParse(matches[i].Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out fileId))
                {
                    continue;
                }

                string body = matches[i].Groups["body"].Value;
                documents.Add(new YamlDocumentInfo
                {
                    ClassId = classId,
                    FileId = fileId,
                    Body = body,
                    Text = matches[i].Value,
                    GameObjectFileId = ParseYamlFileId(body, "m_GameObject")
                });
            }

            return documents;
        }

        private static Match FindYamlDocument(string yaml, long classId, long fileId)
        {
            string pattern = "(?ms)^--- !u!" + classId.ToString(CultureInfo.InvariantCulture) +
                             " &" + Regex.Escape(fileId.ToString(CultureInfo.InvariantCulture)) +
                             "(?: stripped)?\\r?\\n.*?(?=^--- !u!|\\z)";
            return Regex.Match(yaml, pattern);
        }

        private static long ParseYamlFileId(string body, string propertyName)
        {
            if (string.IsNullOrEmpty(body))
            {
                return 0;
            }

            Match match = Regex.Match(
                body,
                "(?m)^  " + Regex.Escape(propertyName) + ": \\{fileID: (?<id>-?\\d+)\\}");
            long fileId;
            return match.Success &&
                   long.TryParse(match.Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out fileId)
                ? fileId
                : 0;
        }

        private static string ToFullPath(string assetPath)
        {
            if (Path.IsPathRooted(assetPath))
            {
                return Path.GetFullPath(assetPath);
            }

            return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), assetPath));
        }

        private static void AddUnique(List<string> paths, string path)
        {
            if (paths == null || string.IsNullOrEmpty(path) || paths.Contains(path))
            {
                return;
            }

            paths.Add(path);
        }

        private sealed class YamlDocumentInfo
        {
            public long ClassId { get; set; }

            public long FileId { get; set; }

            public long GameObjectFileId { get; set; }

            public string Body { get; set; } = string.Empty;

            public string Text { get; set; } = string.Empty;
        }
    }
}
