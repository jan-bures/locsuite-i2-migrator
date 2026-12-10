using System;
using System.Collections.Generic;
using System.Globalization;
using LocSuite.I2Migrator.Editor.Model;
using UnityEngine.UIElements;

namespace LocSuite.I2Migrator.Editor.UI
{
    /// <summary>
    /// Reusable five-tile summary strip displaying human-scale counts for locales, tables, entries,
    /// scene/prefab components, and C# script references from a reviewed plan.
    /// </summary>
    internal sealed class SummaryStripView : VisualElement
    {
        private readonly Label _localesCountLabel;
        private readonly Label _localesDetailLabel;
        private readonly VisualElement _localesTile;

        private readonly Label _tablesCountLabel;
        private readonly Label _tablesDetailLabel;
        private readonly VisualElement _tablesTile;

        private readonly Label _entriesCountLabel;
        private readonly Label _entriesDetailLabel;
        private readonly VisualElement _entriesTile;

        private readonly Label _componentsCountLabel;
        private readonly Label _componentsDetailLabel;
        private readonly VisualElement _componentsTile;

        private readonly Label _csharpCountLabel;
        private readonly Label _csharpDetailLabel;
        private readonly VisualElement _csharpTile;

        public SummaryStripView(string idPrefix)
        {
            if (string.IsNullOrEmpty(idPrefix))
            {
                throw new ArgumentException("An id prefix is required.", nameof(idPrefix));
            }

            name = idPrefix + "-summary-strip";
            AddToClassList("locsuite-summary-grid");

            _localesTile = BuildTile(idPrefix, "locales", "Locales", out _localesCountLabel, out _localesDetailLabel);
            _tablesTile = BuildTile(idPrefix, "tables", "Tables", out _tablesCountLabel, out _tablesDetailLabel);
            _entriesTile = BuildTile(idPrefix, "entries", "Entries", out _entriesCountLabel, out _entriesDetailLabel);
            _componentsTile = BuildTile(idPrefix, "components", "Components", out _componentsCountLabel, out _componentsDetailLabel);
            _csharpTile = BuildTile(idPrefix, "csharp", "C# references", out _csharpCountLabel, out _csharpDetailLabel);

            Add(_localesTile);
            Add(_tablesTile);
            Add(_entriesTile);
            Add(_componentsTile);
            Add(_csharpTile);
            Clear();
        }

        public void Populate(MigrationPlan plan)
        {
            if (plan == null || plan.Summary == null)
            {
                Clear();
                return;
            }

            MigrationPlanSummary s = plan.Summary;
            bool scanComponents = plan.OptionsSnapshot == null || plan.OptionsSnapshot.ScanScenesAndPrefabs;
            bool scanScripts = plan.OptionsSnapshot == null || plan.OptionsSnapshot.ScanCSharpScripts;

            int localeTotal = plan.Locales != null ? plan.Locales.Count : 0;
            _localesCountLabel.text = FormatCount(localeTotal);
            _localesDetailLabel.text = BuildLocaleDetail(s);
            ApplyTileTone(_localesTile, s.LocalesUnmapped > 0 ? "locsuite-summary-tile-warn" : s.LocalesCreate > 0 ? "locsuite-summary-tile-active" : string.Empty);

            int tableTotal = plan.Tables != null ? plan.Tables.Count : 0;
            _tablesCountLabel.text = FormatCount(tableTotal);
            _tablesDetailLabel.text = BuildTableDetail(s);
            ApplyTileTone(_tablesTile, s.TablesCreate > 0 ? "locsuite-summary-tile-active" : string.Empty);

            int entryTotal = plan.Entries != null ? plan.Entries.Count : 0;
            _entriesCountLabel.text = FormatCount(entryTotal);
            _entriesDetailLabel.text = BuildEntryDetail(s);
            ApplyTileTone(_entriesTile, (s.EntriesSkipUnsupportedType + s.EntriesSkipManualReview) > 0 ? "locsuite-summary-tile-warn" : (s.EntriesAdd + s.EntriesUpdate) > 0 ? "locsuite-summary-tile-active" : string.Empty);

            if (!scanComponents)
            {
                _componentsCountLabel.text = "Off";
                _componentsDetailLabel.text = "Scan off";
                ApplyTileTone(_componentsTile, "locsuite-summary-tile-muted");
            }
            else
            {
                int compTotal = plan.Components != null ? plan.Components.Count : 0;
                _componentsCountLabel.text = FormatCount(compTotal);
                _componentsDetailLabel.text = BuildComponentDetail(s);
                ApplyTileTone(_componentsTile, s.ComponentsSkipManualReview > 0 ? "locsuite-summary-tile-warn" : s.ComponentsMigrate > 0 ? "locsuite-summary-tile-active" : string.Empty);
            }

            if (!scanScripts)
            {
                _csharpCountLabel.text = "Off";
                _csharpDetailLabel.text = "Scan off";
                ApplyTileTone(_csharpTile, "locsuite-summary-tile-muted");
            }
            else
            {
                _csharpCountLabel.text = FormatCount(s.CSharpUsageCount);
                _csharpDetailLabel.text = s.CSharpUsageCount == 0
                    ? "None found"
                    : s.CSharpUsageCount == 1
                        ? "1 script edit needed"
                        : FormatCount(s.CSharpUsageCount) + " script edits needed";
                ApplyTileTone(_csharpTile, s.CSharpUsageCount > 0 ? "locsuite-summary-tile-warn" : string.Empty);
            }
        }

