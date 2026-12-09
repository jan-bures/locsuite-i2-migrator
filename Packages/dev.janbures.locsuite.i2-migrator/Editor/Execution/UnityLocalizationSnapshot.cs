using System;
using System.Collections.Generic;
using LocSuite.I2Migrator.Editor.Model;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine.Localization;
using UnityEngine.Localization.Metadata;
using UnityEngine.Localization.Pseudo;
using UnityEngine.Localization.Tables;

namespace LocSuite.I2Migrator.Editor.Execution
{
    /// <summary>
    /// Read-only view of the project's current Unity Localization assets. This type deliberately
    /// enumerates assets through <see cref="AssetDatabase.FindAssets(string)"/> instead of the
    /// LocalizationEditorSettings lookup helpers: those helpers can initialize Addressables and
    /// write project settings even when the caller only asked for a dry run.
    /// </summary>
    public sealed class UnityLocalizationSnapshot : IExistingLocalizationSnapshot
    {
        private Dictionary<string, Locale> _localesByCode;
        private Dictionary<string, StringTableCollection> _stringCollectionsByName;
        private Dictionary<SharedTableData, Dictionary<string, StringTable>> _stringTablesBySharedData;
        private Dictionary<string, AssetTableCollection> _assetCollectionsByName;
        private Dictionary<SharedTableData, List<AssetTable>> _assetTablesBySharedData;

        public bool HasLocale(string localeCode)
        {
            if (string.IsNullOrEmpty(localeCode))
            {
                return false;
            }

            EnsureLocales();
            return _localesByCode.ContainsKey(localeCode);
        }

        public bool HasStringTableCollection(string tableName)
        {
            if (string.IsNullOrEmpty(tableName))
            {
                return false;
            }

            EnsureStringCollections();
            return _stringCollectionsByName.ContainsKey(tableName);
        }

        public bool TryGetStringEntry(
            string tableName,
            string localeCode,
            string entryKey,
            out string existingValue,
            out bool existingIsSmart)
        {
            existingValue = null;
            existingIsSmart = false;

            StringTable table;
            if (!TryGetStringTable(tableName, localeCode, out table) || table == null)
            {
                return false;
            }

            StringTableEntry entry = table.GetEntry(entryKey);
            if (entry == null)
            {
                return false;
            }

            existingValue = entry.Value ?? string.Empty;
            existingIsSmart = entry.IsSmart;
            return true;
        }

        public bool HasStringTableEntry(string tableName, string entryKey)
        {
            if (string.IsNullOrEmpty(tableName) || string.IsNullOrEmpty(entryKey))
            {
                return false;
            }

            EnsureStringCollections();
            StringTableCollection collection;
            return _stringCollectionsByName.TryGetValue(tableName, out collection) &&
                   collection != null &&
                   collection.SharedData != null &&
                   collection.SharedData.Contains(entryKey);
        }

        public bool HasAssetTableEntry(string tableName, string entryKey)
        {
            if (string.IsNullOrEmpty(tableName) || string.IsNullOrEmpty(entryKey))
            {
                return false;
            }

            EnsureAssetCollections();
            AssetTableCollection collection;
            if (!_assetCollectionsByName.TryGetValue(tableName, out collection) ||
                collection == null ||
                collection.SharedData == null)
            {
                return false;
            }

            EnsureAssetTables();
            List<AssetTable> tables;
            if (!_assetTablesBySharedData.TryGetValue(collection.SharedData, out tables))
            {
                return false;
            }

            for (int i = 0; i < tables.Count; i++)
            {
                AssetTable table = tables[i];
                if (table == null)
                {
                    continue;
                }

                AssetTableEntry entry = table.GetEntry(entryKey);
                if (entry != null && !entry.IsEmpty && !string.IsNullOrEmpty(entry.Guid))
                {
                    return true;
                }
            }

            return false;
        }

        public bool TryGetStringEntryComment(
            string tableName,
            string localeCode,
            string entryKey,
            out string existingComment)
        {
            existingComment = null;

            StringTable table;
            if (!TryGetStringTable(tableName, localeCode, out table) || table == null)
            {
                return false;
            }

            StringTableEntry entry = table.GetEntry(entryKey);
            if (entry == null)
            {
                return false;
            }

            Comment comment = entry.GetMetadata<Comment>();
            existingComment = comment != null ? comment.CommentText ?? string.Empty : string.Empty;
            return true;
        }

        private bool TryGetStringTable(string tableName, string localeCode, out StringTable table)
        {
            table = null;
            if (string.IsNullOrEmpty(tableName) || string.IsNullOrEmpty(localeCode))
            {
                return false;
            }

            EnsureStringCollections();
            StringTableCollection collection;
            if (!_stringCollectionsByName.TryGetValue(tableName, out collection) ||
                collection == null ||
                collection.SharedData == null)
            {
                return false;
            }

            // Never touch collection.Tables here: Unity's LocalizationTableCollection.Tables getter
            // removes broken references and calls EditorUtility.SetDirty(collection) as a side effect.
            EnsureStringTables();
            Dictionary<string, StringTable> byLocale;
            if (_stringTablesBySharedData.TryGetValue(collection.SharedData, out byLocale) &&
                byLocale.TryGetValue(localeCode, out table) &&
                table != null)
            {
                return true;
            }

            table = null;
            return false;
        }

