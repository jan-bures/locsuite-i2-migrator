using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using LocSuite.I2Migrator.Editor.Model;

namespace LocSuite.I2Migrator.Editor.Execution
{
    /// <summary>
    /// Writes the migration plan as deterministic JSON and Markdown. The exporter has no Unity or
    /// third-party dependency: it only builds text, so reports can be produced from a dry run in
    /// pure .NET tests and in the Editor with byte-identical output.
    /// </summary>
    public static class ReportExporter
    {
        /// <summary>File name of the JSON report.</summary>
        public const string JsonReportFileName = "migration-report.json";

        /// <summary>File name of the Markdown report.</summary>
        public const string MarkdownReportFileName = "migration-report.md";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>
        /// Renders the plan as RFC 8259 JSON. When <paramref name="generatedUtc"/> is
        /// <c>null</c>, no timestamp is written so consecutive dry runs stay byte-identical.
        /// </summary>
        public static string ExportJson(
            MigrationPlan plan,
            MigrationResult result = null,
            string generatedUtc = null)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            JsonTextWriter writer = new JsonTextWriter();
            writer.StartObject();
            writer.Property("schemaVersion");
            writer.WriteNumber(1);

            if (generatedUtc != null)
            {
                writer.Property("generatedUtc");
                writer.WriteString(generatedUtc);
            }

            writer.Property("sources");
            WriteStringArray(writer, plan.Sources);

            writer.Property("options");
            WriteOptions(writer, plan.OptionsSnapshot ?? new MigrationOptions());

            writer.Property("summary");
            WriteSummary(writer, plan.Summary ?? new MigrationPlanSummary());

            writer.Property("locales");
            writer.StartArray();
            for (int i = 0; i < plan.Locales.Count; i++)
            {
                WriteLocale(writer, plan.Locales[i]);
            }

            writer.EndArray();

            writer.Property("tables");
            writer.StartArray();
            for (int i = 0; i < plan.Tables.Count; i++)
            {
                WriteTable(writer, plan.Tables[i]);
            }

            writer.EndArray();

            writer.Property("entries");
            writer.StartArray();
            for (int i = 0; i < plan.Entries.Count; i++)
            {
                WriteEntry(writer, plan.Entries[i]);
            }

            writer.EndArray();

            writer.Property("components");
            writer.StartArray();
            for (int i = 0; i < plan.Components.Count; i++)
            {
                WriteComponent(writer, plan.Components[i]);
            }

            writer.EndArray();

            writer.Property("csharpUsages");
            writer.StartArray();
            for (int i = 0; i < plan.CSharpUsages.Count; i++)
            {
                WriteUsage(writer, plan.CSharpUsages[i]);
            }

            writer.EndArray();

            writer.Property("manualReviewItems");
            writer.StartArray();
            for (int i = 0; i < plan.ManualReviewItems.Count; i++)
            {
                WriteReviewItem(writer, plan.ManualReviewItems[i]);
            }

            writer.EndArray();

            if (result != null)
            {
                writer.Property("result");
                WriteResult(writer, plan, result);
            }

            writer.EndObject();
            return writer.ToString() + "\n";
        }

        /// <summary>
        /// Renders the plan as a Markdown report with a summary, every planned action, and the
        /// full manual review list.
        /// </summary>
        public static string ExportMarkdown(
            MigrationPlan plan,
            MigrationResult result = null,
            string generatedUtc = null)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            MigrationPlanSummary summary = plan.Summary ?? new MigrationPlanSummary();
            StringBuilder builder = new StringBuilder();

            builder.Append("# I2 Localization migration report\n\n");
            if (generatedUtc != null)
            {
                builder.Append("Generated (UTC): ").Append(generatedUtc).Append("\n\n");
            }

