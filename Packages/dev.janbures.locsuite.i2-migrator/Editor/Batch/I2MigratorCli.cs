using System;
using System.Collections.Generic;
using LocSuite.I2Migrator.Editor.Execution;
using LocSuite.I2Migrator.Editor.Model;
using UnityEditor;
using UnityEngine;

namespace LocSuite.I2Migrator.Editor.Batch
{
    /// <summary>
    /// Headless batchmode entry point for the I2 Localization migrator. Invoked through
    /// <c>-executeMethod LocSuite.I2Migrator.Editor.Batch.I2MigratorCli.RunFromCommandLine</c>.
    /// Always previews with a dry run first; only <c>--mode execute</c> writes assets.
    /// </summary>
    public static class I2MigratorCli
    {
        private const string LogPrefix = "[LocSuite.I2Migrator]";

        private const string Usage =
            "Usage: Unity.exe -batchmode -projectPath <project> " +
            "-executeMethod LocSuite.I2Migrator.Editor.Batch.I2MigratorCli.RunFromCommandLine " +
            "--source <path> [--source <path> ...] [--mode dry-run|execute] [options]";

        /// <summary>
        /// Unity <c>-executeMethod</c> entry point. Exits the Editor with the CLI exit
        /// code only in batchmode; interactive runs just return.
        /// </summary>
        public static void RunFromCommandLine()
        {
            int exitCode = Run(
                Environment.GetCommandLineArgs(),
                message => Debug.Log(message),
                message => Debug.LogError(message));

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(exitCode);
            }
        }

        /// <summary>
        /// Parses arguments, runs a dry run, and optionally executes the reviewed plan.
        /// Returns 0 on success, 1 on failure, and 2 when <c>--fail-on-review</c> is set
        /// and the plan still contains action-required review items.
        /// </summary>
        internal static int Run(string[] args, Action<string> log, Action<string> logError)
        {
            if (log == null)
            {
                log = delegate(string message) { };
            }

            if (logError == null)
            {
                logError = delegate(string message) { };
            }

            CliArguments parsed;
            string parseError;
            if (!CliArguments.TryParse(args, out parsed, out parseError))
            {
                logError(LogPrefix + " " + parseError);
                logError(Usage);
                return 1;
            }

            MigrationResult dryRun = MigrationEngine.RunDryRun(
                parsed.Sources,
                parsed.Options,
                parsed.ExplicitAssetPaths,
                parsed.ExplicitScriptPaths);

            if (!dryRun.Succeeded || HasErrors(dryRun) || dryRun.Plan == null)
            {
                LogErrors(dryRun, logError);
                if (!HasErrors(dryRun))
                {
                    logError(LogPrefix + " Dry run failed without an error message.");
                }

                return 1;
            }

            log(LogPrefix + " DryRun: " + Summarize(dryRun.Plan) +
                " reportDir=" + (parsed.Options.ReportOutputDirectory ?? string.Empty));
            LogReviewItems(dryRun.Plan.ManualReviewItems, log);

            if (!string.IsNullOrEmpty(parsed.Options.ReportOutputDirectory))
            {
                try
                {
                    ReportExporter.WriteReports(parsed.Options.ReportOutputDirectory, dryRun.Plan, dryRun);
                }
                catch (Exception ex)
                {
                    logError(LogPrefix + " Failed to write migration reports: " + ex.Message);
                    return 1;
                }
            }

            bool hasActionRequired = HasActionRequiredReview(dryRun);
            if (!parsed.Execute)
            {
                return parsed.FailOnReview && hasActionRequired ? 2 : 0;
            }

            if (parsed.FailOnReview && hasActionRequired)
            {
                log(LogPrefix + " Execute aborted before writing assets because --fail-on-review found action-required manual review items.");
                return 2;
            }

            MigrationResult result = MigrationEngine.Execute(
                parsed.Sources,
                parsed.Options,
                dryRun.Plan,
                parsed.ExplicitAssetPaths,
                parsed.ExplicitScriptPaths);

            if (!result.Succeeded || HasErrors(result))
            {
                LogErrors(result, logError);
                return 1;
            }

            log(LogPrefix + " Execute: " + Summarize(result.Plan ?? dryRun.Plan) +
                " modifiedEntries=" + result.ModifiedEntries +
                " modifiedComponents=" + result.ModifiedComponents +
                " jsonReport=" + (result.JsonReportPath ?? string.Empty) +
                " markdownReport=" + (result.MarkdownReportPath ?? string.Empty));

            return parsed.FailOnReview && HasActionRequiredReview(result) ? 2 : 0;
        }

