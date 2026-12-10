using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using LocSuite.I2Migrator.Editor.Model;
using UnityEngine.UIElements;

namespace LocSuite.I2Migrator.Editor.UI
{
    internal enum PlannedActionCategory
    {
        All = 0,
        Locales = 1,
        Tables = 2,
        Entries = 3,
        Components = 4,
        CSharp = 5
    }

    /// <summary>
    /// Structured, filterable, paginated UI Toolkit view replacing raw planned-actions plaintext dumps.
    /// Keeps all rows capped at 50 per page and builds detail panels lazily on expand so large plans stay responsive.
    /// </summary>
    internal sealed class PlannedActionsView : VisualElement
    {
        internal const int PageSize = 50;

        private readonly Action _onExportFullPreview;
        private readonly Button _allFilterButton;
        private readonly Button _localesFilterButton;
        private readonly Button _tablesFilterButton;
        private readonly Button _entriesFilterButton;
        private readonly Button _componentsFilterButton;
        private readonly Button _csharpFilterButton;

        private readonly Label _rangeLabel;
        private readonly Button _prevPageButton;
        private readonly Button _nextPageButton;
        private readonly Button _exportFullButton;
        private readonly VisualElement _rowsContainer;

        private readonly List<ActionItemRecord> _allItems = new List<ActionItemRecord>();
        private readonly List<ActionItemRecord> _filteredItems = new List<ActionItemRecord>();

        private MigrationPlan _plan;
        private PlannedActionCategory _activeCategory = PlannedActionCategory.All;
        private int _pageIndex;

        public PlannedActionsView(Action onExportFullPreview)
        {
            _onExportFullPreview = onExportFullPreview;
            name = "planned-actions-view";
            AddToClassList("locsuite-planned-actions-view");

            VisualElement filterBar = new VisualElement
            {
                name = "planned-action-filters"
            };
            filterBar.AddToClassList("locsuite-filter-bar");
            Add(filterBar);

            _allFilterButton = CreateFilterButton("filter-all-button", "All", PlannedActionCategory.All, filterBar);
            _localesFilterButton = CreateFilterButton("filter-locales-button", "Locales", PlannedActionCategory.Locales, filterBar);
            _tablesFilterButton = CreateFilterButton("filter-tables-button", "Tables", PlannedActionCategory.Tables, filterBar);
            _entriesFilterButton = CreateFilterButton("filter-entries-button", "Entries", PlannedActionCategory.Entries, filterBar);
            _componentsFilterButton = CreateFilterButton("filter-components-button", "Components", PlannedActionCategory.Components, filterBar);
            _csharpFilterButton = CreateFilterButton("filter-csharp-button", "C# references", PlannedActionCategory.CSharp, filterBar);

            VisualElement toolbar = new VisualElement
            {
                name = "planned-action-toolbar"
            };
            toolbar.AddToClassList("locsuite-pagination-bar");
            Add(toolbar);

            _rangeLabel = new Label("No preview plan loaded.")
            {
                name = "planned-action-range-label"
            };
            _rangeLabel.AddToClassList("locsuite-pagination-label");
            toolbar.Add(_rangeLabel);

            VisualElement pagerButtons = new VisualElement
            {
                name = "planned-action-pager-buttons"
            };
            pagerButtons.AddToClassList("locsuite-pagination-controls");
            toolbar.Add(pagerButtons);

            _exportFullButton = new Button(() => _onExportFullPreview?.Invoke())
            {
                name = "planned-action-export-button",
                text = "Export full preview"
            };
            _exportFullButton.AddToClassList("locsuite-secondary-button");
            _exportFullButton.AddToClassList("locsuite-compact-button");
            _exportFullButton.style.display = DisplayStyle.None;
            pagerButtons.Add(_exportFullButton);

            _prevPageButton = new Button(() => ChangePage(-1))
            {
                name = "planned-action-prev-button",
                text = "Previous"
            };
            _prevPageButton.AddToClassList("locsuite-secondary-button");
            _prevPageButton.AddToClassList("locsuite-compact-button");
            pagerButtons.Add(_prevPageButton);

            _nextPageButton = new Button(() => ChangePage(1))
            {
                name = "planned-action-next-button",
                text = "Next"
            };
            _nextPageButton.AddToClassList("locsuite-secondary-button");
            _nextPageButton.AddToClassList("locsuite-compact-button");
            pagerButtons.Add(_nextPageButton);

            _rowsContainer = new VisualElement
            {
                name = "planned-action-rows"
            };
            _rowsContainer.AddToClassList("locsuite-action-rows");
            Add(_rowsContainer);

            Clear();
        }