        public new void Clear()
        {
            _localesCountLabel.text = "0";
            _localesDetailLabel.text = "None planned";
            ApplyTileTone(_localesTile, string.Empty);

            _tablesCountLabel.text = "0";
            _tablesDetailLabel.text = "None planned";
            ApplyTileTone(_tablesTile, string.Empty);

            _entriesCountLabel.text = "0";
            _entriesDetailLabel.text = "None planned";
            ApplyTileTone(_entriesTile, string.Empty);

            _componentsCountLabel.text = "0";
            _componentsDetailLabel.text = "None found";
            ApplyTileTone(_componentsTile, string.Empty);

            _csharpCountLabel.text = "0";
            _csharpDetailLabel.text = "None found";
            ApplyTileTone(_csharpTile, string.Empty);
        }

        private static VisualElement BuildTile(
            string prefix,
            string key,
            string labelText,
            out Label countLabel,
            out Label detailLabel)
        {
            VisualElement tile = new VisualElement
            {
                name = prefix + "-summary-" + key
            };
            tile.AddToClassList("locsuite-summary-tile");

            Label header = new Label(labelText);
            header.AddToClassList("locsuite-summary-tile-label");
            tile.Add(header);

            countLabel = new Label("0")
            {
                name = prefix + "-summary-" + key + "-count"
            };
            countLabel.AddToClassList("locsuite-summary-tile-value");
            tile.Add(countLabel);

            detailLabel = new Label(string.Empty)
            {
                name = prefix + "-summary-" + key + "-detail"
            };
            detailLabel.AddToClassList("locsuite-summary-tile-detail");
            tile.Add(detailLabel);

            return tile;
        }

        private static void ApplyTileTone(VisualElement tile, string activeToneClass)
        {
            tile.RemoveFromClassList("locsuite-summary-tile-active");
            tile.RemoveFromClassList("locsuite-summary-tile-warn");
            tile.RemoveFromClassList("locsuite-summary-tile-muted");
            if (!string.IsNullOrEmpty(activeToneClass))
            {
                tile.AddToClassList(activeToneClass);
            }
        }

        private static string BuildLocaleDetail(MigrationPlanSummary s)
        {
            List<string> parts = new List<string>();
            if (s.LocalesCreate > 0) parts.Add(FormatCount(s.LocalesCreate) + " to create");
            if (s.LocalesReuse > 0) parts.Add(FormatCount(s.LocalesReuse) + " reused");
            if (s.LocalesSkipDisabled > 0) parts.Add(FormatCount(s.LocalesSkipDisabled) + " disabled");
            if (s.LocalesUnmapped > 0) parts.Add(FormatCount(s.LocalesUnmapped) + " unmapped");
            return parts.Count > 0 ? string.Join(" · ", parts) : "None planned";
        }

        private static string BuildTableDetail(MigrationPlanSummary s)
        {
            List<string> parts = new List<string>();
            if (s.TablesCreate > 0)
            {
                parts.Add(FormatCount(s.TablesCreate) + (s.TablesCreate == 1 ? " collection to create" : " collections to create"));
            }

            if (s.TablesReuse > 0)
            {
                parts.Add(FormatCount(s.TablesReuse) + (s.TablesReuse == 1 ? " collection reused" : " collections reused"));
            }

            return parts.Count > 0 ? string.Join(" · ", parts) : "None planned";
        }

        private static string BuildEntryDetail(MigrationPlanSummary s)
        {
            List<string> parts = new List<string>();
            if (s.EntriesAdd > 0) parts.Add(FormatCount(s.EntriesAdd) + " to add");
            if (s.EntriesUpdate > 0) parts.Add(FormatCount(s.EntriesUpdate) + " to update");
            if (s.EntriesSkipExisting > 0) parts.Add(FormatCount(s.EntriesSkipExisting) + " kept");
            if (s.EntriesUnchanged > 0) parts.Add(FormatCount(s.EntriesUnchanged) + " unchanged");
            int skippedTotal = s.EntriesSkipUnsupportedType + s.EntriesSkipManualReview;
            if (skippedTotal > 0)
            {
                parts.Add(FormatCount(skippedTotal) + " skipped");
            }

            return parts.Count > 0 ? string.Join(" · ", parts) : "None planned";
        }

        private static string BuildComponentDetail(MigrationPlanSummary s)
        {
            List<string> parts = new List<string>();
            if (s.ComponentsMigrate > 0) parts.Add(FormatCount(s.ComponentsMigrate) + " to migrate");
            if (s.ComponentsAlreadyMigrated > 0) parts.Add(FormatCount(s.ComponentsAlreadyMigrated) + " already migrated");
            if (s.ComponentsSkipManualReview > 0) parts.Add(FormatCount(s.ComponentsSkipManualReview) + " manual review");
            return parts.Count > 0 ? string.Join(" · ", parts) : "None found";
        }

        private static string FormatCount(int count)
        {
            return count.ToString(CultureInfo.InvariantCulture);
        }
    }
}
