using System;
using System.Collections.Generic;
using LocSuite.I2Migrator.Editor.Model;

namespace LocSuite.I2Migrator.Editor.Batch
{
    /// <summary>
    /// Parsed command-line arguments for the headless I2 migration CLI. This type is
    /// intentionally free of UnityEngine/UnityEditor references so the argument parser
    /// can be unit tested outside the Editor.
    /// </summary>
    public sealed class CliArguments
    {
        private CliArguments()
        {
            Sources = new List<string>();
            ExplicitAssetPaths = new List<string>();
            ExplicitScriptPaths = new List<string>();
            Options = new MigrationOptions();
        }

        /// <summary>I2 source files in caller-provided order.</summary>
        public List<string> Sources { get; private set; }

        /// <summary>True when <c>--mode execute</c> was passed; false for dry-run.</summary>
        public bool Execute { get; private set; }

        /// <summary>True when <c>--fail-on-review</c> was passed.</summary>
        public bool FailOnReview { get; private set; }

        /// <summary>Explicit scene/prefab asset paths forwarded to the engine.</summary>
        public List<string> ExplicitAssetPaths { get; private set; }

        /// <summary>Explicit script paths forwarded to the engine.</summary>
        public List<string> ExplicitScriptPaths { get; private set; }

        /// <summary>Migration options built from the parsed flags.</summary>
        public MigrationOptions Options { get; private set; }

        /// <summary>
        /// Parses command-line arguments. Unity's own single-dash arguments and the
        /// executable token are skipped; every other token must be a known
        /// <c>--*</c> flag with a valid value.
        /// </summary>
        public static bool TryParse(IReadOnlyList<string> args, out CliArguments parsed, out string error)
        {
            parsed = null;
            error = null;

            if (args == null)
            {
                error = "No command-line arguments were supplied.";
                return false;
            }

            CliArguments result = new CliArguments();
            List<string> assetRoots = new List<string>();
            string outputDir = null;
            string reportDir = null;
            string defaultTable = null;
            string customRegex = null;
            TableSplitStrategy? splitStrategy = null;
            bool smartStrings = true;
            bool preserveExisting = true;
            bool execute = false;
            bool removeI2Components = false;
            bool includeDisabledLanguages = false;
            bool scanScenes = true;
            bool scanScripts = true;

            int index = 0;
            if (args.Count > 0 && !IsFlagToken(args[0]))
            {
                // argv[0]: the Unity executable path. Bare tokens are never valid
                // arguments, so a non-flag first token is always the executable.
                index = 1;
            }

            for (; index < args.Count; index++)
            {
                string token = args[index];
                if (string.IsNullOrEmpty(token))
                {
                    error = "Encountered an empty argument.";
                    return false;
                }

                if (token.StartsWith("--", StringComparison.Ordinal))
                {
                    if (IsBooleanFlag(token))
                    {
                        ApplyBooleanFlag(
                            token,
                            result,
                            ref smartStrings,
                            ref preserveExisting,
                            ref removeI2Components,
                            ref includeDisabledLanguages,
                            ref scanScenes,
                            ref scanScripts);
                        continue;
                    }

                    if (!IsValueFlag(token))
                    {
                        error = "Unknown argument '" + token + "'.";
                        return false;
                    }

                    if (index + 1 >= args.Count ||
                        IsFlagToken(args[index + 1]) ||
                        string.IsNullOrWhiteSpace(args[index + 1]))
                    {
                        error = "Missing or empty value for " + token + ".";
                        return false;
                    }

                    string value = args[++index];
                    string valueError;
                    if (!ApplyValueFlag(result, token, value, assetRoots, ref outputDir, ref reportDir,
                            ref defaultTable, ref customRegex, ref splitStrategy, ref execute, out valueError))
                    {
                        error = valueError;
                        return false;
                    }
                }
                else if (token.StartsWith("-", StringComparison.Ordinal))
                {
                    if (token == "-")
                    {
                        error = "Unexpected argument '-'.";
                        return false;
                    }

                    // Unity single-dash switch (for example -batchmode or -quit).
                    if (IsUnityValueFlag(token) &&
                        index + 1 < args.Count &&
                        !IsFlagToken(args[index + 1]))
                    {
                        // Unity flag that consumes the following value token
                        // (for example -projectPath <dir> or -logFile <path>).
                        index++;
                    }
                }
                else
                {
                    error = "Unexpected argument '" + token + "'.";
                    return false;
                }
            }

            if (result.Sources.Count == 0)
            {
                error = "At least one --source <path> is required.";
                return false;
            }

            if (outputDir != null)
            {
                result.Options.OutputDirectory = outputDir;
            }

            if (reportDir != null)
            {
                result.Options.ReportOutputDirectory = reportDir;
            }

            if (splitStrategy.HasValue)
            {
                result.Options.SplitStrategy = splitStrategy.Value;
            }

            if (defaultTable != null)
            {
                result.Options.DefaultTableName = defaultTable;
            }

            if (customRegex != null)
            {
                result.Options.CustomTableRegex = customRegex;
            }

            result.Options.ConvertParametersToSmartStrings = smartStrings;
            result.Options.PreserveExistingEntriesOnRerun = preserveExisting;
            result.Options.RemoveI2ComponentsAfterMigration = removeI2Components;
            result.Options.IncludeDisabledLanguages = includeDisabledLanguages;
            result.Options.ScanScenesAndPrefabs = scanScenes;
            result.Options.ScanCSharpScripts = scanScripts;

            if (assetRoots.Count > 0)
            {
                result.Options.AssetSearchRoots = assetRoots;
            }

            result.Execute = execute;
            parsed = result;
            return true;
        }

