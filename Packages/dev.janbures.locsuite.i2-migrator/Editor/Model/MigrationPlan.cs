using System;
using System.Collections.Generic;

namespace LocSuite.I2Migrator.Editor.Model
{
    /// <summary>
    /// What the migration will do with one I2 language column.
    /// </summary>
    public enum LocaleActionKind
    {
        Create = 0,
        Reuse = 1,
        SkipDisabled = 2,
        Unmapped = 3
    }

    /// <summary>
    /// What the migration will do with one Unity string table collection.
    /// </summary>
    public enum TableActionKind
    {
        Create = 0,
        Reuse = 1
    }

    /// <summary>
    /// What the migration will do with one string table entry.
    /// </summary>
    public enum EntryActionKind
    {
        Add = 0,
        Update = 1,
        SkipExisting = 2,
        Unchanged = 3,
        SkipUnsupportedType = 4,

        /// <summary>
        /// The source text contains an I2 plural construct that Phase 1 does not convert.
        /// The destination entry is left exactly as it is until a person resolves the plural rule.
        /// </summary>
        SkipManualReview = 5
    }

    /// <summary>
    /// Component that receives the localized value on the scanned object.
    /// </summary>
    public enum TargetComponentKind
    {
        Unknown = 0,
        TmpText = 1,
        LegacyText = 2,
        UiImage = 3,
        SpriteRenderer = 4
    }

    /// <summary>
    /// Unity Localization component that replaces the I2 <c>Localize</c> component.
    /// </summary>
    public enum LocalizerComponentKind
    {
        None = 0,
        LocalizeStringEvent = 1,
        LocalizeSpriteEvent = 2
    }

    /// <summary>
    /// How a scene or prefab component was inspected.
    /// </summary>
    public enum ComponentScanSource
    {
        SerializedObject = 0,
        YamlFallback = 1
    }

    /// <summary>
    /// What the migration will do with one scanned component.
    /// </summary>
    public enum ComponentActionKind
    {
        Migrate = 0,
        AlreadyMigrated = 1,
        SkipManualReview = 2
    }

    /// <summary>
    /// One I2 language resolved to a Unity locale.
    /// </summary>
    public sealed class PlannedLocaleAction
    {
        /// <summary>I2 display name, for example "Chinese (Simplified)".</summary>
        public string SourceName { get; set; } = string.Empty;

        /// <summary>I2 language code, for example "zh-CN". Empty when the source has none.</summary>
        public string SourceCode { get; set; } = string.Empty;

        /// <summary>Unity locale code the language maps to, for example "zh-Hans".</summary>
        public string ResolvedLocaleCode { get; set; } = string.Empty;

        /// <summary>True when I2 marks the language as disabled.</summary>
        public bool IsDisabled { get; set; }

        /// <summary>What happens to this language.</summary>
        public LocaleActionKind Action { get; set; }

        /// <summary>Project-relative locale asset path, filled once the asset is provisioned.</summary>
        public string AssetPath { get; set; } = string.Empty;
    }

    /// <summary>
    /// One Unity string table collection the plan touches.
    /// </summary>
    public sealed class PlannedTableAction
    {
        /// <summary>Table collection name, for example "UI".</summary>
        public string TableName { get; set; } = string.Empty;

        /// <summary>What happens to the table collection.</summary>
        public TableActionKind Action { get; set; }

        /// <summary>Project-relative table asset path, filled once the asset is provisioned.</summary>
        public string AssetPath { get; set; } = string.Empty;
    }

    /// <summary>
    /// One planned string table entry for one locale.
    /// </summary>
    public sealed class PlannedEntryAction
    {
        /// <summary>Table collection that receives the entry.</summary>
        public string TableName { get; set; } = string.Empty;

        /// <summary>Entry key inside the table.</summary>
        public string EntryKey { get; set; } = string.Empty;