        public PlannedActionCategory ActiveCategory
        {
            get { return _activeCategory; }
        }

        public int CurrentPageIndex
        {
            get { return _pageIndex; }
        }

        public int TotalFilteredCount
        {
            get { return _filteredItems.Count; }
        }

        public void Populate(MigrationPlan plan)
        {
            _plan = plan;
            _allItems.Clear();

            if (plan != null)
            {
                CollectLocales(plan.Locales);
                CollectTables(plan.Tables);
                CollectEntries(plan.Entries);
                CollectComponents(plan.Components);
                CollectCSharpUsages(plan.CSharpUsages);
            }

            _pageIndex = 0;
            UpdateFilterCounts();
            RebuildFilteredAndRender();
        }

        public new void Clear()
        {
            _plan = null;
            _allItems.Clear();
            _filteredItems.Clear();
            _activeCategory = PlannedActionCategory.All;
            _pageIndex = 0;
            UpdateFilterCounts();
            RebuildFilteredAndRender();
        }

        public void SelectCategory(PlannedActionCategory category)
        {
            if (_activeCategory == category && _filteredItems.Count > 0)
            {
                return;
            }

            _activeCategory = category;
            _pageIndex = 0;
            RebuildFilteredAndRender();
        }

        private Button CreateFilterButton(
            string buttonName,
            string title,
            PlannedActionCategory category,
            VisualElement host)
        {
            Button button = new Button(() => SelectCategory(category))
            {
                name = buttonName,
                text = title + " (0)"
            };
            button.AddToClassList("locsuite-filter-pill");
            host.Add(button);
            return button;
        }

        private void ChangePage(int delta)
        {
            int totalPages = Math.Max(1, (_filteredItems.Count + PageSize - 1) / PageSize);
            int target = Math.Max(0, Math.Min(totalPages - 1, _pageIndex + delta));
            if (target == _pageIndex)
            {
                return;
            }

            _pageIndex = target;
            RenderCurrentPage();
        }

        private void UpdateFilterCounts()
        {
            int locales = _plan != null && _plan.Locales != null ? _plan.Locales.Count : 0;
            int tables = _plan != null && _plan.Tables != null ? _plan.Tables.Count : 0;
            int entries = _plan != null && _plan.Entries != null ? _plan.Entries.Count : 0;
            int components = _plan != null && _plan.Components != null ? _plan.Components.Count : 0;
            int csharp = _plan != null && _plan.CSharpUsages != null ? _plan.CSharpUsages.Count : 0;
            int total = locales + tables + entries + components + csharp;

            _allFilterButton.text = "All (" + FormatCount(total) + ")";
            _localesFilterButton.text = "Locales (" + FormatCount(locales) + ")";
            _tablesFilterButton.text = "Tables (" + FormatCount(tables) + ")";
            _entriesFilterButton.text = "Entries (" + FormatCount(entries) + ")";
            _componentsFilterButton.text = "Components (" + FormatCount(components) + ")";
            _csharpFilterButton.text = "C# references (" + FormatCount(csharp) + ")";
        }

        private void RebuildFilteredAndRender()
        {
            _filteredItems.Clear();
            for (int i = 0; i < _allItems.Count; i++)
            {
                ActionItemRecord item = _allItems[i];
                if (_activeCategory == PlannedActionCategory.All || item.Category == _activeCategory)
                {
                    _filteredItems.Add(item);
                }
            }

            UpdateFilterActiveClasses();
            RenderCurrentPage();
        }

        private void UpdateFilterActiveClasses()
        {
            _allFilterButton.EnableInClassList("locsuite-filter-pill-active", _activeCategory == PlannedActionCategory.All);
            _localesFilterButton.EnableInClassList("locsuite-filter-pill-active", _activeCategory == PlannedActionCategory.Locales);
            _tablesFilterButton.EnableInClassList("locsuite-filter-pill-active", _activeCategory == PlannedActionCategory.Tables);
            _entriesFilterButton.EnableInClassList("locsuite-filter-pill-active", _activeCategory == PlannedActionCategory.Entries);
            _componentsFilterButton.EnableInClassList("locsuite-filter-pill-active", _activeCategory == PlannedActionCategory.Components);
            _csharpFilterButton.EnableInClassList("locsuite-filter-pill-active", _activeCategory == PlannedActionCategory.CSharp);
        }