            builder.Append("## Summary\n\n");
            builder.Append("| Measure | Count |\n");
            builder.Append("| --- | --- |\n");
            AppendSummaryRow(builder, "Sources", plan.Sources.Count);
            AppendSummaryRow(builder, "Locales to create", summary.LocalesCreate);
            AppendSummaryRow(builder, "Locales to reuse", summary.LocalesReuse);
            AppendSummaryRow(builder, "Locales skipped (disabled)", summary.LocalesSkipDisabled);
            AppendSummaryRow(builder, "Locales unmapped", summary.LocalesUnmapped);
            AppendSummaryRow(builder, "Tables to create", summary.TablesCreate);
            AppendSummaryRow(builder, "Tables to reuse", summary.TablesReuse);
            AppendSummaryRow(builder, "Entries to add", summary.EntriesAdd);
            AppendSummaryRow(builder, "Entries to update", summary.EntriesUpdate);
            AppendSummaryRow(builder, "Entries skipped (existing)", summary.EntriesSkipExisting);
            AppendSummaryRow(builder, "Entries unchanged", summary.EntriesUnchanged);
            AppendSummaryRow(builder, "Entries skipped (unsupported type)", summary.EntriesSkipUnsupportedType);
            AppendSummaryRow(builder, "Entries skipped (manual review)", summary.EntriesSkipManualReview);
            AppendSummaryRow(builder, "Components to migrate", summary.ComponentsMigrate);
            AppendSummaryRow(builder, "Components already migrated", summary.ComponentsAlreadyMigrated);
            AppendSummaryRow(builder, "Components skipped (manual review)", summary.ComponentsSkipManualReview);
            AppendSummaryRow(builder, "C# usages", summary.CSharpUsageCount);
            AppendSummaryRow(builder, "Review items: info", summary.ReviewInfoCount);
            AppendSummaryRow(builder, "Review items: warning", summary.ReviewWarningCount);
            AppendSummaryRow(builder, "Review items: action required", summary.ReviewActionRequiredCount);
            builder.Append('\n');

            builder.Append("## Sources\n\n");
            if (plan.Sources.Count == 0)
            {
                builder.Append("_None._\n\n");
            }
            else
            {
                for (int i = 0; i < plan.Sources.Count; i++)
                {
                    builder.Append("- ").Append(EscapeCell(plan.Sources[i])).Append('\n');
                }

                builder.Append('\n');
            }

            builder.Append("## Locales\n\n");
            if (plan.Locales.Count == 0)
            {
                builder.Append("_None._\n\n");
            }
            else
            {
                builder.Append("| Locale | Source name | Source code | Action | Disabled |\n");
                builder.Append("| --- | --- | --- | --- | --- |\n");
                for (int i = 0; i < plan.Locales.Count; i++)
                {
                    PlannedLocaleAction locale = plan.Locales[i];
                    builder.Append("| ")
                        .Append(EscapeCell(locale.ResolvedLocaleCode)).Append(" | ")
                        .Append(EscapeCell(locale.SourceName)).Append(" | ")
                        .Append(EscapeCell(locale.SourceCode)).Append(" | ")
                        .Append(locale.Action.ToString()).Append(" | ")
                        .Append(locale.IsDisabled ? "yes" : "no").Append(" |\n");
                }

                builder.Append('\n');
            }

            builder.Append("## Tables\n\n");
            if (plan.Tables.Count == 0)
            {
                builder.Append("_None._\n\n");
            }
            else
            {
                builder.Append("| Table | Action | Asset |\n");
                builder.Append("| --- | --- | --- |\n");
                for (int i = 0; i < plan.Tables.Count; i++)
                {
                    PlannedTableAction table = plan.Tables[i];
                    builder.Append("| ")
                        .Append(EscapeCell(table.TableName)).Append(" | ")
                        .Append(table.Action.ToString()).Append(" | ")
                        .Append(EscapeCell(table.AssetPath)).Append(" |\n");
                }

                builder.Append('\n');
            }

            builder.Append("## Entries\n\n");
            if (plan.Entries.Count == 0)
            {
                builder.Append("_None._\n\n");
            }
            else
            {
                builder.Append("| Table | Key | Locale | Action | Smart | Original | Converted |\n");
                builder.Append("| --- | --- | --- | --- | --- | --- | --- |\n");
                for (int i = 0; i < plan.Entries.Count; i++)
                {
                    PlannedEntryAction entry = plan.Entries[i];
                    builder.Append("| ")
                        .Append(EscapeCell(entry.TableName)).Append(" | ")
                        .Append(EscapeCell(entry.EntryKey)).Append(" | ")
                        .Append(EscapeCell(entry.LocaleCode)).Append(" | ")
                        .Append(DescribeEntryAction(entry.Action)).Append(" | ")
                        .Append(entry.IsSmart ? "yes" : "no").Append(" | ")
                        .Append(EscapeCell(entry.OriginalValue)).Append(" | ")
                        .Append(EscapeCell(entry.ConvertedValue)).Append(" |\n");
                }

                builder.Append('\n');
            }

