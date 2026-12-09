using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.Parsing;

namespace LocSuite.I2Migrator.Editor.Execution
{
    /// <summary>
    /// Turns an <see cref="I2SourceModel"/> plus scanner findings into a deterministic
    /// <see cref="MigrationPlan"/>. Nothing in this class touches Unity APIs, so the whole
    /// planning stage runs under pure .NET tests.
    /// </summary>
    public static class MigrationPlanner
    {
        private const string DefaultTableFallback = "Localization";

        private static readonly TimeSpan CustomRegexTimeout = TimeSpan.FromMilliseconds(250);

        private static readonly Dictionary<string, string> CommonLanguageNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "English", "en" },
                { "Czech", "cs" },
                { "German", "de" },
                { "French", "fr" },
                { "Spanish", "es" },
                { "Italian", "it" },
                { "Portuguese", "pt" },
                { "Portuguese (Brazil)", "pt-BR" },
                { "Japanese", "ja" },
                { "Korean", "ko" },
                { "Chinese (Simplified)", "zh-CN" },
                { "Chinese (Traditional)", "zh-TW" },
                { "Russian", "ru" },
                { "Polish", "pl" },
                { "Dutch", "nl" },
                { "Turkish", "tr" },
                { "Arabic", "ar" },
                { "Ukrainian", "uk" }
            };

        /// <summary>
        /// Splits one I2 term key into a Unity table name and entry key using the configured
        /// strategy. When a custom regex cannot be used, the method falls back to
        /// <see cref="MigrationOptions.DefaultTableName"/> and reports a warning in
        /// <paramref name="warnings"/>.
        /// </summary>
        public static void ResolveTableAndKey(
            string termKey,
            MigrationOptions options,
            out string tableName,
            out string entryKey,
            List<ManualReviewItem> warnings = null)
        {
            MigrationOptions effectiveOptions = options ?? new MigrationOptions();
            string key = termKey ?? string.Empty;
            string defaultTable = string.IsNullOrEmpty(effectiveOptions.DefaultTableName)
                ? DefaultTableFallback
                : effectiveOptions.DefaultTableName;

            switch (effectiveOptions.SplitStrategy)
            {
                case TableSplitStrategy.SingleTable:
                    tableName = defaultTable;
                    entryKey = key;
                    return;

                case TableSplitStrategy.TopLevelPrefix:
                    int slash = key.IndexOf('/');
                    if (slash > 0 && slash < key.Length - 1)
                    {
                        string prefix = key.Substring(0, slash).Trim();
                        string remainder = key.Substring(slash + 1).Trim();
                        if (prefix.Length > 0 && remainder.Length > 0)
                        {
                            tableName = prefix;
                            entryKey = remainder;
                            return;
                        }
                    }

                    tableName = defaultTable;
                    entryKey = key;
                    return;

                case TableSplitStrategy.CustomRegex:
                    ResolveWithCustomRegex(key, defaultTable, effectiveOptions, warnings, out tableName, out entryKey);
                    return;

                default:
                    tableName = defaultTable;
                    entryKey = key;
                    return;
            }
        }

        private static void ResolveWithCustomRegex(
            string key,
            string defaultTable,
            MigrationOptions options,
            List<ManualReviewItem> warnings,
            out string tableName,
            out string entryKey)
        {
            string pattern = options.CustomTableRegex;
            if (string.IsNullOrEmpty(pattern))
            {
                tableName = defaultTable;
                entryKey = key;
                return;
            }

            Match match;
            try
            {
                Regex regex = new Regex(pattern, RegexOptions.CultureInvariant, CustomRegexTimeout);
                match = regex.Match(key);
            }
            catch (ArgumentException ex)
            {
                AddConfigurationWarning(
                    options,
                    warnings,
                    "The custom table regex is not valid and was ignored: " + ex.Message);
                tableName = defaultTable;
                entryKey = key;
                return;
            }
            catch (RegexMatchTimeoutException)
            {
                AddConfigurationWarning(
                    options,
                    warnings,
                    "The custom table regex took longer than " +
                    CustomRegexTimeout.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) +
                    " ms and was ignored.");
                tableName = defaultTable;
                entryKey = key;
                return;
            }

            if (match.Success && match.Groups.Count > 2 && match.Groups[1].Success && match.Groups[2].Success)
            {
                string capturedTable = match.Groups[1].Value.Trim();
                string capturedKey = match.Groups[2].Value.Trim();
                if (capturedTable.Length > 0 && capturedKey.Length > 0)
                {
                    tableName = capturedTable;
                    entryKey = capturedKey;
                    return;
                }
            }

            tableName = defaultTable;
            entryKey = key;
        }

        private static void AddConfigurationWarning(
            MigrationOptions options,
            List<ManualReviewItem> warnings,
            string details)
        {
            if (warnings == null)
            {
                return;
            }

            warnings.Add(new ManualReviewItem(
                ManualReviewCategory.InvalidConfiguration,
                ManualReviewSeverity.Warning,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                options.CustomTableRegex ?? string.Empty,
                "Fix the custom table regex, or switch to SingleTable or TopLevelPrefix.",
                details));
        }

        /// <summary>
        /// Builds a complete, deterministic migration plan. Every optional input may be
        /// <c>null</c>; missing scanner output simply produces a plan without components or
        /// C# usages.
        /// </summary>
        public static MigrationPlan BuildPlan(
            I2SourceModel model,
            MigrationOptions options,
            IExistingLocalizationSnapshot snapshot = null,
            IReadOnlyList<PlannedComponentAction> scannedComponents = null,
            IReadOnlyList<PlannedCSharpUsage> csharpUsages = null,
            IReadOnlyList<ManualReviewItem> upstreamReviewItems = null)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            MigrationOptions effectiveOptions = options ?? new MigrationOptions();
            IExistingLocalizationSnapshot effectiveSnapshot = snapshot ?? new EmptyLocalizationSnapshot();

            MigrationPlan plan = new MigrationPlan
            {
                OptionsSnapshot = effectiveOptions.Clone()
            };

            string sourceId = string.IsNullOrEmpty(model.SourcePath) ? model.SourceName : model.SourcePath;
            if (!string.IsNullOrEmpty(sourceId))
            {
                plan.Sources.Add(sourceId);
            }

            PlannedLocaleAction[] localeByIndex = BuildLocales(
                model,
                effectiveOptions,
                effectiveSnapshot,
                plan.Locales,
                plan.ManualReviewItems);

            BuildEntriesAndTables(
                model,
                effectiveOptions,
                effectiveSnapshot,
                localeByIndex,
                plan);

            BuildComponents(effectiveOptions, scannedComponents, plan);
            BuildCSharpUsages(csharpUsages, plan);
            AppendUpstreamReviewItems(upstreamReviewItems, plan);

            NormalizeReviewItems(plan.ManualReviewItems);
            plan.Summary = ComputeSummary(plan);
            return plan;
        }

        private static PlannedLocaleAction[] BuildLocales(
            I2SourceModel model,
            MigrationOptions options,
            IExistingLocalizationSnapshot snapshot,
            List<PlannedLocaleAction> locales,
            List<ManualReviewItem> reviews)
        {
            int count = model.Languages != null ? model.Languages.Count : 0;
            PlannedLocaleAction[] localeByIndex = new PlannedLocaleAction[count];
            Dictionary<string, string> resolvedByCode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < count; i++)
            {
                I2LanguageEntry language = model.Languages[i] ?? new I2LanguageEntry();
                string resolvedCode = ResolveLocaleCode(language, options);

                PlannedLocaleAction action = new PlannedLocaleAction
                {
                    SourceName = language.Name ?? string.Empty,
                    SourceCode = language.Code ?? string.Empty,
                    ResolvedLocaleCode = resolvedCode,
                    IsDisabled = language.IsDisabled
                };

                if (language.IsDisabled && !options.IncludeDisabledLanguages)
                {
                    action.Action = LocaleActionKind.SkipDisabled;
                }
                else if (resolvedCode.Length == 0)
                {
                    action.Action = LocaleActionKind.Unmapped;
                    reviews.Add(new ManualReviewItem(
                        ManualReviewCategory.UnmappedLanguageCode,
                        ManualReviewSeverity.ActionRequired,
                        model.SourcePath ?? string.Empty,
                        string.Empty,
                        string.Empty,
                        string.Empty,
                        DescribeLanguage(language),
                        "Add a Unity locale code for this language, or map it through LocaleCodeOverrides.",
                        "The I2 language has no code and its name is not one of the built-in common " +
                        "language names, so the migrator cannot pick a Unity locale for it."));
                }
                else
                {
                    action.Action = snapshot.HasLocale(resolvedCode)
                        ? LocaleActionKind.Reuse
                        : LocaleActionKind.Create;
                }

                localeByIndex[i] = action;
                locales.Add(action);

                if (action.Action == LocaleActionKind.Create || action.Action == LocaleActionKind.Reuse)
                {
                    string firstSource;
                    if (resolvedByCode.TryGetValue(resolvedCode, out firstSource))
                    {
                        reviews.Add(new ManualReviewItem(
                            ManualReviewCategory.UnmappedLanguageCode,
                            ManualReviewSeverity.Warning,
                            model.SourcePath ?? string.Empty,
                            string.Empty,
                            string.Empty,
                            resolvedCode,
                            DescribeLanguage(language),
                            "Keep one I2 language per Unity locale code, or override one of them to a distinct code.",
                            "I2 languages '" + firstSource + "' and '" + DescribeLanguage(language) +
                            "' both resolve to locale '" + resolvedCode + "'. Only one locale asset can exist."));
                    }
                    else
                    {
                        resolvedByCode[resolvedCode] = DescribeLanguage(language);
                    }
                }
            }

            locales.Sort(CompareLocales);
            return localeByIndex;
        }

        private static string ResolveLocaleCode(I2LanguageEntry language, MigrationOptions options)
        {
            string code = (language.Code ?? string.Empty).Trim();
            if (code.Length > 0)
            {
                return ApplyOverride(code, options);
            }

            string name = (language.Name ?? string.Empty).Trim();
            string mapped;
            if (name.Length > 0 && CommonLanguageNames.TryGetValue(name, out mapped))
            {
                return ApplyOverride(mapped, options);
            }

            return string.Empty;
        }

        private static string ApplyOverride(string code, MigrationOptions options)
        {
            string overridden;
            if (options.LocaleCodeOverrides != null &&
                options.LocaleCodeOverrides.TryGetValue(code, out overridden) &&
                !string.IsNullOrEmpty(overridden))
            {
                return overridden.Trim();
            }

            return code;
        }

        private static void BuildEntriesAndTables(
            I2SourceModel model,
            MigrationOptions options,
            IExistingLocalizationSnapshot snapshot,
            PlannedLocaleAction[] localeByIndex,
            MigrationPlan plan)
        {
            SortedDictionary<string, PlannedTableAction> tables =
                new SortedDictionary<string, PlannedTableAction>(StringComparer.Ordinal);

            List<I2TermEntry> terms = model.Terms ?? new List<I2TermEntry>();
            List<ManualReviewItem> warnings = new List<ManualReviewItem>();

            for (int termIndex = 0; termIndex < terms.Count; termIndex++)
            {
                I2TermEntry term = terms[termIndex];
                if (term == null)
                {
                    continue;
                }

                string tableName;
                string entryKey;
                ResolveTableAndKey(term.Term, options, out tableName, out entryKey, warnings);

                bool termIsText = term.TermType == I2TermType.Text;
                bool plannedAny = false;

                for (int languageIndex = 0; languageIndex < localeByIndex.Length; languageIndex++)
                {
                    PlannedLocaleAction locale = localeByIndex[languageIndex];
                    if (locale == null ||
                        locale.Action == LocaleActionKind.SkipDisabled ||
                        locale.Action == LocaleActionKind.Unmapped)
                    {
                        continue;
                    }

                    string rawValue = term.GetTranslation(languageIndex) ?? string.Empty;
                    PlannedEntryAction entry = new PlannedEntryAction
                    {
                        TableName = tableName,
                        EntryKey = entryKey,
                        LocaleCode = locale.ResolvedLocaleCode,
                        OriginalValue = rawValue,
                        Description = term.Description ?? string.Empty,
                        TermType = term.TermType
                    };

                    if (!termIsText)
                    {
                        entry.ConvertedValue = string.Empty;
                        entry.IsSmart = false;
                        entry.Action = EntryActionKind.SkipUnsupportedType;
                    }
                    else
                    {
                        ApplyTextConversion(model, term, options, locale, entry, plan.ManualReviewItems);
                        entry.Action = DecideEntryAction(snapshot, options, entry);
                    }

                    plan.Entries.Add(entry);
                    plannedAny = true;

                    PlannedTableAction table;
                    if (!tables.TryGetValue(tableName, out table))
                    {
                        table = new PlannedTableAction
                        {
                            TableName = tableName,
                            Action = snapshot.HasStringTableCollection(tableName)
                                ? TableActionKind.Reuse
                                : TableActionKind.Create
                        };

                        tables[tableName] = table;
                    }
                }

                if (!termIsText && plannedAny)
                {
                    plan.ManualReviewItems.Add(new ManualReviewItem(
                        ManualReviewCategory.UnsupportedTermType,
                        ManualReviewSeverity.ActionRequired,
                        model.SourcePath ?? string.Empty,
                        string.Empty,
                        term.Term ?? string.Empty,
                        string.Empty,
                        term.TermType.ToString(),
                        "Migrate this term by hand: Unity Localization stores non-text assets in separate asset tables.",
                        "Only text terms become string table entries automatically. This term has type '" +
                        term.TermType + "'."));
                }
            }

            plan.ManualReviewItems.AddRange(warnings);

            foreach (KeyValuePair<string, PlannedTableAction> pair in tables)
            {
                plan.Tables.Add(pair.Value);
            }

            plan.Entries.Sort(CompareEntries);
        }

        private static void ApplyTextConversion(
            I2SourceModel model,
            I2TermEntry term,
            MigrationOptions options,
            PlannedLocaleAction locale,
            PlannedEntryAction entry,
            List<ManualReviewItem> reviews)
        {
            if (!options.ConvertParametersToSmartStrings)
            {
                entry.ConvertedValue = entry.OriginalValue;
                entry.IsSmart = false;
                return;
            }

            ParameterConversionResult conversion = I2ParameterConverter.Convert(
                entry.OriginalValue,
                term.Term,
                locale.ResolvedLocaleCode,
                model.SourcePath,
                false);

            entry.ConvertedValue = conversion.ConvertedText ?? string.Empty;
            entry.IsSmart = conversion.IsSmart;

            if (conversion.ReviewItems != null)
            {
                reviews.AddRange(conversion.ReviewItems);
            }
        }

        private static EntryActionKind DecideEntryAction(
            IExistingLocalizationSnapshot snapshot,
            MigrationOptions options,
            PlannedEntryAction entry)
        {
            string existingValue;
            bool existingIsSmart;
            if (!snapshot.TryGetStringEntry(
                    entry.TableName,
                    entry.LocaleCode,
                    entry.EntryKey,
                    out existingValue,
                    out existingIsSmart))
            {
                return EntryActionKind.Add;
            }

            if (string.Equals(existingValue ?? string.Empty, entry.ConvertedValue ?? string.Empty, StringComparison.Ordinal) &&
                existingIsSmart == entry.IsSmart)
            {
                return EntryActionKind.Unchanged;
            }

            return options.PreserveExistingEntriesOnRerun
                ? EntryActionKind.SkipExisting
                : EntryActionKind.Update;
        }

        private static void BuildComponents(
            MigrationOptions options,
            IReadOnlyList<PlannedComponentAction> scannedComponents,
            MigrationPlan plan)
        {
            if (scannedComponents == null)
            {
                return;
            }

            List<ManualReviewItem> warnings = new List<ManualReviewItem>();
            for (int i = 0; i < scannedComponents.Count; i++)
            {
                PlannedComponentAction source = scannedComponents[i];
                if (source == null)
                {
                    continue;
                }

                PlannedComponentAction component = CloneComponent(source);
                if (string.IsNullOrEmpty(component.PrimaryTerm))
                {
                    component.Action = ComponentActionKind.SkipManualReview;
                    component.Notes = AppendNote(
                        component.Notes,
                        "The I2 Localize component has no primary term, so there is nothing to migrate.");
                    plan.Components.Add(component);
                    continue;
                }

                string tableName;
                string entryKey;
                ResolveTableAndKey(component.PrimaryTerm, options, out tableName, out entryKey, warnings);
                component.TargetTableName = tableName;
                component.TargetEntryKey = entryKey;

                if (component.TargetComponentType == TargetComponentKind.Unknown)
                {
                    component.Action = ComponentActionKind.SkipManualReview;
                    component.Notes = AppendNote(
                        component.Notes,
                        "No migratable target component was found on this GameObject.");
                    plan.Components.Add(component);
                    continue;
                }

                bool alreadyMigrated = component.HasExistingLocalizer &&
                                       string.Equals(component.ExistingLocalizerTable, tableName, StringComparison.Ordinal) &&
                                       string.Equals(component.ExistingLocalizerKey, entryKey, StringComparison.Ordinal) &&
                                       component.ExistingListenerCount > 0;

                if (alreadyMigrated)
                {
                    component.Action = ComponentActionKind.AlreadyMigrated;
                    component.Notes = AppendNote(
                        component.Notes,
                        "An existing localizer already points at '" + tableName + "/" + entryKey +
                        "' with " + component.ExistingListenerCount.ToString(CultureInfo.InvariantCulture) +
                        " listener(s).");
                }
                else
                {
                    component.Action = ComponentActionKind.Migrate;
                    if (component.HasExistingLocalizer)
                    {
                        component.Notes = AppendNote(
                            component.Notes,
                            "An existing localizer points at '" + component.ExistingLocalizerTable + "/" +
                            component.ExistingLocalizerKey + "' with " +
                            component.ExistingListenerCount.ToString(CultureInfo.InvariantCulture) +
                            " listener(s); it will be rewired to '" + tableName + "/" + entryKey + "'.");
                    }
                }

                plan.Components.Add(component);
            }

            plan.ManualReviewItems.AddRange(warnings);
            plan.Components.Sort(CompareComponents);
        }

        private static PlannedComponentAction CloneComponent(PlannedComponentAction source)
        {
            return new PlannedComponentAction
            {
                AssetPath = source.AssetPath ?? string.Empty,
                AssetKind = source.AssetKind ?? string.Empty,
                HierarchyPath = source.HierarchyPath ?? string.Empty,
                ComponentFileId = source.ComponentFileId,
                TargetComponentFileId = source.TargetComponentFileId,
                PrimaryTerm = source.PrimaryTerm ?? string.Empty,
                SecondaryTerm = source.SecondaryTerm ?? string.Empty,
                TargetTableName = source.TargetTableName ?? string.Empty,
                TargetEntryKey = source.TargetEntryKey ?? string.Empty,
                TargetComponentType = source.TargetComponentType,
                TargetLocalizerType = source.TargetLocalizerType,
                HasCallback = source.HasCallback,
                ScanSource = source.ScanSource,
                Action = source.Action,
                HasExistingLocalizer = source.HasExistingLocalizer,
                ExistingLocalizerTable = source.ExistingLocalizerTable ?? string.Empty,
                ExistingLocalizerKey = source.ExistingLocalizerKey ?? string.Empty,
                ExistingListenerCount = source.ExistingListenerCount,
                Notes = source.Notes ?? string.Empty
            };
        }

        private static void BuildCSharpUsages(
            IReadOnlyList<PlannedCSharpUsage> csharpUsages,
            MigrationPlan plan)
        {
            if (csharpUsages == null)
            {
                return;
            }

            for (int i = 0; i < csharpUsages.Count; i++)
            {
                PlannedCSharpUsage source = csharpUsages[i];
                if (source == null)
                {
                    continue;
                }

                PlannedCSharpUsage usage = new PlannedCSharpUsage
                {
                    AssetPath = source.AssetPath ?? string.Empty,
                    LineNumber = source.LineNumber,
                    Symbol = source.Symbol ?? string.Empty,
                    LineSnippet = source.LineSnippet ?? string.Empty,
                    Suggestion = source.Suggestion ?? string.Empty
                };

                plan.CSharpUsages.Add(usage);
                plan.ManualReviewItems.Add(new ManualReviewItem(
                    ManualReviewCategory.CSharpUsage,
                    ManualReviewSeverity.ActionRequired,
                    usage.AssetPath,
                    "Line " + usage.LineNumber.ToString(CultureInfo.InvariantCulture),
                    usage.Symbol,
                    string.Empty,
                    usage.LineSnippet,
                    usage.Suggestion,
                    "I2 API usage in code cannot be migrated automatically because the replacement type " +
                    "and call signature differ."));
            }

            plan.CSharpUsages.Sort(CompareUsages);
        }

        private static void AppendUpstreamReviewItems(
            IReadOnlyList<ManualReviewItem> upstreamReviewItems,
            MigrationPlan plan)
        {
            if (upstreamReviewItems == null)
            {
                return;
            }

            for (int i = 0; i < upstreamReviewItems.Count; i++)
            {
                ManualReviewItem source = upstreamReviewItems[i];
                if (source == null)
                {
                    continue;
                }

                plan.ManualReviewItems.Add(new ManualReviewItem(
                    source.Category,
                    source.Severity,
                    source.SourcePath,
                    source.ObjectPath,
                    source.TermKey,
                    source.LocaleCode,
                    source.OriginalValue,
                    source.SuggestedAction,
                    source.Details));
            }
        }

        private static void NormalizeReviewItems(List<ManualReviewItem> items)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            List<ManualReviewItem> unique = new List<ManualReviewItem>();
            for (int i = 0; i < items.Count; i++)
            {
                ManualReviewItem item = items[i];
                if (item == null)
                {
                    continue;
                }

                string key = string.Join(
                    "|",
                    new[]
                    {
                        item.Category.ToString(),
                        item.Severity.ToString(),
                        item.SourcePath ?? string.Empty,
                        item.ObjectPath ?? string.Empty,
                        item.TermKey ?? string.Empty,
                        item.LocaleCode ?? string.Empty,
                        item.OriginalValue ?? string.Empty,
                        item.SuggestedAction ?? string.Empty,
                        item.Details ?? string.Empty
                    });

                if (seen.Add(key))
                {
                    unique.Add(item);
                }
            }

            unique.Sort(CompareReviewItems);
            items.Clear();
            items.AddRange(unique);
        }

        private static MigrationPlanSummary ComputeSummary(MigrationPlan plan)
        {
            MigrationPlanSummary summary = new MigrationPlanSummary();
            for (int i = 0; i < plan.Locales.Count; i++)
            {
                switch (plan.Locales[i].Action)
                {
                    case LocaleActionKind.Create:
                        summary.LocalesCreate++;
                        break;
                    case LocaleActionKind.Reuse:
                        summary.LocalesReuse++;
                        break;
                    case LocaleActionKind.SkipDisabled:
                        summary.LocalesSkipDisabled++;
                        break;
                    case LocaleActionKind.Unmapped:
                        summary.LocalesUnmapped++;
                        break;
                }
            }

            for (int i = 0; i < plan.Tables.Count; i++)
            {
                if (plan.Tables[i].Action == TableActionKind.Create)
                {
                    summary.TablesCreate++;
                }
                else
                {
                    summary.TablesReuse++;
                }
            }

            for (int i = 0; i < plan.Entries.Count; i++)
            {
                switch (plan.Entries[i].Action)
                {
                    case EntryActionKind.Add:
                        summary.EntriesAdd++;
                        break;
                    case EntryActionKind.Update:
                        summary.EntriesUpdate++;
                        break;
                    case EntryActionKind.SkipExisting:
                        summary.EntriesSkipExisting++;
                        break;
                    case EntryActionKind.Unchanged:
                        summary.EntriesUnchanged++;
                        break;
                    case EntryActionKind.SkipUnsupportedType:
                        summary.EntriesSkipUnsupportedType++;
                        break;
                }
            }

            for (int i = 0; i < plan.Components.Count; i++)
            {
                switch (plan.Components[i].Action)
                {
                    case ComponentActionKind.Migrate:
                        summary.ComponentsMigrate++;
                        break;
                    case ComponentActionKind.AlreadyMigrated:
                        summary.ComponentsAlreadyMigrated++;
                        break;
                    case ComponentActionKind.SkipManualReview:
                        summary.ComponentsSkipManualReview++;
                        break;
                }
            }

            summary.CSharpUsageCount = plan.CSharpUsages.Count;

            for (int i = 0; i < plan.ManualReviewItems.Count; i++)
            {
                switch (plan.ManualReviewItems[i].Severity)
                {
                    case ManualReviewSeverity.Info:
                        summary.ReviewInfoCount++;
                        break;
                    case ManualReviewSeverity.Warning:
                        summary.ReviewWarningCount++;
                        break;
                    case ManualReviewSeverity.ActionRequired:
                        summary.ReviewActionRequiredCount++;
                        break;
                }
            }

            return summary;
        }

        private static string AppendNote(string notes, string note)
        {
            if (string.IsNullOrEmpty(notes))
            {
                return note ?? string.Empty;
            }

            return notes + " " + (note ?? string.Empty);
        }

        private static string DescribeLanguage(I2LanguageEntry language)
        {
            if (language == null)
            {
                return "unknown";
            }

            string name = (language.Name ?? string.Empty).Trim();
            string code = (language.Code ?? string.Empty).Trim();
            if (name.Length > 0 && code.Length > 0)
            {
                return name + " (" + code + ")";
            }

            if (name.Length > 0)
            {
                return name;
            }

            if (code.Length > 0)
            {
                return code;
            }

            return "unknown";
        }

        private static int CompareLocales(PlannedLocaleAction left, PlannedLocaleAction right)
        {
            int compare = string.CompareOrdinal(left.ResolvedLocaleCode, right.ResolvedLocaleCode);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.SourceCode, right.SourceCode);
            if (compare != 0)
            {
                return compare;
            }

            return string.CompareOrdinal(left.SourceName, right.SourceName);
        }

        private static int CompareEntries(PlannedEntryAction left, PlannedEntryAction right)
        {
            int compare = string.CompareOrdinal(left.TableName, right.TableName);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.LocaleCode, right.LocaleCode);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.EntryKey, right.EntryKey);
            if (compare != 0)
            {
                return compare;
            }

            return string.CompareOrdinal(left.OriginalValue, right.OriginalValue);
        }

        private static int CompareComponents(PlannedComponentAction left, PlannedComponentAction right)
        {
            int compare = string.CompareOrdinal(left.AssetPath, right.AssetPath);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.HierarchyPath, right.HierarchyPath);
            if (compare != 0)
            {
                return compare;
            }

            return left.ComponentFileId.CompareTo(right.ComponentFileId);
        }

        private static int CompareUsages(PlannedCSharpUsage left, PlannedCSharpUsage right)
        {
            int compare = string.CompareOrdinal(left.AssetPath, right.AssetPath);
            if (compare != 0)
            {
                return compare;
            }

            compare = left.LineNumber.CompareTo(right.LineNumber);
            if (compare != 0)
            {
                return compare;
            }

            return string.CompareOrdinal(left.Symbol, right.Symbol);
        }

        private static int CompareReviewItems(ManualReviewItem left, ManualReviewItem right)
        {
            int compare = left.Category.CompareTo(right.Category);
            if (compare != 0)
            {
                return compare;
            }

            compare = left.Severity.CompareTo(right.Severity);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.SourcePath, right.SourcePath);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.ObjectPath, right.ObjectPath);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.TermKey, right.TermKey);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.LocaleCode, right.LocaleCode);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.OriginalValue, right.OriginalValue);
            if (compare != 0)
            {
                return compare;
            }

            return string.CompareOrdinal(left.Details, right.Details);
        }
    }
}
