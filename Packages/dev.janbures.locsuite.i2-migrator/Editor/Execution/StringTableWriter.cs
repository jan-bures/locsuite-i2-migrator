using System;
using System.Collections.Generic;
using LocSuite.I2Migrator.Editor.Model;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine.Localization;
using UnityEngine.Localization.Metadata;
using UnityEngine.Localization.Tables;

namespace LocSuite.I2Migrator.Editor.Execution
{
    /// <summary>
    /// Applies planned string entry additions and updates to Unity Localization table assets.
    /// Only explicit Add/Update actions are written; unchanged, preserved, and unsupported
    /// entries are left byte-for-byte alone.
    /// </summary>
    public static class StringTableWriter
    {
        public static void WriteTables(
            MigrationPlan plan,
            MigrationOptions options,
            IList<Locale> activeLocales,
            List<string> createdTableAssets,
            out int modifiedEntries,
            List<ManualReviewItem> runtimeReviewItems = null)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            modifiedEntries = 0;
            MigrationOptions effectiveOptions = options ?? new MigrationOptions();
            string tablesDirectory = LocaleProvisioner.NormalizeProjectPath(effectiveOptions.OutputDirectory) + "/Tables";
            LocaleProvisioner.EnsureFolder(tablesDirectory);

            Dictionary<string, List<PlannedEntryAction>> entriesByTable = GroupEntries(plan);
            List<string> tableNames = new List<string>(entriesByTable.Keys);
            tableNames.Sort(StringComparer.Ordinal);

            for (int tableIndex = 0; tableIndex < tableNames.Count; tableIndex++)
            {
                string tableName = tableNames[tableIndex];
                StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(tableName);
                if (collection == null)
                {
                    IList<Locale> locales = activeLocales ?? new List<Locale>();
                    collection = LocalizationEditorSettings.CreateStringTableCollection(
                        tableName,
                        tablesDirectory,
                        locales);

                    TrackAsset(createdTableAssets, AssetDatabase.GetAssetPath(collection));
                }

                if (collection == null)
                {
                    throw new InvalidOperationException("Could not create or load string table collection '" + tableName + "'.");
                }

                HashSet<string> requiredLocales = CollectRequiredLocales(entriesByTable[tableName], activeLocales);
                Dictionary<string, StringTable> tablesByLocale = EnsureTables(collection, requiredLocales, createdTableAssets);

                List<PlannedEntryAction> entries = entriesByTable[tableName];
                bool collectionDirty = false;
                for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
                {
                    PlannedEntryAction planned = entries[entryIndex];
                    if (planned == null ||
                        (planned.Action != EntryActionKind.Add && planned.Action != EntryActionKind.Update))
                    {
                        continue;
                    }

                    StringTable table;
                    if (!tablesByLocale.TryGetValue(planned.LocaleCode, out table) || table == null)
                    {
                        table = collection.AddNewTable(new LocaleIdentifier(planned.LocaleCode)) as StringTable;
                        if (table == null)
                        {
                            continue;
                        }

                        tablesByLocale[planned.LocaleCode] = table;
                        TrackAsset(createdTableAssets, AssetDatabase.GetAssetPath(table));
                    }

                    StringTableEntry entry = table.GetEntry(planned.EntryKey);
                    if (ShouldPreserveWriteTimeEntry(planned, entry, effectiveOptions))
                    {
                        AddPreservedEntryReview(runtimeReviewItems, tableName, planned);
                        continue;
                    }

                    if (entry == null)
                    {
                        entry = table.AddEntry(planned.EntryKey, planned.ConvertedValue ?? string.Empty);
                    }

                    entry.Value = planned.ConvertedValue ?? string.Empty;
                    entry.IsSmart = planned.IsSmart;
                    ApplyComment(entry, planned.Description);
                    EditorUtility.SetDirty(table);
                    collectionDirty = true;
                    modifiedEntries++;
                }

                if (collectionDirty)
                {
                    EditorUtility.SetDirty(collection);
                    if (collection.SharedData != null)
                    {
                        EditorUtility.SetDirty(collection.SharedData);
                        TrackAsset(createdTableAssets, AssetDatabase.GetAssetPath(collection.SharedData));
                    }
                }
            }
        }