        /// <summary>Unity locale code the entry belongs to.</summary>
        public string LocaleCode { get; set; } = string.Empty;

        /// <summary>The I2 translation exactly as the source stored it.</summary>
        public string OriginalValue { get; set; } = string.Empty;

        /// <summary>The value that will be written to Unity, after parameter conversion.</summary>
        public string ConvertedValue { get; set; } = string.Empty;

        /// <summary>True when <see cref="ConvertedValue"/> uses Smart String fields.</summary>
        public bool IsSmart { get; set; }

        /// <summary>Optional translator/developer description from the source.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>What happens to this entry.</summary>
        public EntryActionKind Action { get; set; }

        /// <summary>Original I2 term type, kept so unsupported types can be reviewed.</summary>
        public I2TermType TermType { get; set; }
    }

    /// <summary>
    /// One scanned scene or prefab component and its planned replacement.
    /// </summary>
    public sealed class PlannedComponentAction
    {
        /// <summary>Project-relative asset that contains the component.</summary>
        public string AssetPath { get; set; } = string.Empty;

        /// <summary>Asset kind label, for example "Prefab" or "Scene".</summary>
        public string AssetKind { get; set; } = string.Empty;

        /// <summary>Slash-separated hierarchy path, for example "Root/Panel/Title".</summary>
        public string HierarchyPath { get; set; } = string.Empty;

        /// <summary>Unity <c>fileID</c> of the I2 <c>Localize</c> component.</summary>
        public long ComponentFileId { get; set; }

        /// <summary>Unity <c>fileID</c> of the GameObject that owns the I2 component.</summary>
        public long GameObjectFileId { get; set; }

        /// <summary>
        /// Structural sibling-index path from the asset root, for example <c>"0/2/1"</c>. Unlike
        /// <see cref="HierarchyPath"/>, it stays unique when GameObjects share a name.
        /// </summary>
        public string HierarchyIndexPath { get; set; } = string.Empty;

        /// <summary>Unity <c>fileID</c> of the component that receives the localized value.</summary>
        public long TargetComponentFileId { get; set; }

        /// <summary>Primary I2 term key.</summary>
        public string PrimaryTerm { get; set; } = string.Empty;

        /// <summary>Secondary I2 term key (font or sprite variant), when present.</summary>
        public string SecondaryTerm { get; set; } = string.Empty;

        /// <summary>Resolved Unity table collection name for <see cref="PrimaryTerm"/>.</summary>
        public string TargetTableName { get; set; } = string.Empty;

        /// <summary>Resolved Unity entry key for <see cref="PrimaryTerm"/>.</summary>
        public string TargetEntryKey { get; set; } = string.Empty;

        /// <summary>Component type that receives the localization.</summary>
        public TargetComponentKind TargetComponentType { get; set; }

        /// <summary>Unity Localization component that replaces the I2 component.</summary>
        public LocalizerComponentKind TargetLocalizerType { get; set; }

        /// <summary>
        /// True when more than one compatible target component sits on the same GameObject, so
        /// the planner cannot know which sibling should receive the localized value.
        /// </summary>
        public bool HasAmbiguousTarget { get; set; }

        /// <summary>Kind of the Unity Localization component already present on the object.</summary>
        public LocalizerComponentKind ExistingLocalizerType { get; set; }

        /// <summary>
        /// True when an existing localizer listener both calls the matching set method
        /// (<c>set_text</c> or <c>set_sprite</c>) and targets <see cref="TargetComponentFileId"/>.
        /// </summary>
        public bool ExistingListenerMatchesTarget { get; set; }

        /// <summary>True when the I2 <c>LocalizeCallBack</c> UnityEvent has persistent listeners.</summary>
        public bool HasCallback { get; set; }

        /// <summary>How the component was inspected.</summary>
        public ComponentScanSource ScanSource { get; set; }

        /// <summary>What happens to this component.</summary>
        public ComponentActionKind Action { get; set; }