        private static bool HasErrors(MigrationResult result)
        {
            return result != null && result.Errors != null && result.Errors.Count > 0;
        }

        private static void LogErrors(MigrationResult result, Action<string> logError)
        {
            if (result == null || result.Errors == null)
            {
                return;
            }

            for (int i = 0; i < result.Errors.Count; i++)
            {
                logError(LogPrefix + " " + (result.Errors[i] ?? string.Empty));
            }
        }

        private static void LogReviewItems(IReadOnlyList<ManualReviewItem> items, Action<string> log)
        {
            if (items == null || log == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                ManualReviewItem item = items[i];
                if (item == null)
                {
                    continue;
                }

                string line = LogPrefix + " Review [" + item.Severity + "] " + item.Category;
                if (!string.IsNullOrEmpty(item.TermKey))
                {
                    line += " term=" + EscapeSingleLine(item.TermKey);
                }

                line += " locale=" + (string.IsNullOrEmpty(item.LocaleCode)
                    ? "none"
                    : EscapeSingleLine(item.LocaleCode));
                line += " original=\"" + EscapeSingleLine(item.OriginalValue) + "\"";
                if (!string.IsNullOrEmpty(item.Details))
                {
                    line += " details=" + EscapeSingleLine(item.Details);
                }

                if (!string.IsNullOrEmpty(item.SuggestedAction))
                {
                    line += ": " + item.SuggestedAction;
                }

                log(line);
            }
        }

        private static string EscapeSingleLine(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value
                .Replace("\r\n", "\\n")
                .Replace("\r", "\\n")
                .Replace("\n", "\\n");
        }

        private static bool HasActionRequiredReview(MigrationResult result)
        {
            if (result == null)
            {
                return false;
            }

            if (ContainsActionRequired(result.ManualReviewItems))
            {
                return true;
            }

            MigrationPlan plan = result.Plan;
            return plan != null &&
                   !ReferenceEquals(plan.ManualReviewItems, result.ManualReviewItems) &&
                   ContainsActionRequired(plan.ManualReviewItems);
        }

        private static bool ContainsActionRequired(IReadOnlyList<ManualReviewItem> items)
        {
            if (items == null)
            {
                return false;
            }

            for (int i = 0; i < items.Count; i++)
            {
                ManualReviewItem item = items[i];
                if (item != null && item.Severity == ManualReviewSeverity.ActionRequired)
                {
                    return true;
                }
            }

            return false;
        }

        private static string Summarize(MigrationPlan plan)
        {
            if (plan == null)
            {
                return "plan=none";
            }

            MigrationPlanSummary summary = plan.Summary ?? new MigrationPlanSummary();
            return "sources=" + (plan.Sources != null ? plan.Sources.Count : 0) +
                   " localesCreate=" + summary.LocalesCreate +
                   " localesReuse=" + summary.LocalesReuse +
                   " localesSkipDisabled=" + summary.LocalesSkipDisabled +
                   " localesUnmapped=" + summary.LocalesUnmapped +
                   " tablesCreate=" + summary.TablesCreate +
                   " tablesReuse=" + summary.TablesReuse +
                   " entriesAdd=" + summary.EntriesAdd +
                   " entriesUpdate=" + summary.EntriesUpdate +
                   " entriesSkipExisting=" + summary.EntriesSkipExisting +
                   " entriesUnchanged=" + summary.EntriesUnchanged +
                   " entriesSkipUnsupportedType=" + summary.EntriesSkipUnsupportedType +
                   " entriesSkipManualReview=" + summary.EntriesSkipManualReview +
                   " componentsMigrate=" + summary.ComponentsMigrate +
                   " componentsAlreadyMigrated=" + summary.ComponentsAlreadyMigrated +
                   " componentsSkipManualReview=" + summary.ComponentsSkipManualReview +
                   " cSharpUsages=" + summary.CSharpUsageCount +
                   " reviewInfo=" + summary.ReviewInfoCount +
                   " reviewWarnings=" + summary.ReviewWarningCount +
                   " reviewActionRequired=" + summary.ReviewActionRequiredCount;
        }
    }
}
