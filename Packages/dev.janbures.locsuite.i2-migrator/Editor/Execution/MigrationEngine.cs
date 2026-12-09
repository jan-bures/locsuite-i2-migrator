using System;
using System.Collections.Generic;
using System.IO;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.Parsing;
using LocSuite.I2Migrator.Editor.Scanning;
using UnityEditor;
using UnityEngine.Localization;
using UnityEngine.SceneManagement;

namespace LocSuite.I2Migrator.Editor.Execution
{
    /// <summary>
    /// Shared migration pipeline used by the Editor window, tests, and future batchmode CLI.
    /// Dry runs are strictly read-only; Execute is the only method that writes project assets.
    /// </summary>
    public static class MigrationEngine
    {
        private const string ReviewedPlanRequiredMessage =
            "A reviewed dry-run MigrationPlan is required before calling Execute. Run RunDryRun first.";

        private const string DirtySceneMessage =
            "Save or discard unsaved changes in open scenes before migrating scene assets.";

        public static I2SourceModel LoadSources(
            IEnumerable<string> sourcePaths,
            MigrationOptions options = null)
        {
            I2SourceModel merged = new I2SourceModel
            {
                SourceName = "MergedI2Sources",
                SourceKind = I2SourceKind.Unknown
            };

            if (sourcePaths == null)
            {
                return merged;
            }

            List<string> ordered = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string sourcePath in sourcePaths)
            {
                if (string.IsNullOrEmpty(sourcePath))
                {
                    throw new ArgumentException("I2 source paths must not be empty.", nameof(sourcePaths));
                }

                if (seen.Add(sourcePath))
                {
                    ordered.Add(sourcePath);
                }
            }

            for (int i = 0; i < ordered.Count; i++)
            {
                string sourcePath = ordered[i];
                if (!File.Exists(sourcePath))
                {
                    throw new FileNotFoundException("I2 source file not found: " + sourcePath, sourcePath);
                }

                string extension = Path.GetExtension(sourcePath);
                bool supported =
                    string.Equals(extension, ".asset", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".prefab", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".unity", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".tsv", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase);

                if (!supported)
                {
                    merged.ParseWarnings.Add("Unsupported I2 source file type and was skipped: " + sourcePath);
                    continue;
                }

                try
                {
                    if (string.Equals(extension, ".asset", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(extension, ".prefab", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(extension, ".unity", StringComparison.OrdinalIgnoreCase))
                    {
                        List<I2SourceModel> models = I2YamlSourceParser.ParseAllFromFile(sourcePath);
                        for (int modelIndex = 0; modelIndex < models.Count; modelIndex++)
                        {
                            StampTranslationSourcePaths(models[modelIndex]);
                            merged.MergeFrom(models[modelIndex]);
                        }
                    }
                    else
                    {
                        I2SourceModel parsedModel = I2CsvParser.ParseFromFile(sourcePath);
                        StampTranslationSourcePaths(parsedModel);
                        merged.MergeFrom(parsedModel);
                    }
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        "Failed to parse I2 source '" + sourcePath + "': " + ex.Message,
                        ex);
                }

                merged.SourcePaths.Add(sourcePath);
            }

            if (merged.SourcePaths.Count > 0)
            {
                merged.SourcePath = merged.SourcePaths[0];
            }

            return merged;
        }

        private static void StampTranslationSourcePaths(I2SourceModel model)
        {
            if (model == null || model.Terms == null)
            {
                return;
            }

            string sourcePath = model.SourcePath ?? string.Empty;
            if (sourcePath.Length == 0)
            {
                return;
            }

            for (int termIndex = 0; termIndex < model.Terms.Count; termIndex++)
            {
                I2TermEntry term = model.Terms[termIndex];
                if (term == null)
                {
                    continue;
                }

                if (term.TranslationSourcePaths == null)
                {
                    term.TranslationSourcePaths = new List<string>();
                }

                int slotCount = term.Translations != null ? term.Translations.Count : 0;
                while (term.TranslationSourcePaths.Count < slotCount)
                {
                    term.TranslationSourcePaths.Add(string.Empty);
                }

                for (int slotIndex = 0; slotIndex < slotCount; slotIndex++)
                {
                    if (!string.IsNullOrEmpty(term.Translations[slotIndex]))
                    {
                        term.TranslationSourcePaths[slotIndex] = sourcePath;
                    }
                }
            }
        }

        public static MigrationResult RunDryRun(
            I2SourceModel model,
            MigrationOptions options,
            IReadOnlyList<string> explicitAssetPaths = null,
            IReadOnlyList<string> explicitScriptPaths = null)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            MigrationOptions effectiveOptions = options ?? new MigrationOptions();
            List<PlannedComponentAction> components = null;
            List<PlannedCSharpUsage> usages = null;
            List<ManualReviewItem> upstream = ParseWarningReviewItems(model);