        private void RenderCurrentPage()
        {
            _rowsContainer.Clear();

            int total = _filteredItems.Count;
            int totalPages = Math.Max(1, (total + PageSize - 1) / PageSize);
            if (_pageIndex >= totalPages)
            {
                _pageIndex = totalPages - 1;
            }

            bool showPager = total > PageSize;
            _prevPageButton.style.display = showPager ? DisplayStyle.Flex : DisplayStyle.None;
            _nextPageButton.style.display = showPager ? DisplayStyle.Flex : DisplayStyle.None;
            _prevPageButton.SetEnabled(_pageIndex > 0);
            _nextPageButton.SetEnabled(_pageIndex + 1 < totalPages);
            _exportFullButton.style.display = showPager && _onExportFullPreview != null ? DisplayStyle.Flex : DisplayStyle.None;

            if (_plan == null)
            {
                _rangeLabel.text = "Run a dry-run preview to see planned actions.";
                Label empty = new Label("No preview plan yet.");
                empty.AddToClassList("locsuite-empty-label");
                _rowsContainer.Add(empty);
                return;
            }

            if (total == 0)
            {
                _rangeLabel.text = DescribeEmptyCategory(_activeCategory, _plan);
                Label empty = new Label(_rangeLabel.text);
                empty.AddToClassList("locsuite-empty-label");
                _rowsContainer.Add(empty);
                return;
            }

            int startIndex = _pageIndex * PageSize;
            int endExclusive = Math.Min(total, startIndex + PageSize);
            _rangeLabel.text = string.Format(
                CultureInfo.InvariantCulture,
                "Showing {0}-{1} of {2}",
                startIndex + 1,
                endExclusive,
                total);

            PlannedActionCategory? lastGroupCategory = null;
            for (int i = startIndex; i < endExclusive; i++)
            {
                ActionItemRecord item = _filteredItems[i];
                if (_activeCategory == PlannedActionCategory.All && lastGroupCategory != item.Category)
                {
                    lastGroupCategory = item.Category;
                    Label groupHeader = new Label(item.GroupHeading);
                    groupHeader.AddToClassList("locsuite-action-group-header");
                    _rowsContainer.Add(groupHeader);
                }

                _rowsContainer.Add(BuildActionRowElement(item));
            }
        }

        private static string DescribeEmptyCategory(PlannedActionCategory category, MigrationPlan plan)
        {
            if (category == PlannedActionCategory.Components &&
                plan.OptionsSnapshot != null &&
                !plan.OptionsSnapshot.ScanScenesAndPrefabs)
            {
                return "Component scanning is turned off. Enable 'Scan scenes and prefabs' in Source to plan component replacements.";
            }

            if (category == PlannedActionCategory.CSharp &&
                plan.OptionsSnapshot != null &&
                !plan.OptionsSnapshot.ScanCSharpScripts)
            {
                return "C# script scanning is turned off. Enable 'Scan C# scripts' in Source to check scripts for I2 API references.";
            }

            switch (category)
            {
                case PlannedActionCategory.Locales:
                    return "No locales were found in the reviewed sources.";
                case PlannedActionCategory.Tables:
                    return "No string table collections are planned.";
                case PlannedActionCategory.Entries:
                    return "No string entries are planned.";
                case PlannedActionCategory.Components:
                    return "None found. No I2 Localize components were detected in the scanned scenes and prefabs.";
                case PlannedActionCategory.CSharp:
                    return "None found. No I2 API references were detected in the scanned C# scripts.";
                default:
                    return "No actions planned.";
            }
        }

