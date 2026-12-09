namespace LocSuite.I2Migrator.Editor.Model
{
    /// <summary>
    /// Categories of items the migrator cannot resolve automatically.
    /// </summary>
    public enum ManualReviewCategory
    {
        PluralRule = 0,
        GenderRule = 1,
        ComplexParameter = 2,
        NestedParameter = 3,
        SecondaryTermFontOverride = 4,
        CustomCallback = 5,
        CSharpUsage = 6,
        MissingComponentTarget = 7,
        UnmappedLanguageCode = 8,
        UnsupportedTermType = 9,
        DuplicateTerm = 10,
        YamlParseFallback = 11,

        /// <summary>
        /// A migration setting cannot be used as written (for example an invalid custom table
        /// regex). The planner falls back to a safe default and reports the problem here.
        /// </summary>
        InvalidConfiguration = 12
    }

    /// <summary>
    /// How urgently a manual review item needs attention.
    /// </summary>
    public enum ManualReviewSeverity
    {
        Info = 0,
        Warning = 1,
        ActionRequired = 2
    }

    /// <summary>
    /// A single structured entry of the manual review report.
    /// </summary>
    public sealed class ManualReviewItem
    {
        public ManualReviewCategory Category { get; set; }

        public ManualReviewSeverity Severity { get; set; }

        public string SourcePath { get; set; } = string.Empty;

        public string ObjectPath { get; set; } = string.Empty;

        public string TermKey { get; set; } = string.Empty;

        public string LocaleCode { get; set; } = string.Empty;

        public string OriginalValue { get; set; } = string.Empty;

        public string SuggestedAction { get; set; } = string.Empty;

        public string Details { get; set; } = string.Empty;

        public ManualReviewItem()
        {
        }

        public ManualReviewItem(
            ManualReviewCategory category,
            ManualReviewSeverity severity,
            string sourcePath,
            string objectPath,
            string termKey,
            string localeCode,
            string originalValue,
            string suggestedAction,
            string details)
        {
            Category = category;
            Severity = severity;
            SourcePath = sourcePath ?? string.Empty;
            ObjectPath = objectPath ?? string.Empty;
            TermKey = termKey ?? string.Empty;
            LocaleCode = localeCode ?? string.Empty;
            OriginalValue = originalValue ?? string.Empty;
            SuggestedAction = suggestedAction ?? string.Empty;
            Details = details ?? string.Empty;
        }

        public override string ToString()
        {
            return "[" + Severity + "] " + Category +
                   (string.IsNullOrEmpty(TermKey) ? string.Empty : " term '" + TermKey + "'") +
                   (string.IsNullOrEmpty(LocaleCode) ? string.Empty : " locale '" + LocaleCode + "'") +
                   ": " + OriginalValue + " -> " + SuggestedAction;
        }
    }
}
