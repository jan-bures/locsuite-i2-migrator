using System;
using System.Collections.Generic;
using System.IO;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.Parsing;
using LocSuite.I2Migrator.Editor.Scanning;
using UnityEditor;
using UnityEngine.Localization;

namespace LocSuite.I2Migrator.Editor.Execution
{
    /// <summary>
    /// Shared migration pipeline used by the Editor window, tests, and future batchmode CLI.
    /// Dry runs are strictly read-only; Execute is the only method that writes project assets.
    /// </summary>
    public static class MigrationEngine
    {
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
            foreach (string sourcePath in sourcePaths)
            {
                if (!string.IsNullOrEmpty(sourcePath) && !ordered.Contains(sourcePath))
                {
                    ordered.Add(sourcePath);
                }
            }

            ordered.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ordered.Count; i++)
            {
                string sourcePath = ordered[i];
                string extension = Path.GetExtension(sourcePath);
                if (string.Equals(extension, ".asset", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".prefab", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".unity", StringComparison.OrdinalIgnoreCase))
                {
                    List<I2SourceModel> models = I2YamlSourceParser.ParseAllFromFile(sourcePath);
                    for (int modelIndex = 0; modelIndex < models.Count; modelIndex++)
                    {
                        merged.MergeFrom(models[modelIndex]);
                    }
                }
                else if (string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(extension, ".tsv", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase))
                {
                    merged.MergeFrom(I2CsvParser.ParseFromFile(sourcePath));
                }
                else
                {
                    merged.ParseWarnings.Add("Unsupported I2 source file type and was skipped: " + sourcePath);
                }
            }

            return merged;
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
            }

            if (effectiveOptions.ScanCSharpScripts)
            {
                CSharpUsageScanResult usageScan = ScenePrefabScanner.ScanCSharpScripts(effectiveOptions, explicitScriptPaths);
                usages = usageScan.Usages;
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
            return RunDryRun(LoadSources(sourcePaths, options), options, explicitAssetPaths, explicitScriptPaths);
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
            MigrationPlan plan = precomputedPlan;
            MigrationResult result = new MigrationResult
            {
                DryRun = false,
                Succeeded = false
            };

            try
            {
                if (plan == null)
                {
                    MigrationResult dryRun = RunDryRun(model, effectiveOptions, explicitAssetPaths, explicitScriptPaths);
                    plan = dryRun.Plan;
                }

                result.Plan = plan;
                result.ManualReviewItems = new List<ManualReviewItem>(plan.ManualReviewItems);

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
                    out modifiedEntries);
                result.ModifiedEntries = modifiedEntries;

                List<ManualReviewItem> runtimeReviewItems = new List<ManualReviewItem>();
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

                if (!string.IsNullOrEmpty(effectiveOptions.ReportOutputDirectory))
                {
                    ReportExporter.WriteReports(effectiveOptions.ReportOutputDirectory, plan, result);
                }

                result.Succeeded = result.Errors.Count == 0;
            }
            catch (Exception ex)
            {
                result.Succeeded = false;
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
            return Execute(
                LoadSources(sourcePaths, options),
                options,
                precomputedPlan,
                explicitAssetPaths,
                explicitScriptPaths);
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