        private static VisualElement BuildActionRowElement(ActionItemRecord item)
        {
            VisualElement row = new VisualElement();
            row.AddToClassList("locsuite-action-row");

            VisualElement header = new VisualElement();
            header.AddToClassList("locsuite-action-row-header");
            row.Add(header);

            Label badge = new Label(item.BadgeText);
            badge.AddToClassList("locsuite-action-badge");
            if (!string.IsNullOrEmpty(item.BadgeToneClass))
            {
                badge.AddToClassList(item.BadgeToneClass);
            }
            header.Add(badge);

            Label targetLabel = new Label(item.PrimaryTarget);
            targetLabel.AddToClassList("locsuite-action-target");
            header.Add(targetLabel);

            if (!string.IsNullOrEmpty(item.ContextText))
            {
                Label contextLabel = new Label(item.ContextText);
                contextLabel.AddToClassList("locsuite-action-context");
                header.Add(contextLabel);
            }

            if (item.IsSmart)
            {
                Label smartBadge = new Label("Smart String");
                smartBadge.AddToClassList("locsuite-field-badge");
                smartBadge.AddToClassList("locsuite-field-badge-scope");
                header.Add(smartBadge);
            }

            VisualElement detailsPanel = null;
            if (item.HasDetails)
            {
                detailsPanel = new VisualElement();
                detailsPanel.AddToClassList("locsuite-action-details-panel");
                detailsPanel.style.display = DisplayStyle.None;

                bool built = false;
                Button detailsButton = null;
                detailsButton = new Button(() =>
                {
                    bool opening = detailsPanel.style.display == DisplayStyle.None;
                    if (opening && !built)
                    {
                        PopulateDetailsPanel(detailsPanel, item);
                        built = true;
                    }

                    detailsPanel.style.display = opening ? DisplayStyle.Flex : DisplayStyle.None;
                    if (detailsButton != null)
                    {
                        detailsButton.text = opening ? "Hide details" : "Details";
                    }
                })
                {
                    text = "Details"
                };
                detailsButton.AddToClassList("locsuite-secondary-button");
                detailsButton.AddToClassList("locsuite-action-details-toggle");
                header.Add(detailsButton);
            }

            if (!string.IsNullOrEmpty(item.PreviewText))
            {
                Label previewLabel = new Label(item.PreviewText);
                previewLabel.AddToClassList("locsuite-action-preview");
                if (item.IsMutedPreview)
                {
                    previewLabel.AddToClassList("locsuite-action-preview-muted");
                }
                row.Add(previewLabel);
            }

            if (detailsPanel != null)
            {
                row.Add(detailsPanel);
            }

            return row;
        }

        private static void PopulateDetailsPanel(VisualElement panel, ActionItemRecord item)
        {
            if (item.Entry != null)
            {
                PlannedEntryAction e = item.Entry;
                bool valueChanged = !string.Equals(e.OriginalValue ?? string.Empty, e.ConvertedValue ?? string.Empty, StringComparison.Ordinal);
                if (valueChanged || !string.IsNullOrEmpty(e.OriginalValue))
                {
                    AddDetailLine(panel, "I2 source", string.IsNullOrEmpty(e.OriginalValue) ? "Empty translation" : e.OriginalValue);
                }

                if (valueChanged)
                {
                    AddDetailLine(panel, "Proposed Unity value", string.IsNullOrEmpty(e.ConvertedValue) ? "Empty translation" : e.ConvertedValue);
                }

                AddDetailLine(panel, "Term type", FormatTermType(e.TermType));
                if (e.IsSmart)
                {
                    AddDetailLine(panel, "Smart String", "Yes — uses Unity Smart String placeholders");
                }

                if (!string.IsNullOrEmpty(e.Description))
                {
                    AddDetailLine(panel, "Description", e.Description);
                }

                return;
            }

            if (item.Locale != null)
            {
                PlannedLocaleAction l = item.Locale;
                AddDetailLine(panel, "I2 language", string.IsNullOrEmpty(l.SourceName) ? "(unnamed)" : l.SourceName);
                AddDetailLine(panel, "I2 code", string.IsNullOrEmpty(l.SourceCode) ? "(none)" : l.SourceCode);
                AddDetailLine(panel, "Unity locale", string.IsNullOrEmpty(l.ResolvedLocaleCode) ? "(unmapped)" : l.ResolvedLocaleCode);
                if (!string.IsNullOrEmpty(l.AssetPath))
                {
                    AddDetailLine(panel, "Locale asset", l.AssetPath);
                }

                return;
            }

            if (item.Table != null)
            {
                PlannedTableAction t = item.Table;
                if (!string.IsNullOrEmpty(t.AssetPath))
                {
                    AddDetailLine(panel, "Collection asset", t.AssetPath);
                }

                return;
            }

            if (item.Component != null)
            {
                PlannedComponentAction c = item.Component;
                if (!string.IsNullOrEmpty(c.PrimaryTerm))
                {
                    AddDetailLine(panel, "Primary I2 term", c.PrimaryTerm);
                }

                if (!string.IsNullOrEmpty(c.SecondaryTerm))
                {
                    AddDetailLine(panel, "Secondary I2 term", c.SecondaryTerm);
                }

                if (!string.IsNullOrEmpty(c.TargetTableName) || !string.IsNullOrEmpty(c.TargetEntryKey))
                {
                    AddDetailLine(panel, "Target entry", DisplayValue(c.TargetTableName) + " / " + DisplayValue(c.TargetEntryKey));
                }

                if (c.TargetLocalizerType != LocalizerComponentKind.None)
                {
                    AddDetailLine(panel, "Unity component", FormatLocalizerType(c.TargetLocalizerType));
                }

                if (!string.IsNullOrEmpty(c.Notes))
                {
                    AddDetailLine(panel, "Notes", c.Notes);
                }

                return;
            }

            if (item.CSharpUsage != null)
            {
                PlannedCSharpUsage u = item.CSharpUsage;
                if (!string.IsNullOrEmpty(u.LineSnippet))
                {
                    AddDetailLine(panel, "Code snippet", u.LineSnippet);
                }

                if (!string.IsNullOrEmpty(u.Suggestion))
                {
                    AddDetailLine(panel, "Suggested replacement", u.Suggestion);
                }
            }
        }

