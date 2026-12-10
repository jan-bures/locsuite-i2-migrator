using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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

            AddSources(model, plan);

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

            BuildComponents(effectiveOptions, effectiveSnapshot, scannedComponents, plan);
            BuildCSharpUsages(csharpUsages, plan);
            AppendUpstreamReviewItems(upstreamReviewItems, plan);

            NormalizeReviewItems(plan.ManualReviewItems);
            RecalculateSummary(plan);
            return plan;
        }

        /// <summary>
        /// Recomputes <see cref="MigrationPlan.Summary"/> from the current plan lists. Runtime
        /// reviews and post-execution updates call this instead of rebuilding the plan.
        /// </summary>
        public static void RecalculateSummary(MigrationPlan plan)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            plan.Summary = ComputeSummary(plan);
        }

        /// <summary>
        /// Compares the settings that change which assets, entries, and components a plan writes.
        /// <see cref="MigrationOptions.ReportOutputDirectory"/> is deliberately ignored because it
        /// only chooses where a report is written; changing it must not invalidate a reviewed plan.
        /// </summary>
        public static bool AreOptionsEquivalent(MigrationOptions left, MigrationOptions right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null)
            {
                return false;
            }

            if (!string.Equals(left.DefaultTableName, right.DefaultTableName, StringComparison.Ordinal) ||
                left.SplitStrategy != right.SplitStrategy ||
                !string.Equals(left.CustomTableRegex, right.CustomTableRegex, StringComparison.Ordinal) ||
                !string.Equals(left.OutputDirectory, right.OutputDirectory, StringComparison.Ordinal) ||
                left.ConvertParametersToSmartStrings != right.ConvertParametersToSmartStrings ||
                left.PreserveExistingEntriesOnRerun != right.PreserveExistingEntriesOnRerun ||
                left.RemoveI2ComponentsAfterMigration != right.RemoveI2ComponentsAfterMigration ||
                left.IncludeDisabledLanguages != right.IncludeDisabledLanguages ||
                left.ScanScenesAndPrefabs != right.ScanScenesAndPrefabs ||
                left.ScanCSharpScripts != right.ScanCSharpScripts)
            {
                return false;
            }

            return AreOverridesEquivalent(left.LocaleCodeOverrides, right.LocaleCodeOverrides) &&
                   AreSearchRootsEquivalent(left.AssetSearchRoots, right.AssetSearchRoots);
        }

        private static bool AreOverridesEquivalent(
            Dictionary<string, string> left,
            Dictionary<string, string> right)
        {
            int leftCount = left != null ? left.Count : 0;
            int rightCount = right != null ? right.Count : 0;
            if (leftCount != rightCount)
            {
                return false;
            }

            if (leftCount == 0)
            {
                return true;
            }

            foreach (KeyValuePair<string, string> pair in left)
            {
                string otherValue;
                if (!right.TryGetValue(pair.Key, out otherValue))
                {
                    return false;
                }

                if (!string.Equals(
                        (pair.Value ?? string.Empty).Trim(),
                        (otherValue ?? string.Empty).Trim(),
                        StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool AreSearchRootsEquivalent(List<string> left, List<string> right)
        {
            int leftCount = left != null ? left.Count : 0;
            int rightCount = right != null ? right.Count : 0;
            if (leftCount != rightCount)
            {
                return false;
            }

            for (int i = 0; i < leftCount; i++)
            {
                if (!string.Equals(
                        (left[i] ?? string.Empty).Trim(),
                        (right[i] ?? string.Empty).Trim(),
                        StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static void AddSources(I2SourceModel model, MigrationPlan plan)
        {
            if (model.SourcePaths != null && model.SourcePaths.Count > 0)
            {
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < model.SourcePaths.Count; i++)
                {
                    string path = model.SourcePaths[i];
                    if (string.IsNullOrEmpty(path))
                    {
                        continue;
                    }

                    if (seen.Add(path))
                    {
                        plan.Sources.Add(path);
                    }
                }

                return;
            }

            string sourceId = string.IsNullOrEmpty(model.SourcePath) ? model.SourceName : model.SourcePath;
            if (!string.IsNullOrEmpty(sourceId))
            {
                plan.Sources.Add(sourceId);
            }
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
            if (name.Length > 0 && TryLookupCommonLanguageName(name, out mapped))
            {
                return ApplyOverride(mapped, options);
            }

            return string.Empty;
        }

        private static bool TryLookupCommonLanguageName(string name, out string code)
        {
            if (string.IsNullOrEmpty(name))
            {
                code = null;
                return false;
            }

            switch (name.ToLowerInvariant())
            {
                case "english":
                    code = "en";
                    return true;
                case "czech":
                    code = "cs";
                    return true;
                case "german":
                    code = "de";
                    return true;
                case "french":
                    code = "fr";
                    return true;
                case "spanish":
                    code = "es";
                    return true;
                case "italian":
                    code = "it";
                    return true;
                case "portuguese":
                    code = "pt";
                    return true;
                case "portuguese (brazil)":
                    code = "pt-BR";
                    return true;
                case "japanese":
                    code = "ja";
                    return true;
                case "korean":
                    code = "ko";
                    return true;
                case "chinese (simplified)":
                    code = "zh-CN";
                    return true;
                case "chinese (traditional)":
                    code = "zh-TW";
                    return true;
                case "russian":
                    code = "ru";
                    return true;
                case "polish":
                    code = "pl";
                    return true;
                case "dutch":
                    code = "nl";
                    return true;
                case "turkish":
                    code = "tr";
                    return true;
                case "arabic":
                    code = "ar";
                    return true;
                case "ukrainian":
                    code = "uk";
                    return true;
                default:
                    code = null;
                    return false;
            }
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
            Dictionary<EntrySlotKey, EntrySlotRecord> slots =
                new Dictionary<EntrySlotKey, EntrySlotRecord>();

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
                    // A plural tag marks the entry SkipManualReview and keeps the destination
                    // untouched, so only fully converted entries resolve a destination action.
                    else if (!ApplyTextConversion(model, term, options, locale, languageIndex, entry, plan.ManualReviewItems))
                    {
                        entry.Action = DecideEntryAction(snapshot, options, entry);
                    }

                    plannedAny = true;

                    EntrySlotKey slotKey = new EntrySlotKey(tableName, entryKey, entry.LocaleCode);
                    EntrySlotRecord previous;
                    if (slots.TryGetValue(slotKey, out previous))
                    {
                        bool pluralHoldWins = previous.Entry.Action != EntryActionKind.SkipManualReview &&
                                              entry.Action == EntryActionKind.SkipManualReview;
                        AddDuplicateDestinationReview(
                            model,
                            plan,
                            previous,
                            term.Term ?? string.Empty,
                            entry,
                            pluralHoldWins);
                        ApplyPluralHoldToCollidingSlot(previous, entry);
                    }
                    else
                    {
                        slots[slotKey] = new EntrySlotRecord(term.Term ?? string.Empty, entry);
                        plan.Entries.Add(entry);
                    }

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

        /// <summary>
        /// Converts one text translation. Returns <c>true</c> when the translation contains an I2
        /// plural tag: in that case the entry is marked <see cref="EntryActionKind.SkipManualReview"/>
        /// and the caller must not resolve a destination action.
        /// </summary>
        private static bool ApplyTextConversion(
            I2SourceModel model,
            I2TermEntry term,
            MigrationOptions options,
            PlannedLocaleAction locale,
            int languageIndex,
            PlannedEntryAction entry,
            List<ManualReviewItem> reviews)
        {
            string translationSourcePath = GetTranslationSourcePath(term, languageIndex) ??
                                           model.SourcePath;

            ManualReviewItem pluralReview = I2ParameterConverter.TryCreatePluralReview(
                entry.OriginalValue,
                term.Term,
                locale.ResolvedLocaleCode,
                translationSourcePath);

            if (pluralReview != null)
            {
                entry.ConvertedValue = entry.OriginalValue ?? string.Empty;
                entry.IsSmart = false;
                entry.Action = EntryActionKind.SkipManualReview;
                reviews.Add(pluralReview);
                return true;
            }

            if (!options.ConvertParametersToSmartStrings)
            {
                entry.ConvertedValue = entry.OriginalValue;
                entry.IsSmart = false;
                return false;
            }

            ParameterConversionResult conversion = I2ParameterConverter.Convert(
                entry.OriginalValue,
                term.Term,
                locale.ResolvedLocaleCode,
                translationSourcePath,
                false);

            entry.ConvertedValue = conversion.ConvertedText ?? string.Empty;
            entry.IsSmart = conversion.IsSmart;

            if (conversion.ReviewItems != null)
            {
                reviews.AddRange(conversion.ReviewItems);
            }

            return false;
        }

        private static string GetTranslationSourcePath(I2TermEntry term, int languageIndex)
        {
            if (term == null ||
                term.TranslationSourcePaths == null ||
                languageIndex < 0 ||
                languageIndex >= term.TranslationSourcePaths.Count)
            {
                return null;
            }

            string sourcePath = term.TranslationSourcePaths[languageIndex];
            return string.IsNullOrEmpty(sourcePath) ? null : sourcePath;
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
                string existingComment;
                snapshot.TryGetStringEntryComment(
                    entry.TableName,
                    entry.LocaleCode,
                    entry.EntryKey,
                    out existingComment);

                if (!string.IsNullOrEmpty(entry.Description) &&
                    !string.Equals(
                        existingComment ?? string.Empty,
                        entry.Description,
                        StringComparison.Ordinal))
                {
                    return options.PreserveExistingEntriesOnRerun
                        ? EntryActionKind.SkipExisting
                        : EntryActionKind.Update;
                }

                return EntryActionKind.Unchanged;
            }

            return options.PreserveExistingEntriesOnRerun
                ? EntryActionKind.SkipExisting
                : EntryActionKind.Update;
        }

        private static void ApplyPluralHoldToCollidingSlot(
            EntrySlotRecord previous,
            PlannedEntryAction incoming)
        {
            if (previous == null || previous.Entry == null || incoming == null)
            {
                return;
            }

            // A plural hold is authoritative for the destination slot no matter which I2
            // language column supplied it. When two columns collapse to one Unity locale, the
            // held plural text must stay in plan.Entries so dependent localizers are not wired
            // to an entry that is still waiting for manual review.
            if (previous.Entry.Action == EntryActionKind.SkipManualReview)
            {
                return;
            }

            if (incoming.Action != EntryActionKind.SkipManualReview)
            {
                return;
            }

            previous.Entry.Action = EntryActionKind.SkipManualReview;
            previous.Entry.OriginalValue = incoming.OriginalValue;
            previous.Entry.ConvertedValue = incoming.OriginalValue ?? string.Empty;
            previous.Entry.IsSmart = false;
            if (!string.IsNullOrEmpty(incoming.Description))
            {
                previous.Entry.Description = incoming.Description;
            }
        }

        private static void AddDuplicateDestinationReview(
            I2SourceModel model,
            MigrationPlan plan,
            EntrySlotRecord previous,
            string incomingSourceTerm,
            PlannedEntryAction incoming,
            bool pluralHoldWins = false)
        {
            bool differs =
                !string.Equals(
                    previous.Entry.ConvertedValue ?? string.Empty,
                    incoming.ConvertedValue ?? string.Empty,
                    StringComparison.Ordinal) ||
                previous.Entry.IsSmart != incoming.IsSmart ||
                !string.Equals(
                    previous.Entry.Description ?? string.Empty,
                    incoming.Description ?? string.Empty,
                    StringComparison.Ordinal);

            plan.ManualReviewItems.Add(new ManualReviewItem(
                ManualReviewCategory.DuplicateTerm,
                differs ? ManualReviewSeverity.ActionRequired : ManualReviewSeverity.Warning,
                model.SourcePath ?? string.Empty,
                string.Empty,
                incoming.EntryKey,
                incoming.LocaleCode,
                previous.Entry.OriginalValue,
                "Rename or remove one of the I2 terms that resolve to this table entry, then rebuild the plan.",
                "I2 terms '" + previous.SourceTerm + "' and '" + incomingSourceTerm + "' both map to " +
                "table '" + incoming.TableName + "', key '" + incoming.EntryKey + "', locale '" +
                incoming.LocaleCode + "'. " +
                (pluralHoldWins
                    ? "The plural entry was kept for manual review instead of writing either value."
                    : "The first term was kept.")));
        }

        private static void BuildComponents(
            MigrationOptions options,
            IExistingLocalizationSnapshot snapshot,
            IReadOnlyList<PlannedComponentAction> scannedComponents,
            MigrationPlan plan)
        {
            if (scannedComponents == null)
            {
                return;
            }

            List<ManualReviewItem> warnings = new List<ManualReviewItem>();
            List<ComponentCandidate> migratable = new List<ComponentCandidate>();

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

                if (component.HasAmbiguousTarget)
                {
                    component.Action = ComponentActionKind.SkipManualReview;
                    component.Notes = AppendNote(
                        component.Notes,
                        "More than one compatible target component sits on this GameObject, so the target is ambiguous.");
                    plan.ManualReviewItems.Add(new ManualReviewItem(
                        ManualReviewCategory.MissingComponentTarget,
                        ManualReviewSeverity.ActionRequired,
                        component.AssetPath,
                        component.HierarchyPath,
                        component.PrimaryTerm,
                        string.Empty,
                        component.TargetComponentType.ToString(),
                        "Keep exactly one compatible target component on this GameObject, then rebuild the plan.",
                        "The migrator cannot choose between multiple TMP_Text, UI.Text, UI.Image, or " +
                        "SpriteRenderer siblings, so the I2 component is skipped."));
                    plan.Components.Add(component);
                    continue;
                }

                if (component.TargetLocalizerType == LocalizerComponentKind.LocalizeStringEvent &&
                    HasPlannedPluralSkipEntry(plan, tableName, entryKey))
                {
                    component.Action = ComponentActionKind.SkipManualReview;
                    component.Notes = AppendNote(
                        component.Notes,
                        "The I2 component stays intact because one or more active-locale entries for '" +
                        tableName + "/" + entryKey + "' require manual plural review.");
                    plan.ManualReviewItems.Add(new ManualReviewItem(
                        ManualReviewCategory.PluralRule,
                        ManualReviewSeverity.ActionRequired,
                        component.AssetPath,
                        component.HierarchyPath,
                        component.PrimaryTerm,
                        string.Empty,
                        tableName + "/" + entryKey,
                        "Resolve the plural translation for this term in every active locale, then rebuild the plan and migrate the component.",
                        "The Unity localizer would point at an entry that is still held for plural review, " +
                        "so the I2 component is kept until the plural text is resolved."));
                    plan.Components.Add(component);
                    continue;
                }

                if (!IsDestinationResolved(snapshot, plan, component, tableName, entryKey))
                {
                    component.Action = ComponentActionKind.SkipManualReview;
                    component.Notes = AppendNote(
                        component.Notes,
                        "The destination table entry is missing, so the I2 component stays untouched for now.");
                    plan.ManualReviewItems.Add(new ManualReviewItem(
                        ManualReviewCategory.MissingComponentTarget,
                        ManualReviewSeverity.ActionRequired,
                        component.AssetPath,
                        component.HierarchyPath,
                        component.PrimaryTerm,
                        string.Empty,
                        component.TargetTableName + "/" + component.TargetEntryKey,
                        "Add the missing table entry before migrating, then rebuild the plan.",
                        component.TargetLocalizerType == LocalizerComponentKind.LocalizeSpriteEvent
                            ? "No asset table entry matches '" + component.TargetTableName + "/" +
                              component.TargetEntryKey + "'. Sprite terms are not migrated automatically, " +
                              "so the I2 component cannot be replaced safely."
                            : "No string table entry or source term matches '" + component.TargetTableName +
                              "/" + component.TargetEntryKey + "', so the new localizer would point at an empty entry."));
                    plan.Components.Add(component);
                    continue;
                }

                bool wiredToTarget = component.HasExistingLocalizer &&
                                     component.ExistingLocalizerType == component.TargetLocalizerType &&
                                     string.Equals(component.ExistingLocalizerTable, tableName, StringComparison.Ordinal) &&
                                     string.Equals(component.ExistingLocalizerKey, entryKey, StringComparison.Ordinal);

                if (wiredToTarget &&
                    component.ExistingListenerMatchesTarget &&
                    !options.RemoveI2ComponentsAfterMigration)
                {
                    component.Action = ComponentActionKind.AlreadyMigrated;
                    component.Notes = AppendNote(
                        component.Notes,
                        "The existing " + DescribeLocalizerKind(component.ExistingLocalizerType) +
                        " already points at '" + tableName + "/" + entryKey +
                        "' and has a listener that targets this component.");
                }
                else if (wiredToTarget && options.RemoveI2ComponentsAfterMigration)
                {
                    component.Action = ComponentActionKind.Migrate;
                    component.Notes = AppendNote(
                        component.Notes,
                        "The localizer is already wired to '" + tableName + "/" + entryKey +
                        "'. This pass keeps that wired localizer and removes the remaining I2 component.");
                }
                else
                {
                    component.Action = ComponentActionKind.Migrate;
                    if (component.HasExistingLocalizer)
                    {
                        component.Notes = AppendNote(
                            component.Notes,
                            "An existing " + DescribeLocalizerKind(component.ExistingLocalizerType) +
                            " points at '" + component.ExistingLocalizerTable + "/" +
                            component.ExistingLocalizerKey + "' with " +
                            component.ExistingListenerCount.ToString(CultureInfo.InvariantCulture) +
                            " listener(s); it will be rewired to '" + tableName + "/" + entryKey + "'.");
                    }
                }

                plan.Components.Add(component);
                if (component.Action == ComponentActionKind.Migrate ||
                    component.Action == ComponentActionKind.AlreadyMigrated)
                {
                    migratable.Add(new ComponentCandidate(BuildComponentKey(component), component));
                }
            }

            MarkComponentCollisions(plan, migratable);

            plan.ManualReviewItems.AddRange(warnings);
            plan.Components.Sort(CompareComponents);
        }

        private static bool IsDestinationResolved(
            IExistingLocalizationSnapshot snapshot,
            MigrationPlan plan,
            PlannedComponentAction component,
            string tableName,
            string entryKey)
        {
            if (component.TargetLocalizerType == LocalizerComponentKind.LocalizeSpriteEvent)
            {
                return snapshot.HasAssetTableEntry(tableName, entryKey);
            }

            return HasPlannedStringEntry(plan, tableName, entryKey) ||
                   snapshot.HasStringTableEntry(tableName, entryKey);
        }

        private static bool HasPlannedStringEntry(MigrationPlan plan, string tableName, string entryKey)
        {
            for (int i = 0; i < plan.Entries.Count; i++)
            {
                PlannedEntryAction entry = plan.Entries[i];
                if (entry.Action == EntryActionKind.SkipUnsupportedType ||
                    entry.Action == EntryActionKind.SkipManualReview)
                {
                    continue;
                }

                if (string.Equals(entry.TableName, tableName, StringComparison.Ordinal) &&
                    string.Equals(entry.EntryKey, entryKey, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasPlannedPluralSkipEntry(MigrationPlan plan, string tableName, string entryKey)
        {
            for (int i = 0; i < plan.Entries.Count; i++)
            {
                PlannedEntryAction entry = plan.Entries[i];
                if (entry.Action != EntryActionKind.SkipManualReview)
                {
                    continue;
                }

                if (string.Equals(entry.TableName, tableName, StringComparison.Ordinal) &&
                    string.Equals(entry.EntryKey, entryKey, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string BuildComponentKey(PlannedComponentAction component)
        {
            string objectKey;
            if (component.GameObjectFileId != 0)
            {
                objectKey = "go:" + component.GameObjectFileId.ToString(CultureInfo.InvariantCulture);
            }
            else if (!string.IsNullOrEmpty(component.HierarchyIndexPath))
            {
                objectKey = "idx:" + component.HierarchyIndexPath;
            }
            else
            {
                objectKey = component.HierarchyPath ?? string.Empty;
            }

            return (component.AssetPath ?? string.Empty) + "|" + objectKey + "|" +
                   component.TargetLocalizerType.ToString();
        }

        private static void MarkComponentCollisions(MigrationPlan plan, List<ComponentCandidate> migratable)
        {
            if (migratable.Count < 2)
            {
                return;
            }

            Dictionary<string, List<PlannedComponentAction>> byKey =
                new Dictionary<string, List<PlannedComponentAction>>(StringComparer.Ordinal);
            List<string> order = new List<string>();
            for (int i = 0; i < migratable.Count; i++)
            {
                string key = migratable[i].Key;
                List<PlannedComponentAction> group;
                if (!byKey.TryGetValue(key, out group))
                {
                    group = new List<PlannedComponentAction>();
                    byKey[key] = group;
                    order.Add(key);
                }

                group.Add(migratable[i].Component);
            }

            for (int i = 0; i < order.Count; i++)
            {
                List<PlannedComponentAction> group = byKey[order[i]];
                if (group.Count < 2)
                {
                    continue;
                }

                StringBuilder skippedIds = new StringBuilder();
                for (int j = 0; j < group.Count; j++)
                {
                    PlannedComponentAction component = group[j];
                    component.Action = ComponentActionKind.SkipManualReview;
                    component.Notes = AppendNote(
                        component.Notes,
                        "Another I2 Localize component on this GameObject targets the same " +
                        DescribeLocalizerKind(component.TargetLocalizerType) +
                        " type, so both are skipped instead of guessing.");
                    if (j > 0)
                    {
                        skippedIds.Append(", ");
                    }

                    skippedIds.Append(component.ComponentFileId.ToString(CultureInfo.InvariantCulture));
                }

                PlannedComponentAction first = group[0];
                plan.ManualReviewItems.Add(new ManualReviewItem(
                    ManualReviewCategory.MissingComponentTarget,
                    ManualReviewSeverity.ActionRequired,
                    first.AssetPath,
                    first.HierarchyPath,
                    first.PrimaryTerm,
                    string.Empty,
                    group.Count.ToString(CultureInfo.InvariantCulture),
                    "Keep one I2 Localize component per target component on this GameObject, then rebuild the plan.",
                    "Multiple I2 Localize components on this GameObject would create duplicate " +
                    DescribeLocalizerKind(first.TargetLocalizerType) + " localizers. Skipped component IDs: " +
                    skippedIds.ToString() + "."));
            }
        }

        private static string DescribeLocalizerKind(LocalizerComponentKind kind)
        {
            switch (kind)
            {
                case LocalizerComponentKind.LocalizeStringEvent:
                    return "LocalizeStringEvent";
                case LocalizerComponentKind.LocalizeSpriteEvent:
                    return "LocalizeSpriteEvent";
                default:
                    return "localizer";
            }
        }

        private static PlannedComponentAction CloneComponent(PlannedComponentAction source)
        {
            return new PlannedComponentAction
            {
                AssetPath = source.AssetPath ?? string.Empty,
                AssetKind = source.AssetKind ?? string.Empty,
                HierarchyPath = source.HierarchyPath ?? string.Empty,
                ComponentFileId = source.ComponentFileId,
                GameObjectFileId = source.GameObjectFileId,
                HierarchyIndexPath = source.HierarchyIndexPath ?? string.Empty,
                TargetComponentFileId = source.TargetComponentFileId,
                PrimaryTerm = source.PrimaryTerm ?? string.Empty,
                SecondaryTerm = source.SecondaryTerm ?? string.Empty,
                TargetTableName = source.TargetTableName ?? string.Empty,
                TargetEntryKey = source.TargetEntryKey ?? string.Empty,
                TargetComponentType = source.TargetComponentType,
                TargetLocalizerType = source.TargetLocalizerType,
                HasAmbiguousTarget = source.HasAmbiguousTarget,
                HasCallback = source.HasCallback,
                ScanSource = source.ScanSource,
                Action = source.Action,
                HasExistingLocalizer = source.HasExistingLocalizer,
                ExistingLocalizerType = source.ExistingLocalizerType,
                ExistingListenerMatchesTarget = source.ExistingListenerMatchesTarget,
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
                    case EntryActionKind.SkipManualReview:
                        summary.EntriesSkipManualReview++;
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
        {            int compare = left.Category.CompareTo(right.Category);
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

        private sealed class EntrySlotKey : IEquatable<EntrySlotKey>
        {
            public EntrySlotKey(string tableName, string entryKey, string localeCode)
            {
                TableName = tableName ?? string.Empty;
                EntryKey = entryKey ?? string.Empty;
                LocaleCode = localeCode ?? string.Empty;
            }

            public string TableName { get; private set; }

            public string EntryKey { get; private set; }

            public string LocaleCode { get; private set; }

            public bool Equals(EntrySlotKey other)
            {
                if (ReferenceEquals(other, null))
                {
                    return false;
                }

                return string.Equals(TableName, other.TableName, StringComparison.Ordinal) &&
                       string.Equals(EntryKey, other.EntryKey, StringComparison.Ordinal) &&
                       string.Equals(LocaleCode, other.LocaleCode, StringComparison.OrdinalIgnoreCase);
            }

            public override bool Equals(object obj)
            {
                return Equals(obj as EntrySlotKey);
            }

            public override int GetHashCode()
            {
                int hash = StringComparer.Ordinal.GetHashCode(TableName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(EntryKey);
                hash = (hash * 397) ^ StringComparer.OrdinalIgnoreCase.GetHashCode(LocaleCode);
                return hash;
            }
        }

        private sealed class EntrySlotRecord
        {
            public EntrySlotRecord(string sourceTerm, PlannedEntryAction entry)
            {
                SourceTerm = sourceTerm ?? string.Empty;
                Entry = entry;
            }

            public string SourceTerm { get; private set; }

            public PlannedEntryAction Entry { get; private set; }
        }

        private sealed class ComponentCandidate
        {
            public ComponentCandidate(string key, PlannedComponentAction component)
            {
                Key = key ?? string.Empty;
                Component = component;
            }

            public string Key { get; private set; }

            public PlannedComponentAction Component { get; private set; }
        }
    }
}