        /// <summary>True when a Unity Localization component already sits on the object.</summary>
        public bool HasExistingLocalizer { get; set; }

        /// <summary>Table used by the existing localizer, when one is present.</summary>
        public string ExistingLocalizerTable { get; set; } = string.Empty;

        /// <summary>Entry key used by the existing localizer, when one is present.</summary>
        public string ExistingLocalizerKey { get; set; } = string.Empty;

        /// <summary>Number of persistent listeners on the existing localizer, when one is present.</summary>
        public int ExistingListenerCount { get; set; }

        /// <summary>Free-form planner notes shown in reports.</summary>
        public string Notes { get; set; } = string.Empty;
    }

    /// <summary>
    /// One I2 API call site found in a C# script.
    /// </summary>
    public sealed class PlannedCSharpUsage
    {
        /// <summary>Project-relative script path.</summary>
        public string AssetPath { get; set; } = string.Empty;

        /// <summary>One-based line number of the usage.</summary>
        public int LineNumber { get; set; }

        /// <summary>Detected symbol, for example "LocalizationManager.GetTranslation".</summary>
        public string Symbol { get; set; } = string.Empty;

        /// <summary>Trimmed source line that contains the usage.</summary>
        public string LineSnippet { get; set; } = string.Empty;

        /// <summary>Plain-spoken replacement guidance.</summary>
        public string Suggestion { get; set; } = string.Empty;
    }

    /// <summary>
    /// Exact counts for every planned action, computed from the plan lists.
    /// </summary>
    public sealed class MigrationPlanSummary
    {
        public int LocalesCreate { get; set; }

        public int LocalesReuse { get; set; }

        public int LocalesSkipDisabled { get; set; }

        public int LocalesUnmapped { get; set; }

        public int TablesCreate { get; set; }

        public int TablesReuse { get; set; }

        public int EntriesAdd { get; set; }

        public int EntriesUpdate { get; set; }

        public int EntriesSkipExisting { get; set; }

        public int EntriesUnchanged { get; set; }

        public int EntriesSkipUnsupportedType { get; set; }

        /// <summary>Entries held back because they need manual plural review.</summary>
        public int EntriesSkipManualReview { get; set; }

        public int ComponentsMigrate { get; set; }

        public int ComponentsAlreadyMigrated { get; set; }

        public int ComponentsSkipManualReview { get; set; }

        public int CSharpUsageCount { get; set; }

        public int ReviewInfoCount { get; set; }

        public int ReviewWarningCount { get; set; }

        public int ReviewActionRequiredCount { get; set; }
    }

    /// <summary>
    /// Deterministic, read-only description of everything a migration will change.
    /// </summary>
    public sealed class MigrationPlan
    {
        /// <summary>Snapshot of the options the plan was built with.</summary>
        public MigrationOptions OptionsSnapshot { get; set; } = new MigrationOptions();

        /// <summary>Source paths that contributed to the plan.</summary>
        public List<string> Sources { get; set; } = new List<string>();

        /// <summary>Planned locale assets.</summary>
        public List<PlannedLocaleAction> Locales { get; set; } = new List<PlannedLocaleAction>();

        /// <summary>Planned string table collections.</summary>
        public List<PlannedTableAction> Tables { get; set; } = new List<PlannedTableAction>();

        /// <summary>Planned string table entries.</summary>
        public List<PlannedEntryAction> Entries { get; set; } = new List<PlannedEntryAction>();

        /// <summary>Planned scene and prefab component rewrites.</summary>
        public List<PlannedComponentAction> Components { get; set; } = new List<PlannedComponentAction>();

        /// <summary>Planned C# call site rewrites.</summary>
        public List<PlannedCSharpUsage> CSharpUsages { get; set; } = new List<PlannedCSharpUsage>();

        /// <summary>Every item that needs a human decision, including upstream scanner findings.</summary>
        public List<ManualReviewItem> ManualReviewItems { get; set; } = new List<ManualReviewItem>();