        private static void AddDetailLine(VisualElement panel, string key, string value)
        {
            Label line = new Label(key + ": " + value);
            line.AddToClassList("locsuite-action-detail-line");
            panel.Add(line);
        }

        private void CollectLocales(List<PlannedLocaleAction> locales)
        {
            if (locales == null)
            {
                return;
            }

            for (int i = 0; i < locales.Count; i++)
            {
                PlannedLocaleAction l = locales[i];
                if (l == null)
                {
                    continue;
                }

                string badgeText;
                string tone;
                string preview;
                switch (l.Action)
                {
                    case LocaleActionKind.Create:
                        badgeText = "Create";
                        tone = "locsuite-badge-tone-create";
                        preview = !string.IsNullOrEmpty(l.AssetPath) ? l.AssetPath : "Creates a new Unity Locale asset";
                        break;
                    case LocaleActionKind.Reuse:
                        badgeText = "Reuse";
                        tone = "locsuite-badge-tone-neutral";
                        preview = !string.IsNullOrEmpty(l.AssetPath) ? l.AssetPath : "Reuses existing Unity Locale asset";
                        break;
                    case LocaleActionKind.SkipDisabled:
                        badgeText = "Skip";
                        tone = "locsuite-badge-tone-skip";
                        preview = "Language is marked disabled in I2";
                        break;
                    case LocaleActionKind.Unmapped:
                        badgeText = "Manual review";
                        tone = "locsuite-badge-tone-warn";
                        preview = "Choose a Unity locale using Locale code overrides in Advanced settings";
                        break;
                    default:
                        badgeText = l.Action.ToString();
                        tone = "locsuite-badge-tone-neutral";
                        preview = l.AssetPath;
                        break;
                }

                string sourceCode = string.IsNullOrEmpty(l.SourceCode) ? "no code" : l.SourceCode;
                string targetCode = string.IsNullOrEmpty(l.ResolvedLocaleCode) ? "unmapped" : l.ResolvedLocaleCode;
                _allItems.Add(new ActionItemRecord
                {
                    Category = PlannedActionCategory.Locales,
                    GroupHeading = "LOCALES",
                    BadgeText = badgeText,
                    BadgeToneClass = tone,
                    PrimaryTarget = DisplayValue(l.SourceName),
                    ContextText = sourceCode + " to " + targetCode,
                    PreviewText = preview,
                    IsMutedPreview = l.Action == LocaleActionKind.SkipDisabled,
                    HasDetails = true,
                    Locale = l
                });
            }
        }

        private void CollectTables(List<PlannedTableAction> tables)
        {
            if (tables == null)
            {
                return;
            }

            for (int i = 0; i < tables.Count; i++)
            {
                PlannedTableAction t = tables[i];
                if (t == null)
                {
                    continue;
                }

                bool isCreate = t.Action == TableActionKind.Create;
                _allItems.Add(new ActionItemRecord
                {
                    Category = PlannedActionCategory.Tables,
                    GroupHeading = "TABLES",
                    BadgeText = isCreate ? "Create" : "Reuse",
                    BadgeToneClass = isCreate ? "locsuite-badge-tone-create" : "locsuite-badge-tone-neutral",
                    PrimaryTarget = DisplayValue(t.TableName),
                    ContextText = "String table collection",
                    PreviewText = !string.IsNullOrEmpty(t.AssetPath)
                        ? t.AssetPath
                        : isCreate
                            ? "New string table collection"
                            : "Reuses existing collection",
                    HasDetails = !string.IsNullOrEmpty(t.AssetPath),
                    Table = t
                });
            }
        }