        private static bool IsFlagToken(string token)
        {
            return token != null && token.StartsWith("-", StringComparison.Ordinal);
        }

        private static void ApplyBooleanFlag(
            string flag,
            CliArguments result,
            ref bool smartStrings,
            ref bool preserveExisting,
            ref bool removeI2Components,
            ref bool includeDisabledLanguages,
            ref bool scanScenes,
            ref bool scanScripts)
        {
            switch (flag.ToLowerInvariant())
            {
                case "--smart-strings":
                    smartStrings = true;
                    break;
                case "--no-smart-strings":
                    smartStrings = false;
                    break;
                case "--preserve-existing":
                    preserveExisting = true;
                    break;
                case "--overwrite-existing":
                    preserveExisting = false;
                    break;
                case "--remove-i2-components":
                    removeI2Components = true;
                    break;
                case "--include-disabled-languages":
                    includeDisabledLanguages = true;
                    break;
                case "--scan-scenes":
                    scanScenes = true;
                    break;
                case "--no-scan-scenes":
                    scanScenes = false;
                    break;
                case "--scan-scripts":
                    scanScripts = true;
                    break;
                case "--no-scan-scripts":
                    scanScripts = false;
                    break;
                case "--fail-on-review":
                    result.FailOnReview = true;
                    break;
            }
        }

        private static bool ApplyValueFlag(
            CliArguments result,
            string flag,
            string value,
            List<string> assetRoots,
            ref string outputDir,
            ref string reportDir,
            ref string defaultTable,
            ref string customRegex,
            ref TableSplitStrategy? splitStrategy,
            ref bool execute,
            out string error)
        {
            error = null;
            switch (flag.ToLowerInvariant())
            {
                case "--source":
                    result.Sources.Add(value);
                    return true;
                case "--mode":
                    if (string.Equals(value, "dry-run", StringComparison.OrdinalIgnoreCase))
                    {
                        execute = false;
                        return true;
                    }

                    if (string.Equals(value, "execute", StringComparison.OrdinalIgnoreCase))
                    {
                        execute = true;
                        return true;
                    }

                    error = "Invalid --mode '" + value + "'. Expected 'dry-run' or 'execute'.";
                    return false;
                case "--output-dir":
                    outputDir = value;
                    return true;
                case "--report-dir":
                    reportDir = value;
                    return true;
                case "--split":
                    if (string.Equals(value, "single", StringComparison.OrdinalIgnoreCase))
                    {
                        splitStrategy = TableSplitStrategy.SingleTable;
                        return true;
                    }

                    if (string.Equals(value, "prefix", StringComparison.OrdinalIgnoreCase))
                    {
                        splitStrategy = TableSplitStrategy.TopLevelPrefix;
                        return true;
                    }

                    if (string.Equals(value, "regex", StringComparison.OrdinalIgnoreCase))
                    {
                        splitStrategy = TableSplitStrategy.CustomRegex;
                        return true;
                    }

                    error = "Invalid --split '" + value + "'. Expected 'single', 'prefix', or 'regex'.";
                    return false;
                case "--default-table":
                    defaultTable = value;
                    return true;
                case "--custom-regex":
                    customRegex = value;
                    return true;
                case "--locale-map":
                    int separator = value.IndexOf('=');
                    string mapKey = separator > 0 ? value.Substring(0, separator).Trim() : string.Empty;
                    string mapValue = separator > 0 ? value.Substring(separator + 1).Trim() : string.Empty;
                    if (mapKey.Length == 0 || mapValue.Length == 0)
                    {
                        error = "Invalid --locale-map '" + value + "'. Expected --locale-map <i2-code>=<unity-code>.";
                        return false;
                    }

                    result.Options.LocaleCodeOverrides[mapKey] = mapValue;
                    return true;
                case "--asset-root":
                    assetRoots.Add(value);
                    return true;
                case "--explicit-asset":
                    result.ExplicitAssetPaths.Add(value);
                    return true;
                case "--explicit-script":
                    result.ExplicitScriptPaths.Add(value);
                    return true;
                default:
                    error = "Unknown argument '" + flag + "'.";
                    return false;
            }
        }

        private static bool IsValueFlag(string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            switch (token.ToLowerInvariant())
            {
                case "--source":
                case "--mode":
                case "--output-dir":
                case "--report-dir":
                case "--split":
                case "--default-table":
                case "--custom-regex":
                case "--locale-map":
                case "--asset-root":
                case "--explicit-asset":
                case "--explicit-script":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsBooleanFlag(string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            switch (token.ToLowerInvariant())
            {
                case "--smart-strings":
                case "--no-smart-strings":
                case "--preserve-existing":
                case "--overwrite-existing":
                case "--remove-i2-components":
                case "--include-disabled-languages":
                case "--scan-scenes":
                case "--no-scan-scenes":
                case "--scan-scripts":
                case "--no-scan-scripts":
                case "--fail-on-review":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsUnityValueFlag(string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            switch (token.ToLowerInvariant())
            {
                case "-projectpath":
                case "-executemethod":
                case "-logfile":
                case "-stacktracelogtype":
                case "-testresults":
                case "-testfilter":
                case "-testplatform":
                case "-buildtarget":
                case "-username":
                case "-password":
                case "-serial":
                case "-licensingipc":
                case "-hubipc":
                case "-cloudenvironment":
                case "-accesstoken":
                case "-hubsessionid":
                case "-parenthwnd":
                case "-overridemonosearchpath":
                case "-job-worker-count":
                case "-cacheserveripaddress":
                case "-gc-max-time-slice":
                case "-profiler-log-file":
                case "-releasecode":
                    return true;
                default:
                    return false;
            }
        }
    }
}
