using System;
using System.Collections.Generic;

namespace LocSuite.I2Migrator.Editor.Model
{
    /// <summary>
    /// How migrated terms are partitioned into Unity Localization string tables.
    /// </summary>
    public enum TableSplitStrategy
    {
        SingleTable = 0,
        TopLevelPrefix = 1,
        CustomRegex = 2
    }

    /// <summary>
    /// User-facing migration settings with sensible defaults for a first run.
    /// </summary>
    public sealed class MigrationOptions
    {
        private Dictionary<string, string> _localeCodeOverrides =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "zh-CN", "zh-Hans" },
                { "zh-TW", "zh-Hant" },
                { "zh-HK", "zh-Hant-HK" }
            };

        /// <summary>Table name used by <see cref="TableSplitStrategy.SingleTable"/> or for unprefixed keys.</summary>
        public string DefaultTableName { get; set; } = "Localization";

        /// <summary>Strategy used to partition terms into tables.</summary>
        public TableSplitStrategy SplitStrategy { get; set; } = TableSplitStrategy.TopLevelPrefix;

        /// <summary>Regex used by <see cref="TableSplitStrategy.CustomRegex"/>. Group 1 is the table, group 2 the key.</summary>
        public string CustomTableRegex { get; set; } = "^([^/]+)/(.+)$";

        /// <summary>Project-relative folder that receives generated tables and locale assets.</summary>
        public string OutputDirectory { get; set; } = "Assets/Localization";

        /// <summary>
        /// I2 language code to Unity locale code overrides. The dictionary is case-insensitive
        /// so lookups do not depend on how a source spells the I2 code. Assigning a new
        /// dictionary rebuilds it with the same comparer, so case-insensitivity is preserved.
        /// </summary>
        public Dictionary<string, string> LocaleCodeOverrides
        {
            get
            {
                return _localeCodeOverrides;
            }

            set
            {
                _localeCodeOverrides = value == null
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(value, StringComparer.OrdinalIgnoreCase);
            }
        }

        /// <summary>Convert I2 <c>{[PARAM]}</c> placeholders to Unity Smart String fields.</summary>
        public bool ConvertParametersToSmartStrings { get; set; } = true;

        /// <summary>Keep existing Unity table entries untouched when a migration is re-run.</summary>
        public bool PreserveExistingEntriesOnRerun { get; set; } = true;

        /// <summary>Remove I2 components from scenes and prefabs after a successful migration.</summary>
        public bool RemoveI2ComponentsAfterMigration { get; set; }
    }
}
