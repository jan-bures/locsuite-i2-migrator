using System;
using System.Collections.Generic;
using System.IO;
using LocSuite.I2Migrator.Editor.Model;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Pseudo;
using UnityEngine.Localization.Settings;

namespace LocSuite.I2Migrator.Editor.Execution
{
    /// <summary>
    /// Creates the LocalizationSettings object and Locale assets requested by a migration plan.
    /// Every operation is idempotent so re-running a migration never duplicates assets.
    /// </summary>
    public static class LocaleProvisioner
    {
        public static LocalizationSettings EnsureLocalizationSettings(
            MigrationOptions options,
            List<string> createdAssetPaths = null)
        {
            LocalizationSettings settings = LocalizationEditorSettings.ActiveLocalizationSettings;
            if (settings != null)
            {
                return settings;
            }

            MigrationOptions effectiveOptions = options ?? new MigrationOptions();
            string outputDirectory = NormalizeProjectPath(effectiveOptions.OutputDirectory);
            EnsureFolder(outputDirectory);

            string settingsPath = outputDirectory + "/LocalizationSettings.asset";
            settings = AssetDatabase.LoadAssetAtPath<LocalizationSettings>(settingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<LocalizationSettings>();
                AssetDatabase.CreateAsset(settings, settingsPath);
                AddUnique(createdAssetPaths, settingsPath);
            }

            LocalizationEditorSettings.ActiveLocalizationSettings = settings;
            EditorUtility.SetDirty(settings);
            return settings;
        }

        public static List<Locale> ProvisionLocales(
            MigrationPlan plan,
            MigrationOptions options,
            List<string> createdAssetPaths = null)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            EnsureLocalizationSettings(options, createdAssetPaths);
            MigrationOptions effectiveOptions = options ?? new MigrationOptions();
            string localesDirectory = NormalizeProjectPath(effectiveOptions.OutputDirectory) + "/Locales";
            EnsureFolder(localesDirectory);

            List<Locale> activeLocales = new List<Locale>();
            HashSet<string> seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < plan.Locales.Count; i++)
            {
                PlannedLocaleAction planned = plan.Locales[i];
                if (planned == null ||
                    planned.Action == LocaleActionKind.SkipDisabled ||
                    planned.Action == LocaleActionKind.Unmapped ||
                    string.IsNullOrEmpty(planned.ResolvedLocaleCode) ||
                    !seenCodes.Add(planned.ResolvedLocaleCode))
                {
                    continue;
                }

                Locale locale = FindExistingLocale(planned.ResolvedLocaleCode);
                if (locale == null)
                {
                    LocaleIdentifier identifier = new LocaleIdentifier(planned.ResolvedLocaleCode);
                    locale = Locale.CreateLocale(identifier);
                    string assetPath = localesDirectory + "/" + SanitizeFileName(planned.ResolvedLocaleCode) + ".asset";
                    assetPath = AssetDatabase.GenerateUniqueAssetPath(assetPath);
                    AssetDatabase.CreateAsset(locale, assetPath);
                    AddUnique(createdAssetPaths, assetPath);
                    planned.Action = LocaleActionKind.Create;
                    planned.AssetPath = assetPath;
                }
                else
                {
                    planned.Action = LocaleActionKind.Reuse;
                    planned.AssetPath = AssetDatabase.GetAssetPath(locale) ?? string.Empty;
                }

                if (!IsRegisteredLocale(locale))
                {
                    LocalizationEditorSettings.AddLocale(locale, false);
                }

                activeLocales.Add(locale);
            }

            return activeLocales;
        }

        private static Locale FindExistingLocale(string localeCode)
        {
            if (string.IsNullOrEmpty(localeCode))
            {
                return null;
            }

            List<Locale> candidates = new List<Locale>();
            try
            {
                candidates.AddRange(LocalizationEditorSettings.GetLocales());
            }
            catch (Exception)
            {
                // A missing or partially initialized Addressables configuration must not prevent
                // reuse of ordinary Locale assets that already exist in the project.
            }

            string[] guids = AssetDatabase.FindAssets("t:Locale");
            List<string> paths = new List<string>();
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path))
                {
                    paths.Add(path);
                }
            }

            paths.Sort(StringComparer.Ordinal);
            for (int i = 0; i < paths.Count; i++)
            {
                Locale asset = AssetDatabase.LoadAssetAtPath<Locale>(paths[i]);
                if (asset != null)
                {
                    candidates.Add(asset);
                }
            }

            HashSet<Locale> inspected = new HashSet<Locale>();
            for (int i = 0; i < candidates.Count; i++)
            {
                Locale candidate = candidates[i];
                if (candidate == null || candidate is PseudoLocale || !inspected.Add(candidate))
                {
                    continue;
                }

                if (string.Equals(candidate.Identifier.Code, localeCode, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static bool IsRegisteredLocale(Locale locale)
        {
            if (locale == null)
            {
                return false;
            }

            try
            {
                IList<Locale> registered = LocalizationEditorSettings.GetLocales();
                for (int i = 0; i < registered.Count; i++)
                {
                    Locale candidate = registered[i];
                    if (candidate == null || candidate is PseudoLocale)
                    {
                        continue;
                    }

                    if (candidate == locale ||
                        string.Equals(candidate.Identifier.Code, locale.Identifier.Code, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                return false;
            }

            return false;
        }

        internal static string NormalizeProjectPath(string path)
        {
            string normalized = string.IsNullOrEmpty(path) ? "Assets/Localization" : path.Replace('\\', '/');
            return normalized.TrimEnd('/');
        }

        internal static void EnsureFolder(string projectRelativeFolder)
        {
            string normalized = NormalizeProjectPath(projectRelativeFolder);
            if (string.IsNullOrEmpty(normalized) || AssetDatabase.IsValidFolder(normalized))
            {
                return;
            }

            string[] parts = normalized.Split('/');
            if (parts.Length == 0 || parts[0] != "Assets")
            {
                throw new ArgumentException("Generated localization assets must stay under Assets: " + normalized);
            }

            string current = "Assets";
            for (int i = 1; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i]))
                {
                    continue;
                }

                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    string fullNext = Path.Combine(Directory.GetCurrentDirectory(), next.Replace('/', Path.DirectorySeparatorChar));
                    if (Directory.Exists(fullNext))
                    {
                        AssetDatabase.Refresh();
                    }

                    if (!AssetDatabase.IsValidFolder(next))
                    {
                        AssetDatabase.CreateFolder(current, parts[i]);
                    }
                }

                current = next;
            }
        }

        private static string SanitizeFileName(string value)
        {
            string text = string.IsNullOrEmpty(value) ? "Locale" : value;
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < invalid.Length; i++)
            {
                text = text.Replace(invalid[i], '_');
            }

            return text.Replace('/', '_').Replace('\\', '_');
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