        private void CollectEntries(List<PlannedEntryAction> entries)
        {
            if (entries == null)
            {
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                PlannedEntryAction e = entries[i];
                if (e == null)
                {
                    continue;
                }

                string badgeText;
                string tone;
                string preview;
                bool muted = false;

                switch (e.Action)
                {
                    case EntryActionKind.Add:
                        badgeText = "Add";
                        tone = "locsuite-badge-tone-create";
                        preview = string.IsNullOrEmpty(e.ConvertedValue) ? "Empty translation" : CleanSingleLine(e.ConvertedValue);
                        muted = string.IsNullOrEmpty(e.ConvertedValue);
                        break;
                    case EntryActionKind.Update:
                        badgeText = "Update";
                        tone = "locsuite-badge-tone-update";
                        preview = string.IsNullOrEmpty(e.ConvertedValue) ? "Empty translation" : CleanSingleLine(e.ConvertedValue);
                        muted = string.IsNullOrEmpty(e.ConvertedValue);
                        break;
                    case EntryActionKind.SkipExisting:
                        badgeText = "Keep existing";
                        tone = "locsuite-badge-tone-neutral";
                        preview = string.IsNullOrEmpty(e.ConvertedValue)
                            ? "Existing Unity entry kept untouched"
                            : "Existing Unity entry kept · I2 value: " + CleanSingleLine(e.ConvertedValue);
                        muted = true;
                        break;
                    case EntryActionKind.Unchanged:
                        badgeText = "Unchanged";
                        tone = "locsuite-badge-tone-neutral";
                        preview = string.IsNullOrEmpty(e.ConvertedValue) ? "Empty translation" : CleanSingleLine(e.ConvertedValue);
                        muted = true;
                        break;
                    case EntryActionKind.SkipUnsupportedType:
                        badgeText = "Skip";
                        tone = "locsuite-badge-tone-skip";
                        preview = FormatTermType(e.TermType) + " assets need manual migration.";
                        muted = true;
                        break;
                    case EntryActionKind.SkipManualReview:
                        badgeText = "Manual review";
                        tone = "locsuite-badge-tone-warn";
                        preview = "Skipped · plural review required (manual conversion needed).";
                        break;
                    default:
                        badgeText = e.Action.ToString();
                        tone = "locsuite-badge-tone-neutral";
                        preview = CleanSingleLine(e.ConvertedValue);
                        break;
                }

                bool hasDetails = e.IsSmart ||
                                  !string.IsNullOrEmpty(e.Description) ||
                                  e.TermType != I2TermType.Text ||
                                  e.Action == EntryActionKind.SkipManualReview ||
                                  !string.Equals(e.OriginalValue ?? string.Empty, e.ConvertedValue ?? string.Empty, StringComparison.Ordinal);

                _allItems.Add(new ActionItemRecord
                {
                    Category = PlannedActionCategory.Entries,
                    GroupHeading = "ENTRIES",
                    BadgeText = badgeText,
                    BadgeToneClass = tone,
                    PrimaryTarget = DisplayValue(e.EntryKey),
                    ContextText = DisplayValue(e.TableName) + " · " + DisplayValue(e.LocaleCode),
                    PreviewText = preview,
                    IsMutedPreview = muted,
                    IsSmart = e.IsSmart,
                    HasDetails = hasDetails,
                    Entry = e
                });
            }
        }