        private static bool ShouldPreserveWriteTimeEntry(
            PlannedEntryAction planned,
            StringTableEntry existingEntry,
            MigrationOptions options)
        {
            if (!options.PreserveExistingEntriesOnRerun || existingEntry == null)
            {
                return false;
            }

            // A normal reviewed plan emits SkipExisting for entries that existed during preview.
            // Re-checking here closes the race where a user creates the entry after the preview,
            // and also protects Execute from stale or hand-edited Add/Update plans.
            return planned.Action == EntryActionKind.Add || planned.Action == EntryActionKind.Update;
        }

        private static void AddPreservedEntryReview(
            List<ManualReviewItem> runtimeReviewItems,
            string tableName,
            PlannedEntryAction planned)
        {
            if (runtimeReviewItems == null || planned == null)
            {
                return;
            }

            runtimeReviewItems.Add(new ManualReviewItem(
                ManualReviewCategory.DuplicateTerm,
                ManualReviewSeverity.Warning,
                string.Empty,
                string.Empty,
                planned.EntryKey,
                planned.LocaleCode,
                planned.ConvertedValue,
                "Keep the existing table entry, or disable PreserveExistingEntriesOnRerun and rebuild the plan.",
                "Table '" + tableName + "' already contained key '" + planned.EntryKey + "' at write time. " +
                "The entry was created after the preview or came from a stale plan, so it was preserved."));
        }

        private static Dictionary<string, List<PlannedEntryAction>> GroupEntries(MigrationPlan plan)
        {
            Dictionary<string, List<PlannedEntryAction>> grouped =
                new Dictionary<string, List<PlannedEntryAction>>(StringComparer.Ordinal);
            for (int i = 0; i < plan.Entries.Count; i++)
            {
                PlannedEntryAction entry = plan.Entries[i];
                if (entry == null ||
                    (entry.Action != EntryActionKind.Add && entry.Action != EntryActionKind.Update))
                {
                    // Only writes are grouped. A table whose entries are all skipped, held for
                    // manual review, unsupported, or unchanged must not create a new collection.
                    continue;
                }

                List<PlannedEntryAction> list;
                if (!grouped.TryGetValue(entry.TableName, out list))
                {
                    list = new List<PlannedEntryAction>();
                    grouped[entry.TableName] = list;
                }

                list.Add(entry);
            }

            return grouped;
        }

        private static HashSet<string> CollectRequiredLocales(
            List<PlannedEntryAction> entries,
            IList<Locale> activeLocales)
        {
            HashSet<string> required = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (activeLocales != null)
            {
                for (int i = 0; i < activeLocales.Count; i++)
                {
                    if (activeLocales[i] != null)
                    {
                        required.Add(activeLocales[i].Identifier.Code ?? string.Empty);
                    }
                }
            }

            for (int i = 0; i < entries.Count; i++)
            {
                if (!string.IsNullOrEmpty(entries[i].LocaleCode))
                {
                    required.Add(entries[i].LocaleCode);
                }
            }

            required.Remove(string.Empty);
            return required;
        }

        private static Dictionary<string, StringTable> EnsureTables(
            StringTableCollection collection,
            HashSet<string> requiredLocales,
            List<string> createdTableAssets)
        {
            Dictionary<string, StringTable> tables = new Dictionary<string, StringTable>(StringComparer.OrdinalIgnoreCase);
            List<string> sorted = new List<string>(requiredLocales);
            sorted.Sort(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < sorted.Count; i++)
            {
                LocaleIdentifier identifier = new LocaleIdentifier(sorted[i]);
                StringTable table = collection.GetTable(identifier) as StringTable;
                if (table == null)
                {
                    table = collection.AddNewTable(identifier) as StringTable;
                    if (table != null)
                    {
                        TrackAsset(createdTableAssets, AssetDatabase.GetAssetPath(table));
                    }
                }

                if (table != null)
                {
                    tables[sorted[i]] = table;
                }
            }

            return tables;
        }

        private static void ApplyComment(StringTableEntry entry, string description)
        {
            if (entry == null || string.IsNullOrEmpty(description))
            {
                return;
            }

            Comment existing = entry.GetMetadata<Comment>();
            if (existing != null)
            {
                if (!string.Equals(existing.CommentText, description, StringComparison.Ordinal))
                {
                    existing.CommentText = description;
                }

                return;
            }

            entry.AddMetadata(new Comment
            {
                CommentText = description
            });
        }

        private static void TrackAsset(List<string> paths, string path)
        {
            if (paths == null || string.IsNullOrEmpty(path) || paths.Contains(path))
            {
                return;
            }

            paths.Add(path);
        }
    }
}
