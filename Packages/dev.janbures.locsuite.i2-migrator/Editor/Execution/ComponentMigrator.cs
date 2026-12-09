using System;
using System.Collections.Generic;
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
                for (int i = 0; i < actions.Count; i++)
                {
                    if (MigrateOnObject(root, actions[i], options, assetPath, runtimeReviewItems))
                    {
                        changed = true;
                        modifiedComponents++;
                    }
                }

                // Unity refuses SaveAsPrefabAsset while any missing script slot exists. Remove
                // those slots for the save itself; when preservation is requested, the exact
                // original YAML documents are restored into the saved prefab afterwards.
                if (RemoveMissingScriptsRecursive(root))
                {
                    changed = true;
                }

                if (changed)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, assetPath);
                    AddUnique(mutatedAssets, assetPath);
                    if (!options.RemoveI2ComponentsAfterMigration)
                    {
                        ReinsertYamlMissingScripts(assetPath, originalYaml, actions);
                    }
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

        private static void ReinsertYamlMissingScripts(
            string assetPath,
            string originalYaml,
            List<PlannedComponentAction> actions)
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
            StringBuilder additions = new StringBuilder();
            HashSet<long> inserted = new HashSet<long>();
            bool changed = false;

            for (int i = 0; i < actions.Count; i++)
            {
                PlannedComponentAction action = actions[i];
                if (action == null ||
                    action.ScanSource != ComponentScanSource.YamlFallback ||
                    action.ComponentFileId == 0 ||
                    !inserted.Add(action.ComponentFileId))
                {
                    continue;
                }

                string documentPattern = "(?ms)^--- !u!114 &" + action.ComponentFileId + "\\r?\\n.*?(?=^--- !u!|\\z)";
                Match missingDocument = Regex.Match(originalYaml, documentPattern);
                if (!missingDocument.Success)
                {
                    continue;
                }

                Match gameObjectReference = Regex.Match(
                    missingDocument.Value,
                    "m_GameObject:\\s*\\{fileID:\\s*(?<id>-?\\d+)\\}");
                if (!gameObjectReference.Success)
                {
                    continue;
                }

                string gameObjectId = gameObjectReference.Groups["id"].Value;
                string gameObjectPattern = "(?ms)^--- !u!1 &" + Regex.Escape(gameObjectId) + "\\r?\\n.*?(?=^--- !u!|\\z)";
                Match gameObjectDocument = Regex.Match(updatedYaml, gameObjectPattern);
                if (!gameObjectDocument.Success)
                {
                    continue;
                }

                string reference = "  - component: {fileID: " + action.ComponentFileId + "}";
                string updatedGameObject = gameObjectDocument.Value;
                if (updatedGameObject.IndexOf(reference, StringComparison.Ordinal) < 0)
                {
                    updatedGameObject = Regex.Replace(
                        updatedGameObject,
                        "(?m)^(  m_Component:\\r?\\n)",
                        "$1" + reference + "\n",
                        RegexOptions.Multiline);
                }

                updatedYaml = updatedYaml.Substring(0, gameObjectDocument.Index) +
                              updatedGameObject +
                              updatedYaml.Substring(gameObjectDocument.Index + gameObjectDocument.Length);
                additions.Append(missingDocument.Value);
                if (!missingDocument.Value.EndsWith("\n", StringComparison.Ordinal))
                {
                    additions.Append('\n');
                }

                changed = true;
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

        private static string ToFullPath(string assetPath)
        {
            if (Path.IsPathRooted(assetPath))
            {
                return Path.GetFullPath(assetPath);
            }

            return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), assetPath));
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
            try
            {
                scene = EditorSceneManager.OpenScene(assetPath, OpenSceneMode.Single);
                GameObject[] roots = scene.GetRootGameObjects();
                for (int i = 0; i < actions.Count; i++)
                {
                    bool actionChanged = false;
                    for (int rootIndex = 0; rootIndex < roots.Length; rootIndex++)
                    {
                        if (MigrateOnObject(roots[rootIndex], actions[i], options, assetPath, runtimeReviewItems))
                        {
                            actionChanged = true;
                            break;
                        }
                    }

                    if (actionChanged)
                    {
                        changed = true;
                        modifiedComponents++;
                    }
                }

                if (changed)
                {
                    EditorSceneManager.SaveScene(scene);
                    AddUnique(mutatedAssets, assetPath);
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

        private static bool MigrateOnObject(
            GameObject searchRoot,
            PlannedComponentAction action,
            MigrationOptions options,
            string assetPath,
            List<ManualReviewItem> runtimeReviewItems)
        {
            if (searchRoot == null || action == null)
            {
                return false;
            }

            GameObject targetObject = FindByHierarchyPath(searchRoot.transform, action.HierarchyPath);
            if (targetObject == null)
            {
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
                return false;
            }

            Component target = ResolveTargetComponent(targetObject, action.TargetComponentType);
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
                    "The scanned target component was not present when the migration was applied."));
                return false;
            }

            bool changed = false;
            if (action.TargetLocalizerType == LocalizerComponentKind.LocalizeSpriteEvent)
            {
                changed = MigrateSpriteTarget(targetObject, target, action);
            }
            else if (action.TargetLocalizerType == LocalizerComponentKind.LocalizeStringEvent)
            {
                changed = MigrateStringTarget(targetObject, target, action);
            }

            changed = HandleI2Components(targetObject, options, assetPath, action, runtimeReviewItems) || changed;
            if (changed)
            {
                EditorUtility.SetDirty(targetObject);
            }

            return changed;
        }

        private static bool MigrateStringTarget(GameObject owner, Component target, PlannedComponentAction action)
        {
            LocalizeStringEvent localizer = owner.GetComponent<LocalizeStringEvent>();
            bool changed = false;
            if (localizer == null)
            {
                localizer = owner.AddComponent<LocalizeStringEvent>();
                changed = true;
            }

            localizer.StringReference.SetReference(action.TargetTableName, action.TargetEntryKey);
            changed = WireStringListener(localizer, target) || changed;
            EditorUtility.SetDirty(localizer);
            return changed;
        }

        private static bool MigrateSpriteTarget(GameObject owner, Component target, PlannedComponentAction action)
        {
            LocalizeSpriteEvent localizer = owner.GetComponent<LocalizeSpriteEvent>();
            bool changed = false;
            if (localizer == null)
            {
                localizer = owner.AddComponent<LocalizeSpriteEvent>();
                changed = true;
            }

            localizer.AssetReference.SetReference(action.TargetTableName, action.TargetEntryKey);
            changed = WireSpriteListener(localizer, target) || changed;
            EditorUtility.SetDirty(localizer);
            return changed;
        }

        private static bool WireStringListener(LocalizeStringEvent localizer, Component target)
        {
            if (localizer == null || target == null)
            {
                return false;
            }

            if (HasPersistentListener(localizer.OnUpdateString, target, "set_text"))
            {
                EnsureListenerState(localizer.OnUpdateString, target, "set_text");
                return false;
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

            if (HasPersistentListener(localizer.OnUpdateAsset, target, "set_sprite"))
            {
                EnsureListenerState(localizer.OnUpdateAsset, target, "set_sprite");
                return false;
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

        private static bool HasPersistentListener(UnityEventBase unityEvent, UnityEngine.Object target, string methodName)
        {
            for (int i = 0; i < unityEvent.GetPersistentEventCount(); i++)
            {
                if (unityEvent.GetPersistentTarget(i) == target &&
                    string.Equals(unityEvent.GetPersistentMethodName(i), methodName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void EnsureListenerState(UnityEventBase unityEvent, UnityEngine.Object target, string methodName)
        {
            for (int i = 0; i < unityEvent.GetPersistentEventCount(); i++)
            {
                if (unityEvent.GetPersistentTarget(i) == target &&
                    string.Equals(unityEvent.GetPersistentMethodName(i), methodName, StringComparison.Ordinal))
                {
                    unityEvent.SetPersistentListenerState(i, UnityEventCallState.EditorAndRuntime);
                }
            }
        }

        private static bool HandleI2Components(
            GameObject targetObject,
            MigrationOptions options,
            string assetPath,
            PlannedComponentAction action,
            List<ManualReviewItem> runtimeReviewItems)
        {
            bool changed = false;
            Component[] components = targetObject.GetComponents<Component>();
            bool sawMissingScript = false;
            bool sawI2Component = false;

            for (int i = 0; i < components.Length; i++)
            {
                Component component = components[i];
                if (component == null)
                {
                    sawMissingScript = true;
                    sawI2Component = true;
                    continue;
                }

                if (!HasI2SerializedShape(component))
                {
                    continue;
                }

                sawI2Component = true;
                if (options.RemoveI2ComponentsAfterMigration)
                {
                    UnityEngine.Object.DestroyImmediate(component, true);
                    changed = true;
                }
                else
                {
                    Behaviour behaviour = component as Behaviour;
                    if (behaviour != null && behaviour.enabled)
                    {
                        behaviour.enabled = false;
                        EditorUtility.SetDirty(behaviour);
                        changed = true;
                    }
                }
            }

            if (options.RemoveI2ComponentsAfterMigration)
            {
                int removed = GameObjectUtility.RemoveMonoBehavioursWithMissingScript(targetObject);
                if (removed > 0)
                {
                    changed = true;
                }
            }
            else if (sawMissingScript && sawI2Component)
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

            return changed;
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

        private static Component ResolveTargetComponent(GameObject targetObject, TargetComponentKind kind)
        {
            switch (kind)
            {
                case TargetComponentKind.TmpText:
                    return targetObject.GetComponent<TMP_Text>();
                case TargetComponentKind.LegacyText:
                    return targetObject.GetComponent<Text>();
                case TargetComponentKind.UiImage:
                    return targetObject.GetComponent<Image>();
                case TargetComponentKind.SpriteRenderer:
                    return targetObject.GetComponent<SpriteRenderer>();
                default:
                    return null;
            }
        }

        private static GameObject FindByHierarchyPath(Transform root, string hierarchyPath)
        {
            if (root == null || string.IsNullOrEmpty(hierarchyPath))
            {
                return null;
            }

            string rootPath = BuildHierarchyPath(root);
            if (string.Equals(rootPath, hierarchyPath, StringComparison.Ordinal))
            {
                return root.gameObject;
            }

            return FindRecursive(root, hierarchyPath);
        }

        private static GameObject FindRecursive(Transform current, string hierarchyPath)
        {
            for (int i = 0; i < current.childCount; i++)
            {
                Transform child = current.GetChild(i);
                string childPath = BuildHierarchyPath(child);
                if (string.Equals(childPath, hierarchyPath, StringComparison.Ordinal))
                {
                    return child.gameObject;
                }

                GameObject nested = FindRecursive(child, hierarchyPath);
                if (nested != null)
                {
                    return nested;
                }
            }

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

        private static void AddUnique(List<string> paths, string path)
        {
            if (paths == null || string.IsNullOrEmpty(path) || paths.Contains(path))
            {
                return;
            }

            paths.Add(path);
        }
    }
}