        private void CollectComponents(List<PlannedComponentAction> components)
        {
            if (components == null)
            {
                return;
            }

            for (int i = 0; i < components.Count; i++)
            {
                PlannedComponentAction c = components[i];
                if (c == null)
                {
                    continue;
                }

                string badgeText;
                string tone;
                string preview;
                bool muted = false;

                switch (c.Action)
                {
                    case ComponentActionKind.Migrate:
                        badgeText = "Migrate";
                        tone = "locsuite-badge-tone-create";
                        preview = "Wire " + FormatLocalizerType(c.TargetLocalizerType) + " to " +
                                  DisplayValue(c.TargetTableName) + " / " + DisplayValue(c.TargetEntryKey);
                        break;
                    case ComponentActionKind.AlreadyMigrated:
                        badgeText = "Already migrated";
                        tone = "locsuite-badge-tone-neutral";
                        preview = "Already uses Unity Localization";
                        muted = true;
                        break;
                    case ComponentActionKind.SkipManualReview:
                        badgeText = "Manual review";
                        tone = "locsuite-badge-tone-warn";
                        preview = !string.IsNullOrEmpty(c.Notes) ? c.Notes : "Component needs manual review.";
                        break;
                    default:
                        badgeText = c.Action.ToString();
                        tone = "locsuite-badge-tone-neutral";
                        preview = c.Notes;
                        break;
                }

                string kind = string.IsNullOrEmpty(c.AssetKind) ? "Asset" : c.AssetKind;
                _allItems.Add(new ActionItemRecord
                {
                    Category = PlannedActionCategory.Components,
                    GroupHeading = "COMPONENTS",
                    BadgeText = badgeText,
                    BadgeToneClass = tone,
                    PrimaryTarget = DisplayValue(c.HierarchyPath),
                    ContextText = kind + " · " + DisplayValue(c.AssetPath),
                    PreviewText = preview,
                    IsMutedPreview = muted,
                    HasDetails = true,
                    Component = c
                });
            }
        }

        private void CollectCSharpUsages(List<PlannedCSharpUsage> usages)
        {
            if (usages == null)
            {
                return;
            }

            for (int i = 0; i < usages.Count; i++)
            {
                PlannedCSharpUsage u = usages[i];
                if (u == null)
                {
                    continue;
                }

                _allItems.Add(new ActionItemRecord
                {
                    Category = PlannedActionCategory.CSharp,
                    GroupHeading = "C# REFERENCES",
                    BadgeText = "Manual review",
                    BadgeToneClass = "locsuite-badge-tone-warn",
                    PrimaryTarget = DisplayValue(u.Symbol),
                    ContextText = DisplayValue(u.AssetPath) + " : " + FormatCount(u.LineNumber),
                    PreviewText = "Edit this script manually.",
                    HasDetails = !string.IsNullOrEmpty(u.LineSnippet) || !string.IsNullOrEmpty(u.Suggestion),
                    CSharpUsage = u
                });
            }
        }

        private static string FormatTermType(I2TermType termType)
        {
            switch (termType)
            {
                case I2TermType.Text:
                    return "Text";
                case I2TermType.Font:
                    return "Font";
                case I2TermType.Texture:
                    return "Texture";
                case I2TermType.AudioClip:
                    return "AudioClip";
                case I2TermType.GameObject:
                    return "Prefab / GameObject";
                case I2TermType.Sprite:
                    return "Sprite";
                case I2TermType.Material:
                    return "Material";
                case I2TermType.Child:
                    return "Child object";
                case I2TermType.Mesh:
                    return "Mesh";
                case I2TermType.TextMeshPFont:
                    return "TextMeshPro Font";
                case I2TermType.Object:
                    return "Unity Object";
                default:
                    return termType.ToString();
            }
        }

        private static string FormatLocalizerType(LocalizerComponentKind kind)
        {
            switch (kind)
            {
                case LocalizerComponentKind.LocalizeStringEvent:
                    return "LocalizeStringEvent";
                case LocalizerComponentKind.LocalizeSpriteEvent:
                    return "LocalizeSpriteEvent";
                default:
                    return "Unity localizer";
            }
        }

        private static string CleanSingleLine(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
        }

        private static string DisplayValue(string value)
        {
            return string.IsNullOrEmpty(value) ? "(none)" : value;
        }

        private static string FormatCount(int count)
        {
            return count.ToString(CultureInfo.InvariantCulture);
        }

        private sealed class ActionItemRecord
        {
            public PlannedActionCategory Category;
            public string GroupHeading = string.Empty;
            public string BadgeText = string.Empty;
            public string BadgeToneClass = string.Empty;
            public string PrimaryTarget = string.Empty;
            public string ContextText = string.Empty;
            public string PreviewText = string.Empty;
            public bool IsMutedPreview;
            public bool IsSmart;
            public bool HasDetails;
            public PlannedLocaleAction Locale;
            public PlannedTableAction Table;
            public PlannedEntryAction Entry;
            public PlannedComponentAction Component;
            public PlannedCSharpUsage CSharpUsage;
        }
    }
}