        private void EnsureLocales()
        {
            if (_localesByCode != null)
            {
                return;
            }

            _localesByCode = new Dictionary<string, Locale>(StringComparer.OrdinalIgnoreCase);
            string[] guids = AssetDatabase.FindAssets("t:Locale");
            List<string> paths = AssetGuidsToSortedPaths(guids);
            for (int i = 0; i < paths.Count; i++)
            {
                Locale locale = AssetDatabase.LoadAssetAtPath<Locale>(paths[i]);
                if (locale == null || locale is PseudoLocale)
                {
                    continue;
                }

                string code = locale.Identifier.Code;
                if (!string.IsNullOrEmpty(code) && !_localesByCode.ContainsKey(code))
                {
                    _localesByCode.Add(code, locale);
                }
            }
        }

        private void EnsureStringCollections()
        {
            if (_stringCollectionsByName != null)
            {
                return;
            }

            _stringCollectionsByName = new Dictionary<string, StringTableCollection>(StringComparer.OrdinalIgnoreCase);
            string[] guids = AssetDatabase.FindAssets("t:StringTableCollection");
            List<string> paths = AssetGuidsToSortedPaths(guids);
            for (int i = 0; i < paths.Count; i++)
            {
                StringTableCollection collection = AssetDatabase.LoadAssetAtPath<StringTableCollection>(paths[i]);
                if (collection == null || collection.SharedData == null)
                {
                    continue;
                }

                string tableName = collection.TableCollectionName;
                if (!string.IsNullOrEmpty(tableName) && !_stringCollectionsByName.ContainsKey(tableName))
                {
                    _stringCollectionsByName.Add(tableName, collection);
                }
            }
        }

        private void EnsureAssetCollections()
        {
            if (_assetCollectionsByName != null)
            {
                return;
            }

            _assetCollectionsByName = new Dictionary<string, AssetTableCollection>(StringComparer.OrdinalIgnoreCase);
            string[] guids = AssetDatabase.FindAssets("t:AssetTableCollection");
            List<string> paths = AssetGuidsToSortedPaths(guids);
            for (int i = 0; i < paths.Count; i++)
            {
                AssetTableCollection collection = AssetDatabase.LoadAssetAtPath<AssetTableCollection>(paths[i]);
                if (collection == null || collection.SharedData == null)
                {
                    continue;
                }

                string tableName = collection.TableCollectionName;
                if (!string.IsNullOrEmpty(tableName) && !_assetCollectionsByName.ContainsKey(tableName))
                {
                    _assetCollectionsByName.Add(tableName, collection);
                }
            }
        }

        private void EnsureStringTables()
        {
            if (_stringTablesBySharedData != null)
            {
                return;
            }

            _stringTablesBySharedData = new Dictionary<SharedTableData, Dictionary<string, StringTable>>();
            string[] guids = AssetDatabase.FindAssets("t:StringTable");
            List<string> paths = AssetGuidsToSortedPaths(guids);
            for (int i = 0; i < paths.Count; i++)
            {
                StringTable candidate = AssetDatabase.LoadAssetAtPath<StringTable>(paths[i]);
                if (candidate == null || candidate.SharedData == null)
                {
                    continue;
                }

                string code = candidate.LocaleIdentifier.Code;
                if (string.IsNullOrEmpty(code))
                {
                    continue;
                }

                Dictionary<string, StringTable> byLocale;
                if (!_stringTablesBySharedData.TryGetValue(candidate.SharedData, out byLocale))
                {
                    byLocale = new Dictionary<string, StringTable>(StringComparer.OrdinalIgnoreCase);
                    _stringTablesBySharedData.Add(candidate.SharedData, byLocale);
                }

                if (!byLocale.ContainsKey(code))
                {
                    byLocale.Add(code, candidate);
                }
            }
        }

        private void EnsureAssetTables()
        {
            if (_assetTablesBySharedData != null)
            {
                return;
            }

            _assetTablesBySharedData = new Dictionary<SharedTableData, List<AssetTable>>();
            string[] guids = AssetDatabase.FindAssets("t:AssetTable");
            List<string> paths = AssetGuidsToSortedPaths(guids);
            for (int i = 0; i < paths.Count; i++)
            {
                AssetTable candidate = AssetDatabase.LoadAssetAtPath<AssetTable>(paths[i]);
                if (candidate == null || candidate.SharedData == null)
                {
                    continue;
                }

                List<AssetTable> tables;
                if (!_assetTablesBySharedData.TryGetValue(candidate.SharedData, out tables))
                {
                    tables = new List<AssetTable>();
                    _assetTablesBySharedData.Add(candidate.SharedData, tables);
                }

                tables.Add(candidate);
            }
        }

        private static List<string> AssetGuidsToSortedPaths(string[] guids)
        {
            List<string> paths = new List<string>();
            if (guids == null)
            {
                return paths;
            }

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path))
                {
                    paths.Add(path);
                }
            }

            paths.Sort(StringComparer.Ordinal);
            return paths;
        }
    }
}