        /// <summary>Exact counts matching the lists above.</summary>
        public MigrationPlanSummary Summary { get; set; } = new MigrationPlanSummary();
    }

    /// <summary>
    /// Outcome of a dry run or an applied migration.
    /// </summary>
    public sealed class MigrationResult
    {
        /// <summary>True when nothing was written to the project.</summary>
        public bool DryRun { get; set; }

        /// <summary>True when the run finished without errors.</summary>
        public bool Succeeded { get; set; }

        /// <summary>The plan that was executed, when one exists.</summary>
        public MigrationPlan Plan { get; set; }

        /// <summary>Locale assets created by the run.</summary>
        public List<string> CreatedLocaleAssets { get; set; } = new List<string>();

        /// <summary>String table assets created by the run.</summary>
        public List<string> CreatedTableAssets { get; set; } = new List<string>();

        /// <summary>Existing assets that the run modified.</summary>
        public List<string> MutatedAssetPaths { get; set; } = new List<string>();

        /// <summary>Number of string table entries written.</summary>
        public int ModifiedEntries { get; set; }

        /// <summary>Number of components rewritten.</summary>
        public int ModifiedComponents { get; set; }

        /// <summary>Full path of the JSON report, when one was written.</summary>
        public string JsonReportPath { get; set; } = string.Empty;

        /// <summary>Full path of the Markdown report, when one was written.</summary>
        public string MarkdownReportPath { get; set; } = string.Empty;

        /// <summary>Review items carried into the report.</summary>
        public List<ManualReviewItem> ManualReviewItems { get; set; } = new List<ManualReviewItem>();

        /// <summary>Errors that stopped or limited the run.</summary>
        public List<string> Errors { get; set; } = new List<string>();
    }

    /// <summary>
    /// Read-only view of what already exists in the project. The planner only reads through this
    /// interface so plan building stays free of Unity APIs.
    /// </summary>
    public interface IExistingLocalizationSnapshot
    {
        /// <summary>True when a locale asset with the given code already exists.</summary>
        bool HasLocale(string localeCode);

        /// <summary>True when a string table collection with the given name already exists.</summary>
        bool HasStringTableCollection(string tableName);

        /// <summary>
        /// Looks up an existing entry value. Returns <c>false</c> when the entry does not exist.
        /// </summary>
        bool TryGetStringEntry(
            string tableName,
            string localeCode,
            string entryKey,
            out string existingValue,
            out bool existingIsSmart);

        /// <summary>
        /// True when a string table entry with the given key exists for at least one locale.
        /// </summary>
        bool HasStringTableEntry(string tableName, string entryKey);

        /// <summary>
        /// True when an asset table entry with the given key exists for at least one locale.
        /// </summary>
        bool HasAssetTableEntry(string tableName, string entryKey);

        /// <summary>
        /// Looks up the comment stored on an existing string table entry. Returns <c>false</c>
        /// when the entry does not exist or the project tracks no comments.
        /// </summary>
        bool TryGetStringEntryComment(
            string tableName,
            string localeCode,
            string entryKey,
            out string existingComment);
    }

    /// <summary>
    /// Snapshot for projects or tests that have nothing localized yet.
    /// </summary>
    public sealed class EmptyLocalizationSnapshot : IExistingLocalizationSnapshot
    {
        public bool HasLocale(string localeCode)
        {
            return false;
        }

        public bool HasStringTableCollection(string tableName)
        {
            return false;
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
            return false;
        }

        public bool HasStringTableEntry(string tableName, string entryKey)
        {
            return false;
        }

        public bool HasAssetTableEntry(string tableName, string entryKey)
        {
            return false;
        }

        public bool TryGetStringEntryComment(
            string tableName,
            string localeCode,
            string entryKey,
            out string existingComment)
        {
            existingComment = null;
            return false;
        }
    }
}