            if (effectiveOptions.ScanScenesAndPrefabs)
            {
                ScenePrefabScanResult scan = ScenePrefabScanner.ScanAssets(effectiveOptions, explicitAssetPaths);
                components = scan.Components;
                upstream.AddRange(scan.ManualReviewItems);
                upstream.AddRange(ScannerWarningReviewItems(scan.Warnings));
            }

            if (effectiveOptions.ScanCSharpScripts)
            {
                CSharpUsageScanResult usageScan = ScenePrefabScanner.ScanCSharpScripts(effectiveOptions, explicitScriptPaths);
                usages = usageScan.Usages;
                upstream.AddRange(ScannerWarningReviewItems(usageScan.Warnings));
            }

            MigrationPlan plan = MigrationPlanner.BuildPlan(
                model,
                effectiveOptions,
                new UnityLocalizationSnapshot(),
                components,
                usages,
                upstream);

            return new MigrationResult
            {
                DryRun = true,
                Succeeded = true,
                Plan = plan,
                ManualReviewItems = new List<ManualReviewItem>(plan.ManualReviewItems)
            };
        }

        public static MigrationResult RunDryRun(
            IEnumerable<string> sourcePaths,
            MigrationOptions options,
            IReadOnlyList<string> explicitAssetPaths = null,
            IReadOnlyList<string> explicitScriptPaths = null)
        {
            try
            {
                return RunDryRun(LoadSources(sourcePaths, options), options, explicitAssetPaths, explicitScriptPaths);
            }
            catch (Exception ex)
            {
                return new MigrationResult
                {
                    DryRun = true,
                    Succeeded = false,
                    Errors = { ex.GetType().Name + ": " + ex.Message }
                };
            }
        }

        public static MigrationResult Execute(
            I2SourceModel model,
            MigrationOptions options,
            MigrationPlan precomputedPlan = null,
            IReadOnlyList<string> explicitAssetPaths = null,
            IReadOnlyList<string> explicitScriptPaths = null)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            MigrationOptions effectiveOptions = options ?? new MigrationOptions();
            MigrationResult result = new MigrationResult
            {
                DryRun = false,
                Succeeded = false
            };

            if (precomputedPlan == null)
            {
                result.Errors.Add(ReviewedPlanRequiredMessage);
                return result;
            }

            MigrationPlan plan = precomputedPlan;
            result.Plan = plan;
            result.ManualReviewItems = new List<ManualReviewItem>(plan.ManualReviewItems);

            if (!MigrationPlanner.AreOptionsEquivalent(effectiveOptions, plan.OptionsSnapshot))
            {
                result.Errors.Add(
                    "Migration options changed after the dry-run preview. Run RunDryRun again and review the new plan before applying it.");
                return result;
            }

            if (PlanTouchesScenes(plan) && AnyOpenSceneIsDirty())
            {
                result.Errors.Add(DirtySceneMessage);
                return result;
            }

            string reportOutputError = ValidateReportOutputDirectory(effectiveOptions.ReportOutputDirectory);
            if (reportOutputError != null)
            {
                result.Errors.Add(reportOutputError);
                return result;
            }

            try
            {
                List<ManualReviewItem> runtimeReviewItems = new List<ManualReviewItem>();

                LocaleProvisioner.EnsureLocalizationSettings(effectiveOptions, result.CreatedLocaleAssets);
                List<Locale> activeLocales = LocaleProvisioner.ProvisionLocales(
                    plan,
                    effectiveOptions,
                    result.CreatedLocaleAssets);

                int modifiedEntries;
                StringTableWriter.WriteTables(
                    plan,
                    effectiveOptions,
                    activeLocales,
                    result.CreatedTableAssets,
                    out modifiedEntries,
                    runtimeReviewItems);
                result.ModifiedEntries = modifiedEntries;

                int modifiedComponents;
                ComponentMigrator.MigrateComponents(
                    plan,
                    effectiveOptions,
                    result.MutatedAssetPaths,
                    runtimeReviewItems,
                    out modifiedComponents);
                result.ModifiedComponents = modifiedComponents;

                if (runtimeReviewItems.Count > 0)
                {
                    plan.ManualReviewItems.AddRange(runtimeReviewItems);
                    result.ManualReviewItems.AddRange(runtimeReviewItems);
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                MigrationPlanner.RecalculateSummary(plan);
                result.Succeeded = result.Errors.Count == 0;

                if (!string.IsNullOrEmpty(effectiveOptions.ReportOutputDirectory))
                {
                    ReportExporter.WriteReports(effectiveOptions.ReportOutputDirectory, plan, result);
                }
            }
            catch (Exception ex)
            {
                result.Succeeded = false;
                result.JsonReportPath = string.Empty;
                result.MarkdownReportPath = string.Empty;
                result.Errors.Add(ex.GetType().Name + ": " + ex.Message);
            }

            return result;
        }