            builder.Append("## Components\n\n");
            if (plan.Components.Count == 0)
            {
                builder.Append("_None._\n\n");
            }
            else
            {
                builder.Append("| Asset | Hierarchy | Term | Table | Key | Target | Localizer | Action |\n");
                builder.Append("| --- | --- | --- | --- | --- | --- | --- | --- |\n");
                for (int i = 0; i < plan.Components.Count; i++)
                {
                    PlannedComponentAction component = plan.Components[i];
                    builder.Append("| ")
                        .Append(EscapeCell(component.AssetPath)).Append(" | ")
                        .Append(EscapeCell(component.HierarchyPath)).Append(" | ")
                        .Append(EscapeCell(component.PrimaryTerm)).Append(" | ")
                        .Append(EscapeCell(component.TargetTableName)).Append(" | ")
                        .Append(EscapeCell(component.TargetEntryKey)).Append(" | ")
                        .Append(component.TargetComponentType.ToString()).Append(" | ")
                        .Append(component.TargetLocalizerType.ToString()).Append(" | ")
                        .Append(component.Action.ToString()).Append(" |\n");
                }

                builder.Append('\n');
            }

            builder.Append("## C# usages\n\n");
            if (plan.CSharpUsages.Count == 0)
            {
                builder.Append("_None._\n\n");
            }
            else
            {
                builder.Append("| Asset | Line | Symbol | Snippet | Suggestion |\n");
                builder.Append("| --- | --- | --- | --- | --- |\n");
                for (int i = 0; i < plan.CSharpUsages.Count; i++)
                {
                    PlannedCSharpUsage usage = plan.CSharpUsages[i];
                    builder.Append("| ")
                        .Append(EscapeCell(usage.AssetPath)).Append(" | ")
                        .Append(usage.LineNumber.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                        .Append(EscapeCell(usage.Symbol)).Append(" | ")
                        .Append(EscapeCell(usage.LineSnippet)).Append(" | ")
                        .Append(EscapeCell(usage.Suggestion)).Append(" |\n");
                }

                builder.Append('\n');
            }

            builder.Append("## Manual review\n\n");
            if (plan.ManualReviewItems.Count == 0)
            {
                builder.Append("_None._\n\n");
            }
            else
            {
                builder.Append("| Category | Severity | Asset | Object | Term | Locale | Original | Suggested Action | Details |\n");
                builder.Append("| --- | --- | --- | --- | --- | --- | --- | --- | --- |\n");
                for (int i = 0; i < plan.ManualReviewItems.Count; i++)
                {
                    ManualReviewItem item = plan.ManualReviewItems[i];
                    builder.Append("| ")
                        .Append(item.Category.ToString()).Append(" | ")
                        .Append(item.Severity.ToString()).Append(" | ")
                        .Append(EscapeCell(item.SourcePath)).Append(" | ")
                        .Append(EscapeCell(item.ObjectPath)).Append(" | ")
                        .Append(EscapeCell(item.TermKey)).Append(" | ")
                        .Append(EscapeCell(item.LocaleCode)).Append(" | ")
                        .Append(EscapeCell(item.OriginalValue)).Append(" | ")
                        .Append(EscapeCell(item.SuggestedAction)).Append(" | ")
                        .Append(EscapeCell(item.Details)).Append(" |\n");
                }

                builder.Append('\n');
            }

            if (result != null)
            {
                builder.Append("## Result\n\n");
                builder.Append("- Status: ").Append(GetRunStatusLabel(plan, result, true)).Append('\n');
                builder.Append("- Dry run: ").Append(result.DryRun ? "yes" : "no").Append('\n');
                builder.Append("- Succeeded: ").Append(result.Succeeded ? "yes" : "no").Append('\n');
                builder.Append("- Modified entries: ")
                    .Append(result.ModifiedEntries.ToString(CultureInfo.InvariantCulture)).Append('\n');
                builder.Append("- Modified components: ")
                    .Append(result.ModifiedComponents.ToString(CultureInfo.InvariantCulture)).Append('\n');
                builder.Append("- Created locale assets: ")
                    .Append(result.CreatedLocaleAssets.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                builder.Append("- Created table assets: ")
                    .Append(result.CreatedTableAssets.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                builder.Append("- Mutated assets: ")
                    .Append(result.MutatedAssetPaths.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                builder.Append("- JSON report: ")
                    .Append(EscapeCell(result.JsonReportPath)).Append('\n');
                builder.Append("- Markdown report: ")
                    .Append(EscapeCell(result.MarkdownReportPath)).Append('\n');
                builder.Append("- Errors: ")
                    .Append(result.Errors.Count.ToString(CultureInfo.InvariantCulture)).Append("\n\n");

                if (result.Errors.Count > 0)
                {
                    for (int i = 0; i < result.Errors.Count; i++)
                    {
                        builder.Append("- ").Append(EscapeCell(result.Errors[i])).Append('\n');
                    }

                    builder.Append('\n');
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// Writes <c>migration-report.json</c> and <c>migration-report.md</c> into
        /// <paramref name="outputDirectory"/> as UTF-8 without BOM using LF line endings.
        /// </summary>
        public static void WriteReports(
            string outputDirectory,
            MigrationPlan plan,
            MigrationResult result = null,
            string generatedUtc = null)
        {
            if (string.IsNullOrEmpty(outputDirectory))
            {
                throw new ArgumentException("A report output directory is required.", nameof(outputDirectory));
            }

            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            string directory = Path.GetFullPath(outputDirectory);
            Directory.CreateDirectory(directory);

            string jsonPath = Path.Combine(directory, JsonReportFileName);
            string markdownPath = Path.Combine(directory, MarkdownReportFileName);

            if (Directory.Exists(jsonPath))
            {
                if (result != null)
                {
                    result.JsonReportPath = string.Empty;
                    result.MarkdownReportPath = string.Empty;
                }

                throw new IOException("Cannot write JSON report because a directory exists at '" + jsonPath + "'.");
            }

            if (Directory.Exists(markdownPath))
            {
                if (result != null)
                {
                    result.JsonReportPath = string.Empty;
                    result.MarkdownReportPath = string.Empty;
                }

                throw new IOException("Cannot write Markdown report because a directory exists at '" + markdownPath + "'.");
            }

            string token = Guid.NewGuid().ToString("N");
            string tempJsonPath = Path.Combine(directory, "." + JsonReportFileName + "." + token + ".tmp");
            string tempMarkdownPath = Path.Combine(directory, "." + MarkdownReportFileName + "." + token + ".tmp");
            bool hadExistingJson = false;
            byte[] backupJsonBytes = null;
            bool replacedJson = false;

            try
            {
                // Record the paths before serializing so the written JSON and Markdown already name
                // the files that contain them. Roll back files and paths if anything throws.
                if (result != null)
                {
                    result.JsonReportPath = jsonPath;
                    result.MarkdownReportPath = markdownPath;
                }

                string jsonContent = ExportJson(plan, result, generatedUtc);
                string markdownContent = ExportMarkdown(plan, result, generatedUtc);

                hadExistingJson = File.Exists(jsonPath);
                backupJsonBytes = hadExistingJson ? File.ReadAllBytes(jsonPath) : null;

                File.WriteAllText(tempJsonPath, jsonContent, Utf8NoBom);
                File.WriteAllText(tempMarkdownPath, markdownContent, Utf8NoBom);

                if (hadExistingJson)
                {
                    File.Delete(jsonPath);
                }

                File.Move(tempJsonPath, jsonPath);
                replacedJson = true;

                if (File.Exists(markdownPath))
                {
                    File.Delete(markdownPath);
                }

                File.Move(tempMarkdownPath, markdownPath);
            }
            catch
            {
                TryDeleteFile(tempJsonPath);
                TryDeleteFile(tempMarkdownPath);

                if (replacedJson)
                {
                    TryDeleteFile(jsonPath);
                    if (hadExistingJson && backupJsonBytes != null)
                    {
                        try
                        {
                            File.WriteAllBytes(jsonPath, backupJsonBytes);
                        }
                        catch (Exception)
                        {
                            // Best-effort restore of previous file.
                        }
                    }
                }

                if (result != null)
                {
                    result.JsonReportPath = string.Empty;
                    result.MarkdownReportPath = string.Empty;
                }

                throw;
            }
        }

        private static void TryDeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception)
            {
                // Best-effort cleanup of temp/partial output.
            }
        }

        private static void WriteOptions(JsonTextWriter writer, MigrationOptions options)
        {
            List<string> overrideKeys = new List<string>();
            if (options.LocaleCodeOverrides != null)
            {
                foreach (string key in options.LocaleCodeOverrides.Keys)
                {
                    overrideKeys.Add(key);
                }

                overrideKeys.Sort(StringComparer.Ordinal);
            }

            writer.StartObject();
            writer.Property("defaultTableName");
            writer.WriteString(options.DefaultTableName ?? string.Empty);
            writer.Property("splitStrategy");
            writer.WriteString(options.SplitStrategy.ToString());
            writer.Property("customTableRegex");
            writer.WriteString(options.CustomTableRegex ?? string.Empty);
            writer.Property("outputDirectory");
            writer.WriteString(options.OutputDirectory ?? string.Empty);
            writer.Property("localeCodeOverrides");
            writer.StartObject();
            for (int i = 0; i < overrideKeys.Count; i++)
            {
                writer.Property(overrideKeys[i]);
                writer.WriteString(options.LocaleCodeOverrides[overrideKeys[i]] ?? string.Empty);
            }

            writer.EndObject();
            writer.Property("convertParametersToSmartStrings");
            writer.WriteBool(options.ConvertParametersToSmartStrings);
            writer.Property("preserveExistingEntriesOnRerun");
            writer.WriteBool(options.PreserveExistingEntriesOnRerun);
            writer.Property("removeI2ComponentsAfterMigration");
            writer.WriteBool(options.RemoveI2ComponentsAfterMigration);
            writer.Property("includeDisabledLanguages");
            writer.WriteBool(options.IncludeDisabledLanguages);
            writer.Property("assetSearchRoots");
            WriteStringArray(writer, options.AssetSearchRoots);
            writer.Property("scanScenesAndPrefabs");
            writer.WriteBool(options.ScanScenesAndPrefabs);
            writer.Property("scanCSharpScripts");
            writer.WriteBool(options.ScanCSharpScripts);
            writer.Property("reportOutputDirectory");
            writer.WriteString(options.ReportOutputDirectory ?? string.Empty);
            writer.EndObject();
        }

        private static void WriteSummary(JsonTextWriter writer, MigrationPlanSummary summary)
        {
            writer.StartObject();
            writer.Property("localesCreate");
            writer.WriteNumber(summary.LocalesCreate);
            writer.Property("localesReuse");
            writer.WriteNumber(summary.LocalesReuse);
            writer.Property("localesSkipDisabled");
            writer.WriteNumber(summary.LocalesSkipDisabled);
            writer.Property("localesUnmapped");
            writer.WriteNumber(summary.LocalesUnmapped);
            writer.Property("tablesCreate");
            writer.WriteNumber(summary.TablesCreate);
            writer.Property("tablesReuse");
            writer.WriteNumber(summary.TablesReuse);
            writer.Property("entriesAdd");
            writer.WriteNumber(summary.EntriesAdd);
            writer.Property("entriesUpdate");
            writer.WriteNumber(summary.EntriesUpdate);
            writer.Property("entriesSkipExisting");
            writer.WriteNumber(summary.EntriesSkipExisting);
            writer.Property("entriesUnchanged");
            writer.WriteNumber(summary.EntriesUnchanged);
            writer.Property("entriesSkipUnsupportedType");
            writer.WriteNumber(summary.EntriesSkipUnsupportedType);
            writer.Property("entriesSkipManualReview");
            writer.WriteNumber(summary.EntriesSkipManualReview);
            writer.Property("componentsMigrate");
            writer.WriteNumber(summary.ComponentsMigrate);
            writer.Property("componentsAlreadyMigrated");
            writer.WriteNumber(summary.ComponentsAlreadyMigrated);
            writer.Property("componentsSkipManualReview");
            writer.WriteNumber(summary.ComponentsSkipManualReview);
            writer.Property("csharpUsageCount");
            writer.WriteNumber(summary.CSharpUsageCount);
            writer.Property("reviewInfoCount");
            writer.WriteNumber(summary.ReviewInfoCount);
            writer.Property("reviewWarningCount");
            writer.WriteNumber(summary.ReviewWarningCount);
            writer.Property("reviewActionRequiredCount");
            writer.WriteNumber(summary.ReviewActionRequiredCount);
            writer.EndObject();
        }

        private static void WriteLocale(JsonTextWriter writer, PlannedLocaleAction locale)
        {
            writer.StartObject();
            writer.Property("sourceName");
            writer.WriteString(locale.SourceName ?? string.Empty);
            writer.Property("sourceCode");
            writer.WriteString(locale.SourceCode ?? string.Empty);
            writer.Property("resolvedLocaleCode");
            writer.WriteString(locale.ResolvedLocaleCode ?? string.Empty);
            writer.Property("isDisabled");
            writer.WriteBool(locale.IsDisabled);
            writer.Property("action");
            writer.WriteString(locale.Action.ToString());
            writer.Property("assetPath");
            writer.WriteString(locale.AssetPath ?? string.Empty);
            writer.EndObject();
        }

        private static void WriteTable(JsonTextWriter writer, PlannedTableAction table)
        {
            writer.StartObject();
            writer.Property("tableName");
            writer.WriteString(table.TableName ?? string.Empty);
            writer.Property("action");
            writer.WriteString(table.Action.ToString());
            writer.Property("assetPath");
            writer.WriteString(table.AssetPath ?? string.Empty);
            writer.EndObject();
        }

        private static void WriteEntry(JsonTextWriter writer, PlannedEntryAction entry)
        {
            writer.StartObject();
            writer.Property("tableName");
            writer.WriteString(entry.TableName ?? string.Empty);
            writer.Property("entryKey");
            writer.WriteString(entry.EntryKey ?? string.Empty);
            writer.Property("localeCode");
            writer.WriteString(entry.LocaleCode ?? string.Empty);
            writer.Property("originalValue");
            writer.WriteString(entry.OriginalValue ?? string.Empty);
            writer.Property("convertedValue");
            writer.WriteString(entry.ConvertedValue ?? string.Empty);
            writer.Property("isSmart");
            writer.WriteBool(entry.IsSmart);
            writer.Property("description");
            writer.WriteString(entry.Description ?? string.Empty);
            writer.Property("action");
            writer.WriteString(entry.Action.ToString());
            writer.Property("termType");
            writer.WriteString(entry.TermType.ToString());
            writer.EndObject();
        }

        private static void WriteComponent(JsonTextWriter writer, PlannedComponentAction component)
        {
            writer.StartObject();
            writer.Property("assetPath");
            writer.WriteString(component.AssetPath ?? string.Empty);
            writer.Property("assetKind");
            writer.WriteString(component.AssetKind ?? string.Empty);
            writer.Property("hierarchyPath");
            writer.WriteString(component.HierarchyPath ?? string.Empty);
            writer.Property("componentFileId");
            writer.WriteNumber(component.ComponentFileId);
            writer.Property("targetComponentFileId");
            writer.WriteNumber(component.TargetComponentFileId);
            writer.Property("primaryTerm");
            writer.WriteString(component.PrimaryTerm ?? string.Empty);
            writer.Property("secondaryTerm");
            writer.WriteString(component.SecondaryTerm ?? string.Empty);
            writer.Property("targetTableName");
            writer.WriteString(component.TargetTableName ?? string.Empty);
            writer.Property("targetEntryKey");
            writer.WriteString(component.TargetEntryKey ?? string.Empty);
            writer.Property("targetComponentType");
            writer.WriteString(component.TargetComponentType.ToString());
            writer.Property("targetLocalizerType");
            writer.WriteString(component.TargetLocalizerType.ToString());
            writer.Property("hasCallback");
            writer.WriteBool(component.HasCallback);
            writer.Property("scanSource");
            writer.WriteString(component.ScanSource.ToString());
            writer.Property("action");
            writer.WriteString(component.Action.ToString());
            writer.Property("hasExistingLocalizer");
            writer.WriteBool(component.HasExistingLocalizer);
            writer.Property("existingLocalizerTable");
            writer.WriteString(component.ExistingLocalizerTable ?? string.Empty);
            writer.Property("existingLocalizerKey");
            writer.WriteString(component.ExistingLocalizerKey ?? string.Empty);
            writer.Property("existingListenerCount");
            writer.WriteNumber(component.ExistingListenerCount);
            writer.Property("notes");
            writer.WriteString(component.Notes ?? string.Empty);
            writer.EndObject();
        }

        private static void WriteUsage(JsonTextWriter writer, PlannedCSharpUsage usage)
        {
            writer.StartObject();
            writer.Property("assetPath");
            writer.WriteString(usage.AssetPath ?? string.Empty);
            writer.Property("lineNumber");
            writer.WriteNumber(usage.LineNumber);
            writer.Property("symbol");
            writer.WriteString(usage.Symbol ?? string.Empty);
            writer.Property("lineSnippet");
            writer.WriteString(usage.LineSnippet ?? string.Empty);
            writer.Property("suggestion");
            writer.WriteString(usage.Suggestion ?? string.Empty);
            writer.EndObject();
        }

        private static void WriteReviewItem(JsonTextWriter writer, ManualReviewItem item)
        {
            writer.StartObject();
            writer.Property("category");
            writer.WriteString(item.Category.ToString());
            writer.Property("severity");
            writer.WriteString(item.Severity.ToString());
            writer.Property("sourcePath");
            writer.WriteString(item.SourcePath ?? string.Empty);
            writer.Property("objectPath");
            writer.WriteString(item.ObjectPath ?? string.Empty);
            writer.Property("termKey");
            writer.WriteString(item.TermKey ?? string.Empty);
            writer.Property("localeCode");
            writer.WriteString(item.LocaleCode ?? string.Empty);
            writer.Property("originalValue");
            writer.WriteString(item.OriginalValue ?? string.Empty);
            writer.Property("suggestedAction");
            writer.WriteString(item.SuggestedAction ?? string.Empty);
            writer.Property("details");
            writer.WriteString(item.Details ?? string.Empty);
            writer.EndObject();
        }

        private static void WriteResult(JsonTextWriter writer, MigrationPlan plan, MigrationResult result)
        {
            writer.StartObject();
            writer.Property("status");
            writer.WriteString(GetRunStatusLabel(plan, result, false));
            writer.Property("dryRun");
            writer.WriteBool(result.DryRun);
            writer.Property("succeeded");
            writer.WriteBool(result.Succeeded);
            writer.Property("createdLocaleAssets");
            WriteStringArray(writer, result.CreatedLocaleAssets);
            writer.Property("createdTableAssets");
            WriteStringArray(writer, result.CreatedTableAssets);
            writer.Property("mutatedAssetPaths");
            WriteStringArray(writer, result.MutatedAssetPaths);
            writer.Property("modifiedEntries");
            writer.WriteNumber(result.ModifiedEntries);
            writer.Property("modifiedComponents");
            writer.WriteNumber(result.ModifiedComponents);
            writer.Property("jsonReportPath");
            writer.WriteString(result.JsonReportPath ?? string.Empty);
            writer.Property("markdownReportPath");
            writer.WriteString(result.MarkdownReportPath ?? string.Empty);
            writer.Property("errors");
            WriteStringArray(writer, result.Errors);
            writer.EndObject();
        }

        private static string GetRunStatusLabel(MigrationPlan plan, MigrationResult result, bool markdown)
        {
            if (result == null || !result.Succeeded)
            {
                return "Failed";
            }

            if (result.DryRun)
            {
                return markdown ? "Dry-run" : "DryRun";
            }

            MigrationPlanSummary summary = plan != null && plan.Summary != null
                ? plan.Summary
                : new MigrationPlanSummary();

            bool hasActionRequired = summary.ReviewActionRequiredCount > 0 ||
                                     ContainsActionRequiredReview(plan);
            bool hasHeldWork = summary.EntriesSkipManualReview > 0 ||
                               summary.EntriesSkipUnsupportedType > 0 ||
                               summary.ComponentsSkipManualReview > 0;

            if (hasActionRequired || hasHeldWork)
            {
                return markdown ? "Applied with manual review" : "AppliedWithManualReview";
            }

            return "Succeeded";
        }

        private static bool ContainsActionRequiredReview(MigrationPlan plan)
        {
            if (plan == null || plan.ManualReviewItems == null)
            {
                return false;
            }

            for (int i = 0; i < plan.ManualReviewItems.Count; i++)
            {
                ManualReviewItem item = plan.ManualReviewItems[i];
                if (item != null && item.Severity == ManualReviewSeverity.ActionRequired)
                {
                    return true;
                }
            }

            return false;
        }

        private static void WriteStringArray(JsonTextWriter writer, IList<string> values)
        {
            writer.StartArray();
            if (values != null)
            {
                for (int i = 0; i < values.Count; i++)
                {
                    writer.WriteString(values[i] ?? string.Empty);
                }
            }

            writer.EndArray();
        }

        private static string DescribeEntryAction(EntryActionKind action)
        {
            return action == EntryActionKind.SkipManualReview
                ? "Skipped · plural review required"
                : action.ToString();
        }

        private static void AppendSummaryRow(StringBuilder builder, string label, int value)
        {
            builder.Append("| ")
                .Append(label)
                .Append(" | ")
                .Append(value.ToString(CultureInfo.InvariantCulture))
                .Append(" |\n");
        }

        private static string EscapeCell(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value
                .Replace("\r\n", "<br>")
                .Replace("\r", "<br>")
                .Replace("\n", "<br>")
                .Replace("|", "\\|");
        }

        private sealed class JsonTextWriter
        {
            private readonly StringBuilder _builder = new StringBuilder();

            private readonly Stack<bool> _firstInContainer = new Stack<bool>();

            private int _depth;

            private bool _pendingProperty;

            public void StartObject()
            {
                StartContainer('{');
            }

            public void EndObject()
            {
                EndContainer('}');
            }

            public void StartArray()
            {
                StartContainer('[');
            }

            public void EndArray()
            {
                EndContainer(']');
            }

            public void Property(string name)
            {
                WriteSeparator();
                AppendQuoted(name ?? string.Empty);
                _builder.Append(": ");
                _pendingProperty = true;
            }

            public void WriteString(string value)
            {
                WriteSeparator();
                AppendQuoted(value ?? string.Empty);
            }

            public void WriteNumber(long value)
            {
                WriteSeparator();
                _builder.Append(value.ToString(CultureInfo.InvariantCulture));
            }

            public void WriteBool(bool value)
            {
                WriteSeparator();
                _builder.Append(value ? "true" : "false");
            }

            public override string ToString()
            {
                return _builder.ToString();
            }

            private void StartContainer(char open)
            {
                WriteSeparator();
                _builder.Append(open);
                _depth++;
                _firstInContainer.Push(true);
            }

            private void EndContainer(char close)
            {
                _depth--;
                bool wasEmpty = _firstInContainer.Pop();
                if (!wasEmpty)
                {
                    _builder.Append('\n');
                    AppendIndent();
                }

                _builder.Append(close);
            }

            private void WriteSeparator()
            {
                if (_pendingProperty)
                {
                    _pendingProperty = false;
                    return;
                }

                if (_firstInContainer.Count == 0)
                {
                    return;
                }

                bool isFirst = _firstInContainer.Pop();
                _firstInContainer.Push(false);
                if (isFirst)
                {
                    _builder.Append('\n');
                }
                else
                {
                    _builder.Append(",\n");
                }

                AppendIndent();
            }

            private void AppendIndent()
            {
                for (int i = 0; i < _depth; i++)
                {
                    _builder.Append("  ");
                }
            }

            private void AppendQuoted(string value)
            {
                _builder.Append('"');
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    switch (c)
                    {
                        case '"':
                            _builder.Append("\\\"");
                            break;
                        case '\\':
                            _builder.Append("\\\\");
                            break;
                        case '\b':
                            _builder.Append("\\b");
                            break;
                        case '\f':
                            _builder.Append("\\f");
                            break;
                        case '\n':
                            _builder.Append("\\n");
                            break;
                        case '\r':
                            _builder.Append("\\r");
                            break;
                        case '\t':
                            _builder.Append("\\t");
                            break;
                        default:
                            if (c < ' ')
                            {
                                _builder.Append("\\u");
                                _builder.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            }
                            else
                            {
                                _builder.Append(c);
                            }

                            break;
                    }
                }

                _builder.Append('"');
            }
        }
    }
}
