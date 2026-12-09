using LocSuite.I2Migrator.Editor.Model;
using UnityEditor.Localization;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;

namespace LocSuite.I2Migrator.Editor.Execution
{
    /// <summary>
    /// Read-only view of the project's current Unity Localization assets. This type never
    /// creates or assigns LocalizationSettings; a missing settings object simply means every
    /// lookup returns false.
    /// </summary>
    public sealed class UnityLocalizationSnapshot : IExistingLocalizationSnapshot
    {
        public bool HasLocale(string localeCode)
        {
            if (string.IsNullOrEmpty(localeCode) ||
                LocalizationEditorSettings.ActiveLocalizationSettings == null)
            {
                return false;
            }

            return LocalizationEditorSettings.GetLocale(new LocaleIdentifier(localeCode)) != null;
        }

        public bool HasStringTableCollection(string tableName)
        {
            if (string.IsNullOrEmpty(tableName) ||
                LocalizationEditorSettings.ActiveLocalizationSettings == null)
            {
                return false;
            }

            return LocalizationEditorSettings.GetStringTableCollection(tableName) != null;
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

            if (string.IsNullOrEmpty(tableName) ||
                string.IsNullOrEmpty(localeCode) ||
                string.IsNullOrEmpty(entryKey) ||
                LocalizationEditorSettings.ActiveLocalizationSettings == null)
            {
                return false;
            }

            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(tableName);
            if (collection == null)
            {
                return false;
            }

            StringTable table = collection.GetTable(new LocaleIdentifier(localeCode)) as StringTable;
            if (table == null)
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
    }
}