        public static MigrationResult Execute(
            IEnumerable<string> sourcePaths,
            MigrationOptions options,
            MigrationPlan precomputedPlan = null,
            IReadOnlyList<string> explicitAssetPaths = null,
            IReadOnlyList<string> explicitScriptPaths = null)
        {
            if (precomputedPlan == null)
            {
                return new MigrationResult
                {
                    DryRun = false,
                    Succeeded = false,
                    Errors = { ReviewedPlanRequiredMessage }
                };
            }

            try
            {
                return Execute(
                    LoadSources(sourcePaths, options),
                    options,
                    precomputedPlan,
                    explicitAssetPaths,
                    explicitScriptPaths);
            }
            catch (Exception ex)
            {
                return new MigrationResult
                {
                    DryRun = false,
                    Succeeded = false,
                    Plan = precomputedPlan,
                    Errors = { ex.GetType().Name + ": " + ex.Message }
                };
            }
        }

        private static string ValidateReportOutputDirectory(string reportOutputDirectory)
        {
            if (string.IsNullOrEmpty(reportOutputDirectory))
            {
                return null;
            }

            string directory;
            try
            {
                directory = Path.GetFullPath(reportOutputDirectory);
            }
            catch (Exception ex)
            {
                return "The report output directory is not a valid path: '" + reportOutputDirectory +
                       "' (" + ex.Message + "). Choose a writable directory before applying the migration.";
            }

            string cursor = directory;
            while (!string.IsNullOrEmpty(cursor))
            {
                if (File.Exists(cursor))
                {
                    return "The report output directory points at or under an existing file: '" + cursor +
                           "'. Choose a directory path before applying the migration.";
                }

                string parent = Path.GetDirectoryName(cursor);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, cursor, StringComparison.Ordinal))
                {
                    break;
                }

                cursor = parent;
            }

            string jsonPath = Path.Combine(directory, ReportExporter.JsonReportFileName);
            if (Directory.Exists(jsonPath))
            {
                return "The JSON report path is an existing directory: '" + jsonPath +
                       "'. Choose another report output directory before applying the migration.";
            }

            string markdownPath = Path.Combine(directory, ReportExporter.MarkdownReportFileName);
            if (Directory.Exists(markdownPath))
            {
                return "The Markdown report path is an existing directory: '" + markdownPath +
                       "'. Choose another report output directory before applying the migration.";
            }

            return null;
        }

        private static bool PlanTouchesScenes(MigrationPlan plan)
        {
            if (plan == null || plan.Components == null)
            {
                return false;
            }

            for (int i = 0; i < plan.Components.Count; i++)
            {
                PlannedComponentAction action = plan.Components[i];
                if (action != null &&
                    !string.IsNullOrEmpty(action.AssetPath) &&
                    action.AssetPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool AnyOpenSceneIsDirty()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.IsValid() && scene.isDirty)
                {
                    return true;
                }
            }

            return false;
        }

        private static List<ManualReviewItem> ScannerWarningReviewItems(IReadOnlyList<string> warnings)
        {
            List<ManualReviewItem> items = new List<ManualReviewItem>();
            if (warnings == null)
            {
                return items;
            }

            for (int i = 0; i < warnings.Count; i++)
            {
                string warning = warnings[i] ?? string.Empty;
                if (warning.Length == 0)
                {
                    continue;
                }

                items.Add(new ManualReviewItem(
                    ManualReviewCategory.YamlParseFallback,
                    ManualReviewSeverity.Warning,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    warning,
                    "Inspect the scanner warning before applying the migration.",
                    "The scanner reported: " + warning));
            }

            return items;
        }

        private static List<ManualReviewItem> ParseWarningReviewItems(I2SourceModel model)
        {
            List<ManualReviewItem> items = new List<ManualReviewItem>();
            if (model.ParseWarnings == null)
            {
                return items;
            }

            for (int i = 0; i < model.ParseWarnings.Count; i++)
            {
                string warning = model.ParseWarnings[i] ?? string.Empty;
                bool duplicate = warning.IndexOf("duplicate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 warning.IndexOf("conflicting", StringComparison.OrdinalIgnoreCase) >= 0;
                items.Add(new ManualReviewItem(
                    duplicate ? ManualReviewCategory.DuplicateTerm : ManualReviewCategory.YamlParseFallback,
                    ManualReviewSeverity.Warning,
                    model.SourcePath ?? string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    warning,
                    duplicate
                        ? "Keep one canonical translation for the term, or rename the duplicate source term."
                        : "Inspect the source parse warning before applying the migration.",
                    "The source parser reported: " + warning));
            }

            return items;
        }
    }
}
