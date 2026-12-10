using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LocSuite.I2Migrator.Editor.Execution;
using LocSuite.I2Migrator.Editor.Model;
using UnityEditor;
using UnityEditor.Localization;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace LocSuite.I2Migrator.Editor.UI
{
    /// <summary>
    /// Editor window for reviewing and applying an I2 Localization migration. The window keeps
    /// dry-run review explicit: changing sources or migration inputs makes the reviewed plan stale.
    /// </summary>
    public sealed class I2MigratorWindow : EditorWindow
    {
        private const string DarkThemeClass = "locsuite-theme-dark";
        private const string LightThemeClass = "locsuite-theme-light";
        private const string ActiveStepClass = "locsuite-step-pill-active";
        private const string ReadyBadgeClass = "locsuite-badge-ready";
        private const string StaleBadgeClass = "locsuite-badge-stale";
        private const string SuccessBadgeClass = "locsuite-badge-success";
        private const string WarningBadgeClass = "locsuite-badge-warning";
        private const string ErrorBadgeClass = "locsuite-badge-error";
        private const string ExportReportsDisabledReason = "Run a dry-run preview before exporting reports.";
        private const string SourceFileFilter = "asset,prefab,unity,csv,tsv,txt";
        private const int MaxVisibleReviewItems = 50;

        private static readonly string[] StepButtonNames =
        {
            "step-source-button",
            "step-preview-button",
            "step-migrate-button",
            "step-report-button"
        };

        private static readonly string[] StepPanelNames =
        {
            "source-step-panel",
            "preview-step-panel",
            "migrate-step-panel",
            "report-step-panel"
        };

        private static bool IsSupportedSourceExtension(string extension)
        {
            if (string.IsNullOrEmpty(extension))
            {
                return false;
            }

            switch (extension.ToLowerInvariant())
            {
                case ".asset":
                case ".prefab":
                case ".unity":
                case ".csv":
                case ".tsv":
                case ".txt":
                    return true;
                default:
                    return false;
            }
        }

        private readonly List<string> _sourcePaths = new List<string>();
        private readonly List<string> _discoveredSources = new List<string>();
        private readonly List<LocaleOverrideEntry> _localeOverrides = new List<LocaleOverrideEntry>();
        private readonly List<string> _inputValidationErrors = new List<string>();

        private VisualElement _rootContainer;
        private ScrollView _sourceListScroll;
        private VisualElement _sourceListContainer;
        private VisualElement _sourceDiscoveredContainer;
        private VisualElement _localeOverridesContainer;
        private Label _sourceEmptyLabel;
        private Label _sourceAddedFeedbackLabel;
        private Button _findSourcesButton;
        private PathPickerRow _sourcePathPicker;
        private PathPickerRow _outputDirectoryPicker;
        private PathPickerRow _reportDirectoryPicker;
        private PathPickerRow _assetSearchRootsPicker;
        private ObjectField _sourceAssetObjectField;
        private TextField _manualSourcePathField;
        private TextField _outputDirectoryField;
        private TextField _reportOutputDirectoryField;
        private DropdownField _splitStrategyField;
        private TextField _defaultTableNameField;
        private TextField _customTableRegexField;
        private TextField _assetSearchRootsField;
        private Toggle _convertParametersToggle;
        private Toggle _preserveExistingToggle;
        private Toggle _removeI2ComponentsToggle;
        private Label _removeI2Warning;
        private Toggle _includeDisabledLanguagesToggle;
        private Toggle _scanScenesPrefabsToggle;
        private Toggle _scanCSharpScriptsToggle;
        private TextField _newI2CodeField;
        private TextField _newUnityCodeField;
        private ScrollView _previewStepScroll;
        private VisualElement _plannedActionsCard;
        private VisualElement _previewReviewCard;
        private Label _previewReviewCountLabel;
        private VisualElement _previewReviewList;
        private VisualElement _previewStateBanner;
        private Label _previewStateTitle;
        private Label _previewStateDetails;
        private Button _previewJumpReviewButton;
        private Button _previewBannerRerunButton;
        private Button _previewBannerAddSourceButton;
        private SummaryStripView _previewSummaryStrip;
        private PlannedActionsView _plannedActionsView;
        private Label _previewFreshnessBadge;
        private Label _previewFreshnessDetails;
        private Button _applyReviewedPlanButton;
        private VisualElement _migrateBodyContainer;
        private SummaryStripView _migrateSummaryStrip;
        private Label _migratePlanSummaryText;
        private Label _migrateDestructiveIndicator;
        private Label _migrateManualReviewReminder;
        private VisualElement _migrateStaleWarning;
        private Label _migrateStaleTitle;
        private Label _migrateStaleDetails;
        private Label _reportStatusBadge;
        private Label _reportOutcomeHeadline;
        private Label _reportSummaryText;
        private Label _reportErrorsText;
        private Label _reportPathsText;
        private VisualElement _reportErrorBanner;
        private Foldout _reportReviewedPlanFoldout;
        private SummaryStripView _reportPlanSummaryStrip;
        private VisualElement _reportReviewCard;
        private Label _reportReviewCountLabel;
        private VisualElement _reportReviewList;
        private Button _exportReportsButton;
        private Button _revealReportFolderButton;
        private Label _exportStatusLabel;
        private Button _sourceNextPreviewButton;
        private Button _previewNextMigrateButton;
        private Label _sourceNextStatusLabel;
        private Label _previewNextStatusLabel;
        private Button _clearSourcesButton;

        private MigrationResult _lastDryRunResult;
        private MigrationResult _lastExecutionResult;
        private MigrationResult _activeResult;
        private MigrationPlan _activePlan;
        private List<string> _lastPreviewSources = new List<string>();
        private List<WorkspaceFingerprint> _lastPreviewWorkspaceFingerprints = new List<WorkspaceFingerprint>();
        private string _previewFreshnessFailureReason = string.Empty;
        private int _activeStepIndex;
        private string _sourceInputError = string.Empty;
        private string _sourceAddedFeedback = string.Empty;
        private string _outputPickerError = string.Empty;
        private string _reportPickerError = string.Empty;
        private string _assetRootsPickerError = string.Empty;
        private string _writtenReportDirectory = string.Empty;
        private bool _hasSearchedSources;

        /// <summary>Test hook for file dialogs. Returning null or empty means the user cancelled.</summary>
        internal Func<string, string, string, string> OpenFilePanelHandler = EditorUtility.OpenFilePanel;

        /// <summary>Test hook for folder dialogs. Returning null or empty means the user cancelled.</summary>
        internal Func<string, string, string, string> OpenFolderPanelHandler = EditorUtility.OpenFolderPanel;

        /// <summary>Zero-based active workflow step: Source, Preview, Migrate, or Report.</summary>
        public int ActiveStepIndex
        {
            get
            {
                return _activeStepIndex;
            }
        }

        /// <summary>Ordered source paths exactly as they will be passed to the migration engine.</summary>
        public IReadOnlyList<string> SourcePaths
        {
            get
            {
                return _sourcePaths;
            }
        }

        public VisualElement RootContainer
        {
            get
            {
                return _rootContainer;
            }
        }

        public Button RunDryRunButton
        {
            get
            {
                return rootVisualElement != null ? rootVisualElement.Q<Button>("run-dry-run-button") : null;
            }
        }

        public Button ApplyReviewedPlanButton
        {
            get
            {
                return _applyReviewedPlanButton;
            }
        }

        public MigrationResult LastDryRunResult
        {
            get
            {
                return _lastDryRunResult;
            }
        }

        public MigrationResult LastExecutionResult
        {
            get
            {
                return _lastExecutionResult;
            }
        }

        public VisualTreeAsset LoadedVisualTree { get; private set; }

        public StyleSheet LoadedStyleSheet { get; private set; }

        public string LastExportedJsonPath { get; private set; } = string.Empty;

        public string LastExportedMarkdownPath { get; private set; } = string.Empty;

        public string LastExportError { get; private set; } = string.Empty;

        [MenuItem("Window/LocSuite/I2 Migrator")]
        public static void Open()
        {
            I2MigratorWindow window = GetWindow<I2MigratorWindow>("LocSuite I2 Migrator");
            window.minSize = new Vector2(540f, 500f);
            window.Show();
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();

            VisualTreeAsset visualTree = LoadRelativeAsset<VisualTreeAsset>("I2MigratorWindow.uxml");
            StyleSheet styleSheet = LoadRelativeAsset<StyleSheet>("I2MigratorWindow.uss");
            LoadedVisualTree = visualTree;
            LoadedStyleSheet = styleSheet;
            if (styleSheet != null)
            {
                rootVisualElement.styleSheets.Add(styleSheet);
            }

            if (visualTree == null)
            {
                rootVisualElement.Add(new Label("Could not load I2MigratorWindow.uxml."));
                return;
            }

            visualTree.CloneTree(rootVisualElement);
            _rootContainer = rootVisualElement.Q<VisualElement>("locsuite-root");
            if (_rootContainer == null)
            {
                rootVisualElement.Add(new Label("I2MigratorWindow.uxml does not contain the locsuite-root element."));
                return;
            }

            ApplyTheme();
            BuildSharedControls();
            CacheElements();
            ConfigureStaticControls();
            WireCallbacks();
            ResetLocaleOverridesToDefaults();
            RebuildSourceList();
            RebuildLocaleOverrideRows();
            RebuildDiscoveredSources();
            UpdateSplitStrategyVisibility();
            UpdateRemoveI2Warning();
            UpdatePreviewPanel(null);
            UpdateReportPanel(null);
            SetStep(0);
            RefreshWorkflowState();
        }

        private void OnFocus()
        {
            RefreshWorkflowState();
        }

        /// <summary>
        /// Builds the current options from the controls. The returned object is independent, so a
        /// later edit never mutates an options instance already handed to the migration engine.
        /// </summary>
        public MigrationOptions BuildCurrentOptions()
        {
            return new MigrationOptions
            {
                OutputDirectory = _outputDirectoryField != null ? _outputDirectoryField.value.Trim() : "Assets/Localization",
                ReportOutputDirectory = _reportOutputDirectoryField != null ? _reportOutputDirectoryField.value.Trim() : string.Empty,
                SplitStrategy = ParseSplitStrategy(_splitStrategyField != null ? _splitStrategyField.value : null),
                DefaultTableName = _defaultTableNameField != null ? _defaultTableNameField.value.Trim() : "Localization",
                CustomTableRegex = _customTableRegexField != null ? _customTableRegexField.value.Trim() : "^([^/]+)/(.+)$",
                LocaleCodeOverrides = BuildLocaleOverrideDictionary(),
                ConvertParametersToSmartStrings = _convertParametersToggle == null || _convertParametersToggle.value,
                PreserveExistingEntriesOnRerun = _preserveExistingToggle == null || _preserveExistingToggle.value,
                RemoveI2ComponentsAfterMigration = _removeI2ComponentsToggle != null && _removeI2ComponentsToggle.value,
                IncludeDisabledLanguages = _includeDisabledLanguagesToggle != null && _includeDisabledLanguagesToggle.value,
                ScanScenesAndPrefabs = _scanScenesPrefabsToggle == null || _scanScenesPrefabsToggle.value,
                ScanCSharpScripts = _scanCSharpScriptsToggle == null || _scanCSharpScriptsToggle.value,
                AssetSearchRoots = ParseAssetSearchRoots(_assetSearchRootsField != null ? _assetSearchRootsField.value : "Assets")
            };
        }

        /// <summary>Adds a source path if it is valid, non-empty, and not already present.</summary>
        public bool AddSourcePathForTests(string sourcePath)
        {
            return AddSourcePath(sourcePath);
        }

        /// <summary>Removes a source path and returns whether it existed.</summary>
        public bool RemoveSourcePathForTests(string sourcePath)
        {
            if (string.IsNullOrEmpty(sourcePath))
            {
                return false;
            }

            string normalized = sourcePath.Trim().Replace('\\', '/');
            int index = _sourcePaths.IndexOf(normalized);
            if (index < 0)
            {
                index = _sourcePaths.IndexOf(sourcePath);
            }

            if (index < 0)
            {
                return false;
            }

            _sourcePaths.RemoveAt(index);
            RebuildSourceList();
            RefreshWorkflowState();
            return true;
        }

        /// <summary>
        /// True only when a successful preview still matches the exact sources, on-disk source
        /// file contents, and plan-affecting options.
        /// </summary>
        public bool IsPreviewCurrent()
        {
            _previewFreshnessFailureReason = string.Empty;
            if (_lastDryRunResult == null ||
                !_lastDryRunResult.Succeeded ||
                _lastDryRunResult.Plan == null)
            {
                _previewFreshnessFailureReason = "No successful dry-run preview has been reviewed yet.";
                return false;
            }

            if (_lastPreviewSources.Count != _sourcePaths.Count)
            {
                _previewFreshnessFailureReason = "The ordered I2 source list changed after the preview.";
                return false;
            }

            for (int i = 0; i < _sourcePaths.Count; i++)
            {
                if (!string.Equals(_lastPreviewSources[i], _sourcePaths[i], StringComparison.Ordinal))
                {
                    _previewFreshnessFailureReason = "The ordered I2 source list changed after the preview.";
                    return false;
                }
            }

            if (!MigrationPlanner.AreOptionsEquivalent(_lastDryRunResult.Plan.OptionsSnapshot, BuildCurrentOptions()))
            {
                _previewFreshnessFailureReason = "A plan-affecting option changed after the preview.";
                return false;
            }

            List<WorkspaceFingerprint> currentFingerprints = CaptureWorkspaceFingerprintsWithOrderedSources(_lastDryRunResult.Plan, BuildCurrentOptions());
            string workspaceMismatch;
            if (!WorkspaceFingerprintsMatch(_lastPreviewWorkspaceFingerprints, currentFingerprints, out workspaceMismatch))
            {
                _previewFreshnessFailureReason = workspaceMismatch;
                return false;
            }

            return true;
        }

        /// <summary>Runs the strictly read-only dry-run preview and stores its exact source order and content hashes.</summary>
        public void RunDryRunPreview()
        {
            MigrationResult result;
            if (_sourcePaths.Count == 0)
            {
                result = new MigrationResult
                {
                    DryRun = true,
                    Succeeded = false,
                    Errors = { "Add at least one I2 source before running a preview." }
                };
            }
            else
            {
                try
                {
                    result = MigrationEngine.RunDryRun(_sourcePaths, BuildCurrentOptions());
                }
                catch (Exception ex)
                {
                    result = new MigrationResult
                    {
                        DryRun = true,
                        Succeeded = false,
                        Errors = { ex.GetType().Name + ": " + ex.Message }
                    };
                }
            }

            _lastDryRunResult = result;
            _activeResult = result;
            _activePlan = result.Plan;
            _writtenReportDirectory = string.Empty;
            LastExportedJsonPath = string.Empty;
            LastExportedMarkdownPath = string.Empty;
            LastExportError = string.Empty;
            _lastPreviewSources = result.Succeeded
                ? new List<string>(_sourcePaths)
                : new List<string>();
            _lastPreviewWorkspaceFingerprints = result.Succeeded
                ? CaptureWorkspaceFingerprintsWithOrderedSources(result.Plan, result.Plan.OptionsSnapshot)
                : new List<WorkspaceFingerprint>();

            UpdatePreviewPanel(result);
            UpdateReportPanel(result);
            RefreshWorkflowState();
        }

        /// <summary>Applies the exact reviewed plan when, and only when, the preview is current.</summary>
        public void ApplyReviewedPlan()
        {
            if (!IsPreviewCurrent())
            {
                RefreshWorkflowState();
                return;
            }

            MigrationResult result;
            try
            {
                result = MigrationEngine.Execute(_sourcePaths, BuildCurrentOptions(), _lastDryRunResult.Plan);
            }
            catch (Exception ex)
            {
                result = new MigrationResult
                {
                    DryRun = false,
                    Succeeded = false,
                    Plan = _lastDryRunResult.Plan,
                    Errors = { ex.GetType().Name + ": " + ex.Message }
                };
            }

            _lastExecutionResult = result;
            _activeResult = result;
            _activePlan = result.Plan != null ? result.Plan : _lastDryRunResult.Plan;
            UpdateWrittenReportPathsFromResult(result);
            LastExportError = string.Empty;
            UpdateReportPanel(result);
            SetStep(3);
            RefreshWorkflowState();
        }

        /// <summary>Exports reports for the newest preview or execution shown in the Report step.</summary>
        public bool ExportReports()
        {
            LastExportError = string.Empty;
            if (_activePlan == null)
            {
                LastExportError = ExportReportsDisabledReason;
                UpdateExportStatus();
                return false;
            }

            string reportDirectory = ResolveReportDirectory();
            try
            {
                ReportExporter.WriteReports(reportDirectory, _activePlan, _activeResult);
                LastExportedJsonPath = Path.Combine(reportDirectory, ReportExporter.JsonReportFileName);
                LastExportedMarkdownPath = Path.Combine(reportDirectory, ReportExporter.MarkdownReportFileName);
                _writtenReportDirectory = reportDirectory;
                if (_activeResult != null)
                {
                    _activeResult.JsonReportPath = LastExportedJsonPath;
                    _activeResult.MarkdownReportPath = LastExportedMarkdownPath;
                }

                UpdateReportPanel(_activeResult);
                RefreshWorkflowState();
                return true;
            }
            catch (Exception ex)
            {
                LastExportError = ex.GetType().Name + ": " + ex.Message;
                UpdateExportStatus();
                return false;
            }
        }

        /// <summary>Returns the full folder path used for report exports.</summary>
        public string ResolveReportDirectory()
        {
            string configured = _reportOutputDirectoryField != null ? _reportOutputDirectoryField.value.Trim() : string.Empty;
            if (string.IsNullOrEmpty(configured))
            {
                configured = Path.Combine(Path.GetTempPath(), "LocSuiteI2MigratorReports");
            }

            if (Path.IsPathRooted(configured))
            {
                return Path.GetFullPath(configured);
            }

            return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), configured.Replace('/', Path.DirectorySeparatorChar)));
        }

        private void UpdateWrittenReportPathsFromResult(MigrationResult result)
        {
            if (result != null &&
                (!string.IsNullOrEmpty(result.JsonReportPath) || !string.IsNullOrEmpty(result.MarkdownReportPath)))
            {
                LastExportedJsonPath = result.JsonReportPath ?? string.Empty;
                LastExportedMarkdownPath = result.MarkdownReportPath ?? string.Empty;
                string sample = !string.IsNullOrEmpty(LastExportedJsonPath) ? LastExportedJsonPath : LastExportedMarkdownPath;
                _writtenReportDirectory = Path.GetDirectoryName(sample) ?? string.Empty;
            }
            else
            {
                _writtenReportDirectory = string.Empty;
                LastExportedJsonPath = string.Empty;
                LastExportedMarkdownPath = string.Empty;
            }
        }

        private bool HasWrittenReportFiles()
        {
            return (!string.IsNullOrEmpty(LastExportedJsonPath) || !string.IsNullOrEmpty(LastExportedMarkdownPath)) &&
                   !string.IsNullOrEmpty(_writtenReportDirectory) &&
                   Directory.Exists(_writtenReportDirectory);
        }

        public void SetStepForTests(int stepIndex)
        {
            SetStep(stepIndex);
        }

        /// <summary>
        /// Re-evaluates preview freshness. Interactive edits already call this through UI callbacks;
        /// offscreen batchmode tests use it after assigning control values without a panel.
        /// </summary>
        public void RefreshWorkflowStateForTests()
        {
            HandleOptionInputChanged();
        }

        private void BuildSharedControls()
        {
            _sourcePathPicker = new PathPickerRow(
                "source-path-picker",
                "I2 source path",
                "Required",
                "Project or external",
                "manual-source-path-field",
                "browse-source-button",
                "source-inline-error",
                () => OpenFilePanelHandler("Choose an I2 source", "Assets", SourceFileFilter),
                NormalizePickedSourcePath,
                RefreshWorkflowState,
                HandlePickedSourcePath);
            ReplaceHost("source-path-picker-host", _sourcePathPicker);

            _outputDirectoryPicker = new PathPickerRow(
                "output-directory-picker",
                "Unity output folder",
                "Required",
                "Project (Assets/...)",
                "output-directory-field",
                "browse-output-dir-button",
                "output-dir-inline-error",
                () => OpenFolderPanelHandler("Choose the Unity output folder", "Assets", string.Empty),
                NormalizePickedOutputFolder,
                RefreshWorkflowState);
            ReplaceHost("output-directory-picker-host", _outputDirectoryPicker);

            _reportDirectoryPicker = new PathPickerRow(
                "report-directory-picker",
                "Report folder",
                "Optional",
                "Project or external",
                "report-output-directory-field",
                "browse-report-dir-button",
                "report-dir-inline-error",
                () => OpenFolderPanelHandler("Choose the report folder", "Assets", string.Empty),
                NormalizePickedReportFolder,
                RefreshWorkflowState);
            ReplaceHost("report-directory-picker-host", _reportDirectoryPicker);

            _assetSearchRootsPicker = new PathPickerRow(
                "asset-search-roots-picker",
                "Asset search roots",
                "Optional",
                "Project (Assets/...)",
                "asset-search-roots-field",
                "browse-asset-roots-button",
                "asset-roots-inline-error",
                () => OpenFolderPanelHandler("Choose an asset search root", "Assets", string.Empty),
                NormalizePickedAssetSearchRoot,
                RefreshWorkflowState);
            ReplaceHost("asset-search-roots-picker-host", _assetSearchRootsPicker);

            Button addSourceButton = rootVisualElement.Q<Button>("add-source-path-button");
            if (addSourceButton != null)
            {
                addSourceButton.RemoveFromHierarchy();
                _sourcePathPicker.InputRow.Add(addSourceButton);
            }

            BuildObjectPicker();
            BuildOptionRows();

            _previewSummaryStrip = new SummaryStripView("preview");
            ReplaceHost("preview-summary-host", _previewSummaryStrip);

            _plannedActionsView = new PlannedActionsView(() =>
            {
                ExportReports();
                SetStep(3);
            });
            ReplaceHost("planned-actions-host", _plannedActionsView);

            _migrateSummaryStrip = new SummaryStripView("migrate");
            ReplaceHost("migrate-summary-host", _migrateSummaryStrip);

            _reportPlanSummaryStrip = new SummaryStripView("report");
            ReplaceHost("report-plan-summary-host", _reportPlanSummaryStrip);
        }

        private void BuildObjectPicker()
        {
            VisualElement container = rootVisualElement.Q<VisualElement>("source-object-picker-container");
            if (container == null)
            {
                return;
            }

            container.Clear();
            VisualElement group = new VisualElement();
            group.AddToClassList("locsuite-path-group");
            container.Add(group);

            VisualElement header = new VisualElement();
            header.AddToClassList("locsuite-path-header");
            group.Add(header);

            Label label = new Label("Add from Project");
            label.AddToClassList("locsuite-path-label");
            header.Add(label);

            VisualElement row = new VisualElement();
            row.AddToClassList("locsuite-path-row");
            group.Add(row);

            _sourceAssetObjectField = new ObjectField
            {
                name = "source-asset-object-field",
                label = "Add from Project",
                objectType = typeof(UnityEngine.Object),
                allowSceneObjects = false
            };
            _sourceAssetObjectField.AddToClassList("locsuite-object-field");
            _sourceAssetObjectField.style.flexGrow = 1f;
            _sourceAssetObjectField.style.flexShrink = 1f;
            _sourceAssetObjectField.style.minWidth = 0f;
            row.Add(_sourceAssetObjectField);
        }

        private void BuildOptionRows()
        {
            ReplaceOptionHost(
                "convert-parameters-option-host",
                "convert-parameters-option-row",
                "convert-parameters-toggle",
                "Convert parameters to Smart Strings",
                "Rewrites I2 parameter placeholders (for example {[PLAYER]}) into Unity Smart String syntax before comparing or writing entries.",
                out _convertParametersToggle);

            ReplaceOptionHost(
                "preserve-existing-option-host",
                "preserve-existing-option-row",
                "preserve-existing-toggle",
                "Preserve existing entries on rerun",
                "Keeps translations that already exist in Unity Localization unless they match updates in the reviewed plan.",
                out _preserveExistingToggle);

            ReplaceOptionHost(
                "scan-scenes-option-host",
                "scan-scenes-option-row",
                "scan-scenes-prefabs-toggle",
                "Scan scenes and prefabs for components",
                "Automatically searches Assets for I2 Localize components to replace. You only need scenes or prefabs in the source list above if they hold translations directly.",
                out _scanScenesPrefabsToggle);

            ReplaceOptionHost(
                "scan-scripts-option-host",
                "scan-scripts-option-row",
                "scan-csharp-scripts-toggle",
                "Scan C# scripts for I2 references",
                "Finds scripts calling I2 APIs that still need manual edits (kept visible in Preview and Report after Apply).",
                out _scanCSharpScriptsToggle);

            VisualElement removeRow = ReplaceOptionHost(
                "remove-i2-option-host",
                "remove-i2-option-row",
                "remove-i2-components-toggle",
                "Remove I2 components after migration",
                "Destructive cleanup. The reviewed I2 components are removed only after their Unity Localization replacements are written.",
                out _removeI2ComponentsToggle);
            if (removeRow != null)
            {
                VisualElement content = null;
                for (int i = 0; i < removeRow.childCount; i++)
                {
                    VisualElement child = removeRow[i];
                    if (child.ClassListContains("locsuite-option-content"))
                    {
                        content = child;
                        break;
                    }
                }

                if (content != null)
                {
                    _removeI2Warning = new Label(string.Empty)
                    {
                        name = "remove-i2-warning"
                    };
                    _removeI2Warning.AddToClassList("locsuite-warning-text");
                    _removeI2Warning.AddToClassList("locsuite-warning-note");
                    _removeI2Warning.style.marginTop = 3f;
                    _removeI2Warning.style.marginLeft = 0f;
                    content.Add(_removeI2Warning);
                }
            }

            ReplaceOptionHost(
                "include-disabled-option-host",
                "include-disabled-option-row",
                "include-disabled-languages-toggle",
                "Include disabled languages",
                "Imports languages marked disabled in I2. Leave this off to skip them and keep the first migration smaller.",
                out _includeDisabledLanguagesToggle);
        }

        private VisualElement ReplaceOptionHost(
            string hostName,
            string rowName,
            string toggleName,
            string title,
            string helpText,
            out Toggle toggle)
        {
            VisualElement row = OptionToggleRow.Build(rowName, toggleName, title, helpText, out toggle);
            ReplaceHost(hostName, row);
            return row;
        }

        private void ReplaceHost(string hostName, VisualElement replacement)
        {
            VisualElement host = rootVisualElement.Q<VisualElement>(hostName);
            if (host == null || host.parent == null || replacement == null)
            {
                return;
            }

            VisualElement parent = host.parent;
            int index = parent.IndexOf(host);
            parent.RemoveAt(index);
            parent.Insert(index, replacement);
        }

        private void CacheElements()
        {
            _sourceListScroll = rootVisualElement.Q<ScrollView>("source-list-scroll");
            _sourceListContainer = rootVisualElement.Q<VisualElement>("source-list-container");
            _sourceDiscoveredContainer = rootVisualElement.Q<VisualElement>("source-discovered-container");
            _sourceAddedFeedbackLabel = rootVisualElement.Q<Label>("source-added-feedback-label");
            _findSourcesButton = rootVisualElement.Q<Button>("find-sources-button");
            _localeOverridesContainer = rootVisualElement.Q<VisualElement>("locale-overrides-container");
            _sourceEmptyLabel = rootVisualElement.Q<Label>("source-empty-label");
            _manualSourcePathField = rootVisualElement.Q<TextField>("manual-source-path-field");
            _outputDirectoryField = rootVisualElement.Q<TextField>("output-directory-field");
            _reportOutputDirectoryField = rootVisualElement.Q<TextField>("report-output-directory-field");
            _splitStrategyField = rootVisualElement.Q<DropdownField>("split-strategy-field");
            _defaultTableNameField = rootVisualElement.Q<TextField>("default-table-name-field");
            _customTableRegexField = rootVisualElement.Q<TextField>("custom-table-regex-field");
            _assetSearchRootsField = rootVisualElement.Q<TextField>("asset-search-roots-field");
            if (_removeI2Warning == null)
            {
                _removeI2Warning = rootVisualElement.Q<Label>("remove-i2-warning");
            }
            _newI2CodeField = rootVisualElement.Q<TextField>("new-i2-code-field");
            _newUnityCodeField = rootVisualElement.Q<TextField>("new-unity-code-field");
            _previewStepScroll = rootVisualElement.Q<ScrollView>("preview-step-scroll");
            _plannedActionsCard = rootVisualElement.Q<VisualElement>("planned-actions-card");
            _previewReviewCard = rootVisualElement.Q<VisualElement>("preview-review-card");
            _previewReviewCountLabel = rootVisualElement.Q<Label>("preview-review-count-label");
            _previewReviewList = rootVisualElement.Q<VisualElement>("preview-review-list");
            _previewStateBanner = rootVisualElement.Q<VisualElement>("preview-state-banner");
            _previewStateTitle = rootVisualElement.Q<Label>("preview-state-title");
            _previewStateDetails = rootVisualElement.Q<Label>("preview-state-details");
            _previewJumpReviewButton = rootVisualElement.Q<Button>("preview-jump-review-button");
            _previewBannerRerunButton = rootVisualElement.Q<Button>("preview-banner-rerun-button");
            _previewBannerAddSourceButton = rootVisualElement.Q<Button>("preview-banner-add-source-button");
            _previewFreshnessBadge = rootVisualElement.Q<Label>("preview-freshness-badge");
            _previewFreshnessDetails = rootVisualElement.Q<Label>("preview-freshness-details");
            _applyReviewedPlanButton = rootVisualElement.Q<Button>("apply-reviewed-plan-button");
            _migrateBodyContainer = rootVisualElement.Q<VisualElement>("migrate-body-container");
            _migratePlanSummaryText = rootVisualElement.Q<Label>("migrate-plan-summary-text");
            _migrateDestructiveIndicator = rootVisualElement.Q<Label>("migrate-destructive-indicator");
            _migrateManualReviewReminder = rootVisualElement.Q<Label>("migrate-manual-review-reminder");
            _migrateStaleWarning = rootVisualElement.Q<VisualElement>("migrate-stale-warning");
            _migrateStaleTitle = rootVisualElement.Q<Label>("migrate-stale-title");
            _migrateStaleDetails = rootVisualElement.Q<Label>("migrate-stale-details");
            _reportStatusBadge = rootVisualElement.Q<Label>("report-status-badge");
            _reportOutcomeHeadline = rootVisualElement.Q<Label>("report-outcome-headline");
            _reportSummaryText = rootVisualElement.Q<Label>("report-summary-text");
            _reportErrorsText = rootVisualElement.Q<Label>("report-errors-text");
            _reportPathsText = rootVisualElement.Q<Label>("report-paths-text");
            _reportErrorBanner = rootVisualElement.Q<VisualElement>("report-error-banner");
            _reportReviewedPlanFoldout = rootVisualElement.Q<Foldout>("report-reviewed-plan-foldout");
            _reportReviewCard = rootVisualElement.Q<VisualElement>("report-review-card");
            _reportReviewCountLabel = rootVisualElement.Q<Label>("report-review-count-label");
            _reportReviewList = rootVisualElement.Q<VisualElement>("report-review-list");
            _exportReportsButton = rootVisualElement.Q<Button>("export-reports-button");
            _revealReportFolderButton = rootVisualElement.Q<Button>("reveal-report-folder-button");
            _exportStatusLabel = rootVisualElement.Q<Label>("export-status-label");
            _sourceNextPreviewButton = rootVisualElement.Q<Button>("source-next-preview-button");
            _previewNextMigrateButton = rootVisualElement.Q<Button>("preview-next-migrate-button");
            _sourceNextStatusLabel = rootVisualElement.Q<Label>("source-next-status-label");
            _previewNextStatusLabel = rootVisualElement.Q<Label>("preview-next-status-label");
            _clearSourcesButton = rootVisualElement.Q<Button>("clear-sources-button");
        }

        private void ConfigureStaticControls()
        {
            MigrationOptions defaults = new MigrationOptions();
            if (_outputDirectoryField != null)
            {
                _outputDirectoryField.value = defaults.OutputDirectory;
            }

            if (_reportOutputDirectoryField != null)
            {
                _reportOutputDirectoryField.value = defaults.ReportOutputDirectory;
            }

            if (_splitStrategyField != null)
            {
                _splitStrategyField.choices = new List<string>
                {
                    TableSplitStrategy.SingleTable.ToString(),
                    TableSplitStrategy.TopLevelPrefix.ToString(),
                    TableSplitStrategy.CustomRegex.ToString()
                };
                _splitStrategyField.formatSelectedValueCallback = FormatSplitStrategyLabel;
                _splitStrategyField.formatListItemCallback = FormatSplitStrategyLabel;
                _splitStrategyField.value = defaults.SplitStrategy.ToString();
            }

            if (_defaultTableNameField != null)
            {
                _defaultTableNameField.value = defaults.DefaultTableName;
            }

            if (_customTableRegexField != null)
            {
                _customTableRegexField.value = defaults.CustomTableRegex;
            }

            if (_assetSearchRootsField != null)
            {
                _assetSearchRootsField.value = string.Join(", ", defaults.AssetSearchRoots);
            }

            if (_convertParametersToggle != null)
            {
                _convertParametersToggle.value = defaults.ConvertParametersToSmartStrings;
            }

            if (_preserveExistingToggle != null)
            {
                _preserveExistingToggle.value = defaults.PreserveExistingEntriesOnRerun;
            }

            if (_removeI2ComponentsToggle != null)
            {
                _removeI2ComponentsToggle.value = defaults.RemoveI2ComponentsAfterMigration;
            }

            if (_includeDisabledLanguagesToggle != null)
            {
                _includeDisabledLanguagesToggle.value = defaults.IncludeDisabledLanguages;
            }

            if (_scanScenesPrefabsToggle != null)
            {
                _scanScenesPrefabsToggle.value = defaults.ScanScenesAndPrefabs;
            }

            if (_scanCSharpScriptsToggle != null)
            {
                _scanCSharpScriptsToggle.value = defaults.ScanCSharpScripts;
            }

            Foldout advancedFoldout = rootVisualElement.Q<Foldout>("advanced-settings-foldout");
            if (advancedFoldout != null)
            {
                advancedFoldout.value = false;
            }

            HideHorizontalScroller("source-step-scroll");
            HideHorizontalScroller("preview-step-scroll");
            HideHorizontalScroller("migrate-step-scroll");
            HideHorizontalScroller("report-step-scroll");
            HideHorizontalScroller("source-list-scroll");
        }

        private void HideHorizontalScroller(string scrollViewName)
        {
            ScrollView scrollView = rootVisualElement.Q<ScrollView>(scrollViewName);
            if (scrollView != null && scrollView.horizontalScroller != null)
            {
                scrollView.horizontalScroller.style.display = DisplayStyle.None;
            }
        }

        private void WireCallbacks()
        {
            Button addSourceButton = rootVisualElement.Q<Button>("add-source-path-button");
            if (addSourceButton != null)
            {
                addSourceButton.clicked += AddManualSourcePath;
            }

            if (_clearSourcesButton != null)
            {
                _clearSourcesButton.clicked += ClearSources;
            }

            if (_findSourcesButton != null)
            {
                _findSourcesButton.clicked += FindI2SourcesInProject;
            }

            if (_previewJumpReviewButton != null)
            {
                _previewJumpReviewButton.clicked += ScrollPreviewToManualReview;
            }

            if (_previewBannerRerunButton != null)
            {
                _previewBannerRerunButton.clicked += RunPreviewFromPreviewStep;
            }

            if (_previewBannerAddSourceButton != null)
            {
                _previewBannerAddSourceButton.clicked += () => SetStep(0);
            }

            Button addOverrideButton = rootVisualElement.Q<Button>("add-locale-override-button");
            if (addOverrideButton != null)
            {
                addOverrideButton.clicked += AddLocaleOverride;
            }

            Button runDryRunButton = rootVisualElement.Q<Button>("run-dry-run-button");
            if (runDryRunButton != null)
            {
                runDryRunButton.clicked += RunPreviewFromPreviewStep;
            }

            if (_sourceNextPreviewButton != null)
            {
                _sourceNextPreviewButton.clicked += RunPreviewFromSourceStep;
            }

            if (_previewNextMigrateButton != null)
            {
                _previewNextMigrateButton.clicked += ContinueToMigrate;
            }

            if (_applyReviewedPlanButton != null)
            {
                _applyReviewedPlanButton.clicked += ApplyReviewedPlan;
            }

            WireNavigationButton("preview-back-source-button", 0);
            WireNavigationButton("migrate-back-preview-button", 1);
            WireNavigationButton("report-back-source-button", 0);
            WireNavigationButton("report-view-preview-button", 1);

            Button rerunPreviewButton = rootVisualElement.Q<Button>("migrate-rerun-preview-button");
            if (rerunPreviewButton != null)
            {
                rerunPreviewButton.clicked += RunPreviewFromMigrateStep;
            }

            if (_exportReportsButton != null)
            {
                _exportReportsButton.clicked += () => ExportReports();
            }

            if (_revealReportFolderButton != null)
            {
                _revealReportFolderButton.clicked += RevealReportFolder;
            }

            for (int i = 0; i < StepButtonNames.Length; i++)
            {
                int capturedIndex = i;
                Button stepButton = rootVisualElement.Q<Button>(StepButtonNames[i]);
                if (stepButton != null)
                {
                    stepButton.focusable = true;
                    stepButton.clicked += () => SetStep(capturedIndex);
                }
            }

            if (_sourceAssetObjectField != null)
            {
                _sourceAssetObjectField.RegisterValueChangedCallback(AddObjectFieldSource);
            }

            RegisterManualSourceCallbacks();
            RegisterEnterKey(_newI2CodeField, AddLocaleOverride);
            RegisterEnterKey(_newUnityCodeField, AddLocaleOverride);

            RegisterOutputDirectoryCallbacks();
            RegisterReportDirectoryCallbacks();
            RegisterAssetSearchRootsCallbacks();
            RegisterOptionField(_defaultTableNameField);
            RegisterOptionField(_customTableRegexField);
            RegisterOptionField(_splitStrategyField);
            RegisterOptionField(_convertParametersToggle);
            RegisterOptionField(_preserveExistingToggle);
            RegisterOptionField(_includeDisabledLanguagesToggle);
            RegisterOptionField(_scanScenesPrefabsToggle);
            RegisterOptionField(_scanCSharpScriptsToggle);

            if (_removeI2ComponentsToggle != null)
            {
                _removeI2ComponentsToggle.RegisterValueChangedCallback(_ =>
                {
                    UpdateRemoveI2Warning();
                    RefreshWorkflowState();
                });
            }
        }

        private void WireNavigationButton(string buttonName, int stepIndex)
        {
            Button button = rootVisualElement.Q<Button>(buttonName);
            if (button != null)
            {
                button.clicked += () => SetStep(stepIndex);
            }
        }

        private void RegisterManualSourceCallbacks()
        {
            if (_manualSourcePathField == null)
            {
                return;
            }

            _manualSourcePathField.RegisterValueChangedCallback(_ =>
            {
                ValidateManualSourceInputLive();
                RefreshWorkflowState();
            });
            RegisterEnterKey(_manualSourcePathField, AddManualSourcePath);
        }

        private void RegisterOutputDirectoryCallbacks()
        {
            if (_outputDirectoryField != null)
            {
                _outputDirectoryField.RegisterValueChangedCallback(_ =>
                {
                    _outputPickerError = string.Empty;
                    HandleOptionInputChanged();
                });
            }
        }

        private void RegisterReportDirectoryCallbacks()
        {
            if (_reportOutputDirectoryField != null)
            {
                _reportOutputDirectoryField.RegisterValueChangedCallback(_ =>
                {
                    _reportPickerError = string.Empty;
                    HandleOptionInputChanged();
                });
            }
        }

        private void RegisterAssetSearchRootsCallbacks()
        {
            if (_assetSearchRootsField != null)
            {
                _assetSearchRootsField.RegisterValueChangedCallback(_ =>
                {
                    _assetRootsPickerError = string.Empty;
                    HandleOptionInputChanged();
                });
            }
        }

        private static void RegisterEnterKey(TextField field, Action action)
        {
            if (field == null || action == null)
            {
                return;
            }

            field.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
                {
                    action();
                    evt.StopPropagation();
                }
            });
        }

        private void RegisterOptionField(TextField field)
        {
            if (field != null)
            {
                field.RegisterValueChangedCallback(_ => HandleOptionInputChanged());
            }
        }

        private void RegisterOptionField(DropdownField field)
        {
            if (field != null)
            {
                field.RegisterValueChangedCallback(_ => HandleOptionInputChanged());
            }
        }

        private void RegisterOptionField(Toggle field)
        {
            if (field != null)
            {
                field.RegisterValueChangedCallback(_ => HandleOptionInputChanged());
            }
        }

        private void HandleOptionInputChanged()
        {
            UpdateSplitStrategyVisibility();
            RefreshWorkflowState();
        }

        private void ApplyTheme()
        {
            bool dark = EditorGUIUtility.isProSkin;
            _rootContainer.EnableInClassList(DarkThemeClass, dark);
            _rootContainer.EnableInClassList(LightThemeClass, !dark);
        }

        private T LoadRelativeAsset<T>(string fileName) where T : UnityEngine.Object
        {
            MonoScript script = MonoScript.FromScriptableObject(this);
            if (script == null)
            {
                return null;
            }

            string scriptPath = AssetDatabase.GetAssetPath(script);
            if (string.IsNullOrEmpty(scriptPath))
            {
                return null;
            }

            string directory = Path.GetDirectoryName(scriptPath);
            if (string.IsNullOrEmpty(directory))
            {
                return null;
            }

            string assetPath = directory.Replace('\\', '/') + "/" + fileName;
            return AssetDatabase.LoadAssetAtPath<T>(assetPath);
        }

        private bool NormalizePickedSourcePath(string selectedPath, out string normalizedPath, out string errorMessage)
        {
            bool valid = TryNormalizeSourcePath(selectedPath, out normalizedPath, out errorMessage);
            _sourceInputError = valid ? string.Empty : errorMessage;
            return valid;
        }

        private bool NormalizePickedOutputFolder(string selectedPath, out string normalizedPath, out string errorMessage)
        {
            bool valid = TryNormalizeFolderPath(selectedPath, true, "Unity output folder", out normalizedPath, out errorMessage);
            _outputPickerError = valid ? string.Empty : errorMessage;
            return valid;
        }

        private bool NormalizePickedReportFolder(string selectedPath, out string normalizedPath, out string errorMessage)
        {
            bool valid = TryNormalizeFolderPath(selectedPath, false, "Report folder", out normalizedPath, out errorMessage);
            _reportPickerError = valid ? string.Empty : errorMessage;
            return valid;
        }

        private bool NormalizePickedAssetSearchRoot(string selectedPath, out string normalizedPath, out string errorMessage)
        {
            bool valid = TryNormalizeFolderPath(selectedPath, true, "Asset search root", out normalizedPath, out errorMessage);
            _assetRootsPickerError = valid ? string.Empty : errorMessage;
            return valid;
        }

        private static bool TryNormalizeFolderPath(
            string selectedPath,
            bool projectAssetsOnly,
            string fieldDescription,
            out string normalizedPath,
            out string errorMessage)
        {
            normalizedPath = string.Empty;
            errorMessage = string.Empty;
            if (string.IsNullOrEmpty(selectedPath))
            {
                errorMessage = fieldDescription + " picker was cancelled.";
                return false;
            }

            if (projectAssetsOnly)
            {
                string canonicalProjectPath;
                if (IsCanonicalProjectAssetsPath(selectedPath, out canonicalProjectPath))
                {
                    normalizedPath = canonicalProjectPath;
                    return true;
                }

                errorMessage = fieldDescription + " must stay inside this project's Assets folder. The existing text was kept.";
                return false;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(selectedPath);
            }
            catch (Exception ex)
            {
                errorMessage = fieldDescription + " is not a valid folder path: " + ex.Message;
                return false;
            }

            string projectRelative;
            if (TryGetProjectAssetRelativePath(fullPath, out projectRelative))
            {
                normalizedPath = projectRelative;
                return true;
            }

            normalizedPath = fullPath.Replace('\\', '/');
            return true;
        }

        private static bool TryNormalizeSourcePath(string inputPath, out string normalizedPath, out string errorMessage)
        {
            normalizedPath = string.Empty;
            errorMessage = string.Empty;
            string input = inputPath != null ? inputPath.Trim() : string.Empty;
            if (input.Length == 0)
            {
                errorMessage = "Enter or browse to an I2 source path.";
                return false;
            }

            string fullPath;
            try
            {
                fullPath = Path.IsPathRooted(input)
                    ? Path.GetFullPath(input)
                    : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), input.Replace('/', Path.DirectorySeparatorChar)));
            }
            catch (Exception ex)
            {
                errorMessage = "The I2 source path is not valid: " + ex.Message;
                return false;
            }

            string extension = Path.GetExtension(fullPath);
            if (!IsSupportedSourceExtension(extension))
            {
                errorMessage = "Unsupported I2 source type '" + extension + "'. Use .asset, .prefab, .unity, .csv, .tsv, or .txt.";
                return false;
            }

            if (!File.Exists(fullPath))
            {
                errorMessage = "I2 source file was not found: " + input;
                return false;
            }

            string projectRelative;
            if (TryGetProjectAssetRelativePath(fullPath, out projectRelative))
            {
                normalizedPath = projectRelative;
            }
            else
            {
                normalizedPath = fullPath.Replace('\\', '/');
            }

            return true;
        }

        private static bool TryGetProjectAssetRelativePath(string fullPath, out string projectRelativePath)
        {
            projectRelativePath = null;
            try
            {
                string projectRoot = Path.GetFullPath(Directory.GetCurrentDirectory()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string assetsRoot = Path.Combine(projectRoot, "Assets").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string candidate = Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                StringComparison comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (string.Equals(candidate, assetsRoot, comparison))
                {
                    projectRelativePath = "Assets";
                    return true;
                }

                string prefix = assetsRoot + Path.DirectorySeparatorChar;
                if (candidate.StartsWith(prefix, comparison))
                {
                    projectRelativePath = "Assets/" + candidate.Substring(prefix.Length).Replace('\\', '/');
                    return true;
                }
            }
            catch (Exception)
            {
                projectRelativePath = null;
            }

            return false;
        }

        private void ValidateManualSourceInputLive()
        {
            if (_manualSourcePathField == null)
            {
                return;
            }

            string value = _manualSourcePathField.value;
            if (string.IsNullOrWhiteSpace(value))
            {
                _sourceInputError = string.Empty;
                return;
            }

            _sourceAddedFeedback = string.Empty;
            string normalized;
            string error;
            _sourceInputError = TryValidateSourceInput(value, out normalized, out error) ? string.Empty : error;
        }

        private bool TryValidateSourceInput(string inputPath, out string normalizedPath, out string errorMessage)
        {
            if (!TryNormalizeSourcePath(inputPath, out normalizedPath, out errorMessage))
            {
                return false;
            }

            if (_sourcePaths.Contains(normalizedPath))
            {
                errorMessage = "This I2 source is already in the ordered source list.";
                return false;
            }

            return true;
        }

        private bool ValidateMigrationInputs()
        {
            _inputValidationErrors.Clear();

            string sourceError = ValidateSourceList();
            if (!string.IsNullOrEmpty(sourceError))
            {
                _inputValidationErrors.Add(sourceError);
            }

            string outputError = ValidateOutputDirectory();
            if (!string.IsNullOrEmpty(outputError))
            {
                _inputValidationErrors.Add(outputError);
            }

            string regexError = ValidateCustomRegex();
            if (!string.IsNullOrEmpty(regexError))
            {
                _inputValidationErrors.Add(regexError);
            }

            string rootsError = ValidateAssetSearchRoots();
            if (!string.IsNullOrEmpty(rootsError))
            {
                _inputValidationErrors.Add(rootsError);
            }

            string reportError = ValidateReportDirectory();
            if (!string.IsNullOrEmpty(reportError))
            {
                _inputValidationErrors.Add(reportError);
            }

            UpdateInlineValidationErrors(sourceError, outputError, regexError, rootsError, reportError);
            return _inputValidationErrors.Count == 0;
        }

        private string ValidateSourceList()
        {
            for (int i = 0; i < _sourcePaths.Count; i++)
            {
                string fullPath = ResolveFullPath(_sourcePaths[i]);
                if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
                {
                    return "I2 source file is missing: " + _sourcePaths[i];
                }
            }

            string pendingDraft = _manualSourcePathField != null ? _manualSourcePathField.value : string.Empty;
            if (!string.IsNullOrWhiteSpace(pendingDraft))
            {
                return !string.IsNullOrEmpty(_sourceInputError)
                    ? _sourceInputError
                    : "Click Add path to add the pending source, or clear the path field before previewing.";
            }

            if (_sourcePaths.Count == 0)
            {
                return "Add at least one I2 source.";
            }

            return string.Empty;
        }

        private string ValidateOutputDirectory()
        {
            string value = _outputDirectoryField != null ? _outputDirectoryField.value.Trim().Replace('\\', '/') : string.Empty;
            if (value.Length == 0)
            {
                return "Unity output folder is required.";
            }

            string canonicalOutputPath;
            if (!IsCanonicalProjectAssetsPath(value, out canonicalOutputPath))
            {
                return "Unity output folder must be a canonical project path inside Assets/.";
            }

            if (ContainsInvalidPathCharacters(value))
            {
                return "Unity output folder contains invalid path characters.";
            }

            return string.Empty;
        }

        private string ValidateReportDirectory()
        {
            string value = _reportOutputDirectoryField != null ? _reportOutputDirectoryField.value.Trim() : string.Empty;
            if (value.Length == 0)
            {
                return string.Empty;
            }

            if (ContainsInvalidPathCharacters(value))
            {
                return "Report folder contains invalid path characters.";
            }

            string resolvedPath;
            try
            {
                resolvedPath = Path.IsPathRooted(value)
                    ? Path.GetFullPath(value)
                    : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), value.Replace('/', Path.DirectorySeparatorChar)));
            }
            catch (Exception ex)
            {
                return "Report folder is not a valid path: " + ex.Message;
            }

            if (File.Exists(resolvedPath))
            {
                return "Report folder points to an existing file. Choose a folder.";
            }

            return string.Empty;
        }

        private string ValidateCustomRegex()
        {
            if (ParseSplitStrategy(_splitStrategyField != null ? _splitStrategyField.value : null) != TableSplitStrategy.CustomRegex)
            {
                return string.Empty;
            }

            string pattern = _customTableRegexField != null ? _customTableRegexField.value.Trim() : string.Empty;
            if (pattern.Length == 0)
            {
                return "Custom table regex is required when Table split is CustomRegex.";
            }

            try
            {
                new Regex(pattern);
            }
            catch (Exception ex)
            {
                return "Custom table regex is invalid: " + ex.Message;
            }

            return string.Empty;
        }

        private string ValidateAssetSearchRoots()
        {
            string value = _assetSearchRootsField != null ? _assetSearchRootsField.value : string.Empty;
            List<string> roots = ParseAssetSearchRoots(value);
            for (int i = 0; i < roots.Count; i++)
            {
                string root = roots[i];
                string canonicalRoot;
                if (!IsCanonicalProjectAssetsPath(root, out canonicalRoot))
                {
                    return "Asset search roots must be comma-separated canonical project folders inside Assets/. Invalid root: " + root;
                }

                if (ContainsInvalidPathCharacters(root))
                {
                    return "Asset search root contains invalid path characters: " + root;
                }

                string fullPath = ResolveFullPath(root);
                if (string.IsNullOrEmpty(fullPath) || !Directory.Exists(fullPath))
                {
                    return "Asset search root folder was not found: " + root;
                }
            }

            return string.Empty;
        }

        private void UpdateInlineValidationErrors(
            string sourceError,
            string outputError,
            string regexError,
            string rootsError,
            string reportError)
        {
            string displayedSourceError = !string.IsNullOrEmpty(_sourceInputError) ? _sourceInputError : sourceError;
            if (_sourcePathPicker != null)
            {
                _sourcePathPicker.SetError(displayedSourceError);
            }

            if (_sourceAddedFeedbackLabel != null)
            {
                bool showFeedback = string.IsNullOrEmpty(displayedSourceError) && !string.IsNullOrEmpty(_sourceAddedFeedback);
                _sourceAddedFeedbackLabel.text = showFeedback ? _sourceAddedFeedback : string.Empty;
                _sourceAddedFeedbackLabel.style.display = showFeedback ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_outputDirectoryPicker != null)
            {
                _outputDirectoryPicker.SetError(!string.IsNullOrEmpty(_outputPickerError) ? _outputPickerError : outputError);
            }

            if (_reportDirectoryPicker != null)
            {
                _reportDirectoryPicker.SetError(!string.IsNullOrEmpty(_reportPickerError) ? _reportPickerError : reportError);
            }

            if (_assetSearchRootsPicker != null)
            {
                _assetSearchRootsPicker.SetError(!string.IsNullOrEmpty(_assetRootsPickerError) ? _assetRootsPickerError : rootsError);
            }

            Label regexErrorLabel = rootVisualElement.Q<Label>("custom-regex-inline-error");
            if (regexErrorLabel != null)
            {
                regexErrorLabel.text = regexError ?? string.Empty;
                regexErrorLabel.style.display = string.IsNullOrEmpty(regexError) ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        private static bool IsCanonicalProjectAssetsPath(string normalizedRelativeOrFullPath, out string projectRelativePath)
        {
            projectRelativePath = null;
            if (string.IsNullOrEmpty(normalizedRelativeOrFullPath))
            {
                return false;
            }

            string input = normalizedRelativeOrFullPath.Trim();
            if (input.Length == 0)
            {
                return false;
            }

            string slashSeparated = input.Replace('\\', '/');
            string[] segments = slashSeparated.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length; i++)
            {
                if (string.Equals(segments[i], "..", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            try
            {
                string fullPath = Path.IsPathRooted(input)
                    ? Path.GetFullPath(input)
                    : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), input.Replace('/', Path.DirectorySeparatorChar)));
                return TryGetProjectAssetRelativePath(fullPath, out projectRelativePath);
            }
            catch (Exception)
            {
                projectRelativePath = null;
                return false;
            }
        }

        private static bool ContainsInvalidPathCharacters(string path)
        {
            return !string.IsNullOrEmpty(path) && path.IndexOfAny(Path.GetInvalidPathChars()) >= 0;
        }

        private static string ResolveFullPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            try
            {
                return Path.IsPathRooted(path)
                    ? Path.GetFullPath(path)
                    : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), path.Replace('/', Path.DirectorySeparatorChar)));
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private void HandlePickedSourcePath(string normalizedPath)
        {
            if (string.IsNullOrEmpty(normalizedPath))
            {
                return;
            }

            if (AddSourcePath(normalizedPath))
            {
                if (_manualSourcePathField != null)
                {
                    _manualSourcePathField.SetValueWithoutNotify(string.Empty);
                }

                _sourceAddedFeedback = "Added source: " + normalizedPath;
                RebuildDiscoveredSources();
                RefreshWorkflowState();
            }
        }

        private void AddManualSourcePath()
        {
            if (_manualSourcePathField == null)
            {
                return;
            }

            string candidate = _manualSourcePathField.value;
            if (AddSourcePath(candidate))
            {
                _manualSourcePathField.value = string.Empty;
                _sourceInputError = string.Empty;
                _sourceAddedFeedback = _sourcePaths.Count > 0
                    ? "Added source: " + _sourcePaths[_sourcePaths.Count - 1]
                    : string.Empty;
                RebuildDiscoveredSources();
                RefreshWorkflowState();
            }
        }

        private bool AddSourcePath(string sourcePath)
        {
            string normalized;
            string error;
            if (!TryValidateSourceInput(sourcePath, out normalized, out error))
            {
                _sourceInputError = error;
                _sourceAddedFeedback = string.Empty;
                RefreshWorkflowState();
                return false;
            }

            _sourcePaths.Add(normalized);
            _sourceInputError = string.Empty;
            _sourceAddedFeedback = "Added source: " + normalized;
            RebuildSourceList();
            RebuildDiscoveredSources();
            RefreshWorkflowState();
            return true;
        }

        private void AddObjectFieldSource(ChangeEvent<UnityEngine.Object> change)
        {
            UnityEngine.Object selected = change != null ? change.newValue : null;
            if (selected == null)
            {
                return;
            }

            string assetPath = AssetDatabase.GetAssetPath(selected);
            if (string.IsNullOrEmpty(assetPath))
            {
                _sourceInputError = "Pick a project asset. Scene objects and unsaved objects cannot be migration sources.";
                _sourceAddedFeedback = string.Empty;
                RefreshWorkflowState();
                return;
            }

            string extension = Path.GetExtension(assetPath);
            if (!IsSupportedSourceExtension(extension))
            {
                _sourceInputError = "Unsupported project asset type '" + extension + "'. Use .asset, .prefab, .unity, .csv, .tsv, or .txt.";
                _sourceAddedFeedback = string.Empty;
                RefreshWorkflowState();
                return;
            }

            if (AddSourcePath(assetPath) && _sourceAssetObjectField != null)
            {
                _sourceAssetObjectField.SetValueWithoutNotify(null);
            }
        }

        private void ClearSources()
        {
            if (_sourcePaths.Count == 0)
            {
                return;
            }

            _sourcePaths.Clear();
            _sourceAddedFeedback = string.Empty;
            RebuildSourceList();
            RebuildDiscoveredSources();
            RefreshWorkflowState();
        }

        private void RebuildSourceList()
        {
            if (_sourceListContainer == null)
            {
                return;
            }

            _sourceListContainer.Clear();
            bool hasSources = _sourcePaths.Count > 0;
            bool multiSource = _sourcePaths.Count > 1;
            for (int i = 0; i < _sourcePaths.Count; i++)
            {
                int capturedIndex = i;
                string sourcePath = _sourcePaths[i];
                VisualElement row = new VisualElement();
                row.AddToClassList("locsuite-source-row");

                Label pathLabel = new Label((i + 1).ToString(CultureInfo.InvariantCulture) + ".  " + sourcePath);
                pathLabel.AddToClassList("locsuite-source-path-label");
                row.Add(pathLabel);

                string fullPath = ResolveFullPath(sourcePath);
                if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
                {
                    Label missingBadge = new Label("Missing");
                    missingBadge.AddToClassList("locsuite-action-badge");
                    missingBadge.AddToClassList("locsuite-badge-tone-error");
                    row.Add(missingBadge);
                }

                if (multiSource)
                {
                    Button upButton = new Button(() => MoveSource(capturedIndex, -1))
                    {
                        text = "Up",
                        name = "move-source-up-button-" + i.ToString(CultureInfo.InvariantCulture)
                    };
                    upButton.AddToClassList("locsuite-secondary-button");
                    upButton.AddToClassList("locsuite-source-order-button");
                    upButton.SetEnabled(i > 0);
                    row.Add(upButton);

                    Button downButton = new Button(() => MoveSource(capturedIndex, 1))
                    {
                        text = "Down",
                        name = "move-source-down-button-" + i.ToString(CultureInfo.InvariantCulture)
                    };
                    downButton.AddToClassList("locsuite-secondary-button");
                    downButton.AddToClassList("locsuite-source-order-button");
                    downButton.SetEnabled(i + 1 < _sourcePaths.Count);
                    row.Add(downButton);
                }

                Button removeButton = new Button(() => RemoveSourceAt(capturedIndex))
                {
                    text = "Remove",
                    name = "remove-source-button-" + i.ToString(CultureInfo.InvariantCulture)
                };
                removeButton.AddToClassList("locsuite-secondary-button");
                removeButton.AddToClassList("locsuite-source-order-button");
                row.Add(removeButton);

                _sourceListContainer.Add(row);
            }

            if (_sourceListScroll != null)
            {
                _sourceListScroll.style.display = hasSources ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_sourceEmptyLabel != null)
            {
                _sourceEmptyLabel.style.display = hasSources ? DisplayStyle.None : DisplayStyle.Flex;
            }

            if (_clearSourcesButton != null)
            {
                _clearSourcesButton.SetEnabled(hasSources);
            }
        }

        private void MoveSource(int index, int delta)
        {
            int targetIndex = index + delta;
            if (index < 0 || index >= _sourcePaths.Count || targetIndex < 0 || targetIndex >= _sourcePaths.Count)
            {
                return;
            }

            string temp = _sourcePaths[index];
            _sourcePaths[index] = _sourcePaths[targetIndex];
            _sourcePaths[targetIndex] = temp;
            _sourceAddedFeedback = "Reordered sources.";
            RebuildSourceList();
            RebuildDiscoveredSources();
            RefreshWorkflowState();
        }

        private void RemoveSourceAt(int index)
        {
            if (index < 0 || index >= _sourcePaths.Count)
            {
                return;
            }

            _sourcePaths.RemoveAt(index);
            _sourceAddedFeedback = string.Empty;
            RebuildSourceList();
            RebuildDiscoveredSources();
            RefreshWorkflowState();
        }

        private void FindI2SourcesInProject()
        {
            _discoveredSources.Clear();
            _hasSearchedSources = true;

            string assetsDir = ResolveFullPath("Assets");
            if (!string.IsNullOrEmpty(assetsDir) && Directory.Exists(assetsDir))
            {
                SortedSet<string> candidates = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                string[] files;
                try
                {
                    files = Directory.GetFiles(assetsDir, "*", SearchOption.AllDirectories);
                }
                catch (Exception)
                {
                    files = new string[0];
                }

                for (int i = 0; i < files.Length; i++)
                {
                    string filePath = files[i];
                    if (LooksLikeI2SourceCandidate(filePath))
                    {
                        string projectRelative;
                        if (TryGetProjectAssetRelativePath(filePath, out projectRelative))
                        {
                            candidates.Add(projectRelative);
                        }
                    }
                }

                _discoveredSources.AddRange(candidates);
            }

            RebuildDiscoveredSources();
        }

        private static bool LooksLikeI2SourceCandidate(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath))
            {
                return false;
            }

            string ext = Path.GetExtension(fullPath);
            if (!IsSupportedSourceExtension(ext))
            {
                return false;
            }

            string fileName = Path.GetFileNameWithoutExtension(fullPath);
            bool nameSuggestsI2 = !string.IsNullOrEmpty(fileName) &&
                                 fileName.IndexOf("I2Languages", StringComparison.OrdinalIgnoreCase) >= 0;

            try
            {
                FileInfo info = new FileInfo(fullPath);
                if (!info.Exists || info.Length == 0 || info.Length > 32L * 1024L * 1024L)
                {
                    return false;
                }

                if (string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".tsv", StringComparison.OrdinalIgnoreCase))
                {
                    using (StreamReader reader = new StreamReader(fullPath, Encoding.UTF8, true))
                    {
                        for (int line = 0; line < 5; line++)
                        {
                            string text = reader.ReadLine();
                            if (text == null)
                            {
                                break;
                            }

                            string trimmed = text.Trim();
                            if (trimmed.Length == 0)
                            {
                                continue;
                            }

                            return trimmed.StartsWith("Key,", StringComparison.OrdinalIgnoreCase) ||
                                   trimmed.StartsWith("Key\t", StringComparison.OrdinalIgnoreCase) ||
                                   trimmed.StartsWith("\"Key\"", StringComparison.OrdinalIgnoreCase);
                        }
                    }

                    return false;
                }

                if (nameSuggestsI2)
                {
                    return true;
                }

                if (string.Equals(ext, ".asset", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".prefab", StringComparison.OrdinalIgnoreCase))
                {
                    using (StreamReader reader = new StreamReader(fullPath, Encoding.UTF8, true))
                    {
                        string firstLine = reader.ReadLine();
                        if (firstLine == null || !firstLine.StartsWith("%YAML", StringComparison.Ordinal))
                        {
                            return false;
                        }

                        bool hasSource = false;
                        bool hasTermsOrLanguages = false;
                        int linesRead = 1;
                        while (linesRead < 400)
                        {
                            string line = reader.ReadLine();
                            if (line == null)
                            {
                                break;
                            }

                            linesRead++;
                            if (line.IndexOf("mSource:", StringComparison.Ordinal) >= 0)
                            {
                                hasSource = true;
                            }

                            if (line.IndexOf("mTerms:", StringComparison.Ordinal) >= 0 ||
                                line.IndexOf("mLanguages:", StringComparison.Ordinal) >= 0)
                            {
                                hasTermsOrLanguages = true;
                            }

                            if (hasSource && hasTermsOrLanguages)
                            {
                                return true;
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                return false;
            }

            return false;
        }

        private void RebuildDiscoveredSources()
        {
            if (_sourceDiscoveredContainer == null)
            {
                return;
            }

            _sourceDiscoveredContainer.Clear();
            if (!_hasSearchedSources)
            {
                _sourceDiscoveredContainer.style.display = DisplayStyle.None;
                return;
            }

            _sourceDiscoveredContainer.style.display = DisplayStyle.Flex;

            VisualElement headerRow = new VisualElement();
            headerRow.AddToClassList("locsuite-card-heading-row");
            Label title = new Label("Discovered project candidates");
            title.AddToClassList("locsuite-section-title");
            headerRow.Add(title);

            Button closeButton = new Button(() =>
            {
                _hasSearchedSources = false;
                _discoveredSources.Clear();
                RebuildDiscoveredSources();
            })
            {
                name = "close-discovered-sources-button",
                text = "Dismiss"
            };
            closeButton.AddToClassList("locsuite-secondary-button");
            closeButton.AddToClassList("locsuite-compact-button");
            closeButton.AddToClassList("locsuite-header-action-button");
            headerRow.Add(closeButton);
            _sourceDiscoveredContainer.Add(headerRow);

            if (_discoveredSources.Count == 0)
            {
                Label noneLabel = new Label("No I2 language sources or CSV/TSV exports were found under Assets/. Use Add from Project or Browse above.");
                noneLabel.AddToClassList("locsuite-help-text");
                _sourceDiscoveredContainer.Add(noneLabel);
                return;
            }

            for (int i = 0; i < _discoveredSources.Count; i++)
            {
                string candidatePath = _discoveredSources[i];
                bool alreadyAdded = _sourcePaths.Contains(candidatePath);

                VisualElement row = new VisualElement();
                row.AddToClassList("locsuite-discovered-row");

                Label pathLabel = new Label(candidatePath);
                pathLabel.AddToClassList("locsuite-source-path-label");
                row.Add(pathLabel);

                Button addButton = new Button(() => AddSourcePath(candidatePath))
                {
                    name = "add-discovered-source-button-" + i.ToString(CultureInfo.InvariantCulture),
                    text = alreadyAdded ? "Added" : "Add"
                };
                addButton.AddToClassList("locsuite-secondary-button");
                addButton.AddToClassList("locsuite-compact-button");
                addButton.SetEnabled(!alreadyAdded);
                row.Add(addButton);

                _sourceDiscoveredContainer.Add(row);
            }
        }

        private void ResetLocaleOverridesToDefaults()
        {
            _localeOverrides.Clear();
            MigrationOptions defaults = new MigrationOptions();
            foreach (KeyValuePair<string, string> pair in defaults.LocaleCodeOverrides)
            {
                _localeOverrides.Add(new LocaleOverrideEntry(pair.Key, pair.Value));
            }
        }

        private void RebuildLocaleOverrideRows()
        {
            if (_localeOverridesContainer == null)
            {
                return;
            }

            _localeOverridesContainer.Clear();
            for (int i = 0; i < _localeOverrides.Count; i++)
            {
                LocaleOverrideEntry entry = _localeOverrides[i];
                VisualElement row = new VisualElement();
                row.AddToClassList("locsuite-override-row");

                TextField i2Field = new TextField
                {
                    name = "override-i2-code-field-" + i.ToString(CultureInfo.InvariantCulture),
                    value = entry.I2Code
                };
                i2Field.AddToClassList("locsuite-code-field");
                i2Field.RegisterValueChangedCallback(change =>
                {
                    entry.I2Code = change.newValue;
                    RefreshWorkflowState();
                });
                row.Add(i2Field);

                Label arrow = new Label("=");
                row.Add(arrow);

                TextField unityField = new TextField
                {
                    name = "override-unity-code-field-" + i.ToString(CultureInfo.InvariantCulture),
                    value = entry.UnityCode
                };
                unityField.AddToClassList("locsuite-code-field");
                unityField.RegisterValueChangedCallback(change =>
                {
                    entry.UnityCode = change.newValue;
                    RefreshWorkflowState();
                });
                row.Add(unityField);

                Button removeButton = new Button(() => RemoveLocaleOverride(entry))
                {
                    text = "×",
                    name = "remove-locale-override-button-" + i.ToString(CultureInfo.InvariantCulture)
                };
                removeButton.AddToClassList("locsuite-remove-row-button");
                row.Add(removeButton);

                _localeOverridesContainer.Add(row);
            }
        }

        private void AddLocaleOverride()
        {
            string i2Code = _newI2CodeField != null ? _newI2CodeField.value.Trim() : string.Empty;
            string unityCode = _newUnityCodeField != null ? _newUnityCodeField.value.Trim() : string.Empty;
            if (i2Code.Length == 0 || unityCode.Length == 0)
            {
                return;
            }

            for (int i = 0; i < _localeOverrides.Count; i++)
            {
                if (string.Equals(_localeOverrides[i].I2Code, i2Code, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            _localeOverrides.Add(new LocaleOverrideEntry(i2Code, unityCode));
            if (_newI2CodeField != null)
            {
                _newI2CodeField.value = string.Empty;
            }

            if (_newUnityCodeField != null)
            {
                _newUnityCodeField.value = string.Empty;
            }

            RebuildLocaleOverrideRows();
            RefreshWorkflowState();
        }

        private void RemoveLocaleOverride(LocaleOverrideEntry entry)
        {
            if (entry == null)
            {
                return;
            }

            _localeOverrides.Remove(entry);
            RebuildLocaleOverrideRows();
            RefreshWorkflowState();
        }

        private Dictionary<string, string> BuildLocaleOverrideDictionary()
        {
            Dictionary<string, string> overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _localeOverrides.Count; i++)
            {
                string i2Code = _localeOverrides[i].I2Code != null ? _localeOverrides[i].I2Code.Trim() : string.Empty;
                string unityCode = _localeOverrides[i].UnityCode != null ? _localeOverrides[i].UnityCode.Trim() : string.Empty;
                if (i2Code.Length > 0 && unityCode.Length > 0 && !overrides.ContainsKey(i2Code))
                {
                    overrides.Add(i2Code, unityCode);
                }
            }

            return overrides;
        }

        private static List<string> ParseAssetSearchRoots(string value)
        {
            List<string> roots = new List<string>();
            if (string.IsNullOrEmpty(value))
            {
                return roots;
            }

            string[] pieces = value.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < pieces.Length; i++)
            {
                string root = pieces[i].Trim().Replace('\\', '/');
                if (root.Length > 0 && !roots.Contains(root))
                {
                    roots.Add(root);
                }
            }

            return roots;
        }

        private static string FormatSplitStrategyLabel(string value)
        {
            switch (value)
            {
                case "SingleTable":
                    return "Single table (put all terms together)";
                case "TopLevelPrefix":
                    return "Split by prefix before / (for example UI/Button)";
                case "CustomRegex":
                    return "Custom regular expression";
                default:
                    return value ?? string.Empty;
            }
        }

        private static TableSplitStrategy ParseSplitStrategy(string value)
        {
            TableSplitStrategy parsed;
            if (!string.IsNullOrEmpty(value) && Enum.TryParse(value, out parsed))
            {
                return parsed;
            }

            return TableSplitStrategy.TopLevelPrefix;
        }

        private void UpdateSplitStrategyVisibility()
        {
            TableSplitStrategy strategy = ParseSplitStrategy(_splitStrategyField != null ? _splitStrategyField.value : null);
            bool custom = strategy == TableSplitStrategy.CustomRegex;
            if (_customTableRegexField != null)
            {
                _customTableRegexField.style.display = custom ? DisplayStyle.Flex : DisplayStyle.None;
                _customTableRegexField.SetEnabled(custom);
            }

            if (_defaultTableNameField != null)
            {
                _defaultTableNameField.tooltip = strategy == TableSplitStrategy.SingleTable
                    ? "Every entry is written to this table."
                    : "Fallback table for unprefixed keys and keys the split rule cannot resolve.";
            }
        }

        private void UpdateRemoveI2Warning()
        {
            if (_removeI2Warning == null)
            {
                return;
            }

            bool enabled = _removeI2ComponentsToggle != null && _removeI2ComponentsToggle.value;
            _removeI2Warning.text = enabled
                ? "Destructive cleanup is enabled: reviewed I2 components will be removed after migration. This is off by default."
                : "Non-destructive default: I2 components stay in place unless you explicitly enable removal.";
        }

        private void RunPreviewFromSourceStep()
        {
            if (!ValidateMigrationInputs())
            {
                RefreshWorkflowState();
                return;
            }

            RunDryRunPreview();
            SetStep(1);
        }

        private void RunPreviewFromPreviewStep()
        {
            if (!ValidateMigrationInputs())
            {
                SetStep(0);
                RefreshWorkflowState();
                return;
            }

            RunDryRunPreview();
        }

        private void RunPreviewFromMigrateStep()
        {
            if (!ValidateMigrationInputs())
            {
                SetStep(0);
                RefreshWorkflowState();
                return;
            }

            RunDryRunPreview();
            SetStep(1);
        }

        private void ContinueToMigrate()
        {
            if (IsPreviewCurrent())
            {
                SetStep(2);
            }
            else
            {
                RefreshWorkflowState();
            }
        }

        private void SetStep(int stepIndex)
        {
            if (stepIndex < 0 || stepIndex >= StepPanelNames.Length)
            {
                return;
            }

            _activeStepIndex = stepIndex;
            for (int i = 0; i < StepPanelNames.Length; i++)
            {
                VisualElement panel = rootVisualElement.Q<VisualElement>(StepPanelNames[i]);
                if (panel != null)
                {
                    panel.style.display = i == stepIndex ? DisplayStyle.Flex : DisplayStyle.None;
                }

                Button button = rootVisualElement.Q<Button>(StepButtonNames[i]);
                if (button != null)
                {
                    button.EnableInClassList(ActiveStepClass, i == stepIndex);
                }
            }
        }

        private void RefreshWorkflowState()
        {
            bool inputsValid = ValidateMigrationInputs();
            bool current = IsPreviewCurrent();
            if (_applyReviewedPlanButton != null)
            {
                _applyReviewedPlanButton.SetEnabled(current);
            }

            if (_sourceNextPreviewButton != null)
            {
                _sourceNextPreviewButton.SetEnabled(inputsValid);
            }

            if (_sourceNextStatusLabel != null)
            {
                _sourceNextStatusLabel.text = inputsValid
                    ? "Ready. Preview is read-only and saves nothing to disk."
                    : string.Join(" ", _inputValidationErrors);
            }

            Button runDryRunButton = rootVisualElement.Q<Button>("run-dry-run-button");
            if (runDryRunButton != null)
            {
                runDryRunButton.SetEnabled(inputsValid);
            }

            if (_previewNextMigrateButton != null)
            {
                _previewNextMigrateButton.SetEnabled(current);
            }

            if (_previewNextStatusLabel != null)
            {
                if (!inputsValid)
                {
                    _previewNextStatusLabel.text = "Return to Source and fix the highlighted input before continuing.";
                }
                else if (_lastDryRunResult == null)
                {
                    _previewNextStatusLabel.text = "Run a dry-run preview before continuing.";
                }
                else if (!_lastDryRunResult.Succeeded)
                {
                    _previewNextStatusLabel.text = "Fix the preview errors before continuing.";
                }
                else if (!current)
                {
                    _previewNextStatusLabel.text = "Preview is stale. Re-run it before continuing.";
                }
                else
                {
                    _previewNextStatusLabel.text = "Preview is current. Nothing has been written.";
                }
            }

            if (_previewFreshnessBadge != null)
            {
                if (_lastDryRunResult == null)
                {
                    _previewFreshnessBadge.text = "No preview yet";
                    _previewFreshnessBadge.EnableInClassList(ReadyBadgeClass, false);
                    _previewFreshnessBadge.EnableInClassList(StaleBadgeClass, false);
                }
                else
                {
                    _previewFreshnessBadge.text = current ? "Preview ready" : "Stale — Re-run preview";
                    _previewFreshnessBadge.EnableInClassList(ReadyBadgeClass, current);
                    _previewFreshnessBadge.EnableInClassList(StaleBadgeClass, !current);
                }
            }

            if (_previewFreshnessDetails != null)
            {
                if (current)
                {
                    _previewFreshnessDetails.text = "The sources and plan-affecting options match the reviewed dry run.";
                }
                else if (!inputsValid)
                {
                    _previewFreshnessDetails.text = "Migration is blocked: " + string.Join(" ", _inputValidationErrors);
                }
                else if (_lastDryRunResult != null && !_lastDryRunResult.Succeeded)
                {
                    _previewFreshnessDetails.text = "The last preview did not succeed. Fix the problem and run it again.";
                }
                else if (_lastDryRunResult != null)
                {
                    _previewFreshnessDetails.text = string.IsNullOrEmpty(_previewFreshnessFailureReason)
                        ? "A source, scanned scene or prefab, destination asset, or plan-affecting option changed after the preview."
                        : _previewFreshnessFailureReason;
                }
                else
                {
                    _previewFreshnessDetails.text = "No successful dry-run preview has been reviewed yet.";
                }
            }

            MigrationPlan dryRunPlan = _lastDryRunResult != null ? _lastDryRunResult.Plan : null;
            UpdatePreviewState(_lastDryRunResult, dryRunPlan, current, inputsValid);
            UpdateMigratePanel(current);
            UpdateExportStatus();
        }

        private void UpdatePreviewPanel(MigrationResult result)
        {
            MigrationPlan plan = result != null ? result.Plan : null;

            if (_previewSummaryStrip != null)
            {
                _previewSummaryStrip.style.display = plan != null ? DisplayStyle.Flex : DisplayStyle.None;
                _previewSummaryStrip.Populate(plan);
            }

            if (_plannedActionsCard != null)
            {
                _plannedActionsCard.style.display = plan != null ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_plannedActionsView != null)
            {
                _plannedActionsView.Populate(plan);
            }

            List<ManualReviewItem> reviewItems = plan != null ? plan.ManualReviewItems : null;
            int reviewCount = reviewItems != null ? reviewItems.Count : 0;
            if (_previewReviewCard != null)
            {
                _previewReviewCard.style.display = reviewCount > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_previewReviewCountLabel != null)
            {
                _previewReviewCountLabel.text = reviewCount == 1
                    ? "1 item"
                    : Count(reviewCount) + " items";
            }

            UpdatePreviewState(result, plan, IsPreviewCurrent(), ValidateMigrationInputs());
            PopulateReviewList(_previewReviewList, reviewItems);
        }

        private void ScrollPreviewToManualReview()
        {
            if (_previewStepScroll != null &&
                _previewReviewCard != null &&
                _previewReviewCard.style.display != DisplayStyle.None)
            {
                _previewStepScroll.ScrollTo(_previewReviewCard);
            }
        }

        private void UpdatePreviewState(MigrationResult result, MigrationPlan plan, bool previewCurrent, bool inputsValid)
        {
            if (_previewStateBanner == null || _previewStateTitle == null || _previewStateDetails == null)
            {
                return;
            }

            _previewStateBanner.RemoveFromClassList("locsuite-state-empty");
            _previewStateBanner.RemoveFromClassList("locsuite-state-ready");
            _previewStateBanner.RemoveFromClassList("locsuite-state-warning");
            _previewStateBanner.RemoveFromClassList("locsuite-state-no-change");
            _previewStateBanner.RemoveFromClassList("locsuite-state-error");

            SetElementVisible(_previewJumpReviewButton, false);
            SetElementVisible(_previewBannerRerunButton, false);
            SetElementVisible(_previewBannerAddSourceButton, false);

            if (result == null)
            {
                _previewStateBanner.AddToClassList("locsuite-state-empty");
                _previewStateTitle.text = "No preview yet";
                _previewStateDetails.text = "Run a dry-run preview to see what will be created, changed, or left for manual review. Nothing is written until Step 3.";
                SetElementVisible(_previewBannerAddSourceButton, _sourcePaths.Count == 0);
                return;
            }

            if (!result.Succeeded)
            {
                _previewStateBanner.AddToClassList("locsuite-state-error");
                _previewStateTitle.text = "Preview needs attention";
                _previewStateDetails.text = result.Errors.Count > 0
                    ? string.Join("\n", result.Errors)
                    : "The dry-run preview did not complete.";
                SetElementVisible(_previewBannerRerunButton, true);
                if (_previewBannerRerunButton != null)
                {
                    _previewBannerRerunButton.text = "Try preview again";
                    _previewBannerRerunButton.SetEnabled(inputsValid);
                }

                return;
            }

            if (!previewCurrent)
            {
                _previewStateBanner.AddToClassList("locsuite-state-warning");
                _previewStateTitle.text = "Project changed since preview";
                string reason = !inputsValid
                    ? "Fix the highlighted input on Source: " + string.Join(" ", _inputValidationErrors)
                    : (!string.IsNullOrEmpty(_previewFreshnessFailureReason)
                        ? _previewFreshnessFailureReason
                        : "A source, scanned scene or prefab, destination asset, or plan-affecting option changed after the preview.");
                _previewStateDetails.text = reason + " Re-run preview to review the updated plan.";
                SetElementVisible(_previewBannerRerunButton, true);
                if (_previewBannerRerunButton != null)
                {
                    _previewBannerRerunButton.text = "Re-run preview";
                    _previewBannerRerunButton.SetEnabled(inputsValid);
                }

                return;
            }

            int reviewCount = plan != null && plan.ManualReviewItems != null ? plan.ManualReviewItems.Count : 0;
            if (plan != null && !PlanHasVisibleChanges(plan) && reviewCount == 0)
            {
                _previewStateBanner.AddToClassList("locsuite-state-no-change");
                _previewStateTitle.text = "No translation or component changes planned";
                _previewStateDetails.text = "All reviewed terms match your existing Unity Localization setup, and no components or C# references need changes. Go back to Source to add another file, or export reports.";
                SetElementVisible(_previewBannerAddSourceButton, true);
                return;
            }

            if (reviewCount > 0)
            {
                _previewStateBanner.AddToClassList("locsuite-state-warning");
                bool hasChanges = PlanHasVisibleChanges(plan);
                int writeCount = CountPlannedWrites(plan);
                _previewStateTitle.text = hasChanges
                    ? "Ready with manual review"
                    : "Manual review required";
                _previewStateDetails.text = hasChanges
                    ? "You can apply " + Count(writeCount) + " planned change(s) now, and " + Count(reviewCount) + " item(s) will stay skipped for manual review."
                    : Count(reviewCount) + " item(s) need a manual decision before migration. Nothing will be written automatically.";
                SetElementVisible(_previewJumpReviewButton, true);
                if (_previewJumpReviewButton != null)
                {
                    _previewJumpReviewButton.text = reviewCount == 1
                        ? "View 1 item"
                        : "View " + Count(reviewCount) + " items";
                }
            }
            else
            {
                _previewStateBanner.AddToClassList("locsuite-state-ready");
                _previewStateTitle.text = "Preview ready";
                _previewStateDetails.text = "The exact reviewed plan is ready. Nothing was written during preview.";
            }
        }

        private static bool PlanHasVisibleChanges(MigrationPlan plan)
        {
            return CountPlannedWrites(plan) > 0;
        }

        private static int CountPlannedWrites(MigrationPlan plan)
        {
            if (plan == null || plan.Summary == null)
            {
                return 0;
            }

            MigrationPlanSummary summary = plan.Summary;
            return summary.LocalesCreate +
                   summary.TablesCreate +
                   summary.EntriesAdd +
                   summary.EntriesUpdate +
                   summary.ComponentsMigrate;
        }

        private static void SetElementVisible(VisualElement element, bool visible)
        {
            if (element != null)
            {
                element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void UpdateMigratePanel(bool previewCurrent)
        {
            MigrationPlan plan = _lastDryRunResult != null ? _lastDryRunResult.Plan : null;
            if (_migrateBodyContainer != null)
            {
                _migrateBodyContainer.style.display = previewCurrent ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_migrateSummaryStrip != null)
            {
                _migrateSummaryStrip.Populate(plan);
            }

            if (_migratePlanSummaryText != null)
            {
                if (plan == null)
                {
                    _migratePlanSummaryText.text = "No reviewed plan is available yet.";
                }
                else
                {
                    _migratePlanSummaryText.text =
                        "Sources: " + Count(plan.Sources != null ? plan.Sources.Count : _lastPreviewSources.Count) + "\n" +
                        "Destination folder: " + DisplayValue(plan.OptionsSnapshot != null ? plan.OptionsSnapshot.OutputDirectory : string.Empty) + "\n" +
                        "Only the reviewed assets and components summarized above will be created or updated.";
                }
            }

            bool destructive = plan != null && plan.OptionsSnapshot != null && plan.OptionsSnapshot.RemoveI2ComponentsAfterMigration;
            if (_migrateDestructiveIndicator != null)
            {
                _migrateDestructiveIndicator.text = destructive
                    ? "Destructive mode: reviewed I2 components will be removed after migration."
                    : "Safe mode: existing I2 components stay untouched on scenes and prefabs.";
            }

            int manualReviewCount = plan != null && plan.ManualReviewItems != null ? plan.ManualReviewItems.Count : 0;
            if (_migrateManualReviewReminder != null)
            {
                _migrateManualReviewReminder.text = manualReviewCount > 0
                    ? "Manual review reminder: " + Count(manualReviewCount) +
                      " unresolved item(s) remain skipped automatically and stay listed in Report."
                    : "Manual review: no unresolved items require attention.";
            }

            if (_migrateStaleWarning != null)
            {
                _migrateStaleWarning.style.display = previewCurrent ? DisplayStyle.None : DisplayStyle.Flex;
            }

            if (!previewCurrent)
            {
                if (_migrateStaleTitle != null && _migrateStaleDetails != null)
                {
                    if (_lastDryRunResult == null)
                    {
                        _migrateStaleTitle.text = "Run a preview before migrating";
                        _migrateStaleDetails.text = "Go back to 2. Preview to run a read-only dry-run and review every planned change first.";
                    }
                    else if (!_lastDryRunResult.Succeeded)
                    {
                        _migrateStaleTitle.text = "Preview needs attention before migrating";
                        _migrateStaleDetails.text = "Fix the errors reported on 2. Preview and run a clean dry-run first.";
                    }
                    else
                    {
                        _migrateStaleTitle.text = "Project changed since your last preview";
                        _migrateStaleDetails.text = (string.IsNullOrEmpty(_previewFreshnessFailureReason)
                            ? "A source, scanned scene or prefab, destination asset, or plan-affecting option changed."
                            : _previewFreshnessFailureReason) +
                            " Re-run preview so you apply only the plan you inspected.";
                    }
                }
            }
        }

        private void UpdateReportPanel(MigrationResult result)
        {
            MigrationPlan plan = result != null && result.Plan != null ? result.Plan : _activePlan;
            List<ManualReviewItem> reviewItems = plan != null
                ? plan.ManualReviewItems
                : result != null ? result.ManualReviewItems : null;
            int reviewCount = reviewItems != null ? reviewItems.Count : 0;
            bool hasManualReview = result != null && HasUnresolvedReviewItems(result, plan);

            if (_reportStatusBadge != null)
            {
                string text = "No run yet";
                if (result != null)
                {
                    if (result.DryRun)
                    {
                        text = result.Succeeded
                            ? (hasManualReview ? "Dry-run · manual review" : "Dry-run preview ready")
                            : "Dry-run failed";
                    }
                    else
                    {
                        text = result.Succeeded
                            ? (hasManualReview ? "Applied with manual review" : "Migration succeeded")
                            : "Migration failed";
                    }
                }

                _reportStatusBadge.text = text;
                bool success = result != null && result.Succeeded && !hasManualReview;
                bool warning = result != null && result.Succeeded && hasManualReview;
                bool error = result != null && !result.Succeeded;
                _reportStatusBadge.EnableInClassList(SuccessBadgeClass, success);
                _reportStatusBadge.EnableInClassList(WarningBadgeClass, warning);
                _reportStatusBadge.EnableInClassList(ErrorBadgeClass, error);
            }

            if (_reportOutcomeHeadline != null)
            {
                if (result == null)
                {
                    _reportOutcomeHeadline.text = "Run a dry-run preview in Step 2, then apply the reviewed plan in Step 3.";
                }
                else if (result.DryRun)
                {
                    _reportOutcomeHeadline.text = result.Succeeded
                        ? (hasManualReview
                            ? "Dry-run preview complete — nothing written yet (" + Count(reviewCount) + " manual review item(s))."
                            : "Dry-run preview complete — nothing has been written to disk yet.")
                        : "Dry-run preview failed — review the error details below.";
                }
                else
                {
                    _reportOutcomeHeadline.text = result.Succeeded
                        ? (hasManualReview
                            ? "Migration applied — " + Count(reviewCount) + " item(s) still require your review below."
                            : "Migration complete — all planned localization updates succeeded cleanly.")
                        : "Migration failed — inspect the error details below.";
                }
            }

            UpdateReportKpis(result, plan);

            if (_reportSummaryText != null)
            {
                _reportSummaryText.text = result == null
                    ? "Run a dry-run preview, then apply the reviewed plan."
                    : BuildResultSummaryText(result);
            }

            bool hasErrors = result != null && result.Errors.Count > 0;
            if (_reportErrorsText != null)
            {
                _reportErrorsText.text = hasErrors ? string.Join("\n", result.Errors) : string.Empty;
            }

            if (_reportErrorBanner != null)
            {
                _reportErrorBanner.style.display = hasErrors ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_reportReviewedPlanFoldout != null)
            {
                _reportReviewedPlanFoldout.style.display = plan != null ? DisplayStyle.Flex : DisplayStyle.None;
                _reportReviewedPlanFoldout.value = false;
            }

            if (_reportPlanSummaryStrip != null)
            {
                _reportPlanSummaryStrip.Populate(plan);
            }

            if (_reportReviewCard != null)
            {
                _reportReviewCard.style.display = reviewCount > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_reportReviewCountLabel != null)
            {
                _reportReviewCountLabel.text = reviewCount == 1
                    ? "1 item"
                    : Count(reviewCount) + " items";
            }

            if (_reportPathsText != null)
            {
                if (result == null)
                {
                    _reportPathsText.text = string.Empty;
                }
                else if (string.IsNullOrEmpty(result.JsonReportPath) && string.IsNullOrEmpty(result.MarkdownReportPath))
                {
                    _reportPathsText.text = "Not exported yet. Click Export reports below to save migration-report.json and migration-report.md.";
                }
                else
                {
                    _reportPathsText.text =
                        "JSON report: " + DisplayPath(result.JsonReportPath) + "\n" +
                        "Markdown report: " + DisplayPath(result.MarkdownReportPath);
                }
            }

            PopulateReviewList(_reportReviewList, reviewItems);
            UpdateExportStatus();
        }

        private void UpdateReportKpis(MigrationResult result, MigrationPlan plan)
        {
            SetLabelText("report-kpi-run-value", result == null ? "None" : result.DryRun ? "Dry-run" : "Migration");
            if (plan == null || plan.Summary == null)
            {
                SetLabelText("report-kpi-locales-value", "0");
                SetLabelText("report-kpi-tables-value", "0");
                SetLabelText("report-kpi-entries-value", "0");
                SetLabelText("report-kpi-review-value", "0");
                return;
            }

            MigrationPlanSummary summary = plan.Summary;
            SetLabelText("report-kpi-locales-value", Count(summary.LocalesCreate) + " new / " + Count(summary.LocalesReuse) + " reused");
            SetLabelText("report-kpi-tables-value", Count(summary.TablesCreate) + " new / " + Count(summary.TablesReuse) + " reused");
            SetLabelText("report-kpi-entries-value", Count(summary.EntriesAdd) + " add / " + Count(summary.EntriesUpdate) + " update");
            SetLabelText("report-kpi-review-value", Count(plan.ManualReviewItems != null ? plan.ManualReviewItems.Count : 0));
        }

        private void SetLabelText(string elementName, string text)
        {
            Label label = rootVisualElement.Q<Label>(elementName);
            if (label != null)
            {
                label.text = text;
            }
        }

        private void PopulateReviewList(VisualElement container, List<ManualReviewItem> items)
        {
            if (container == null)
            {
                return;
            }

            container.Clear();
            if (items == null || items.Count == 0)
            {
                Label empty = new Label("No manual review items.");
                empty.AddToClassList("locsuite-empty-label");
                container.Add(empty);
                return;
            }

            int visibleCount = Math.Min(items.Count, MaxVisibleReviewItems);
            for (int i = 0; i < visibleCount; i++)
            {
                ManualReviewItem item = items[i];
                VisualElement row = new VisualElement();
                row.AddToClassList("locsuite-review-row");
                row.AddToClassList(SeverityClass(item.Severity));

                VisualElement header = new VisualElement();
                header.AddToClassList("locsuite-review-header");
                row.Add(header);

                VisualElement headerMeta = new VisualElement();
                headerMeta.AddToClassList("locsuite-review-header-meta");
                header.Add(headerMeta);

                Label severity = new Label(SeverityLabel(item.Severity));
                severity.AddToClassList("locsuite-severity-badge");
                headerMeta.Add(severity);

                Label title = new Label(FriendlyReviewCategory(item.Category));
                title.AddToClassList("locsuite-review-title");
                headerMeta.Add(title);

                string locateAssetPath = ResolveLocateAssetPath(item);
                if (!string.IsNullOrEmpty(locateAssetPath))
                {
                    Button locateButton = new Button(() => PingProjectAsset(locateAssetPath))
                    {
                        text = "Locate"
                    };
                    locateButton.AddToClassList("locsuite-secondary-button");
                    locateButton.AddToClassList("locsuite-compact-button");
                    header.Add(locateButton);
                }

                StringBuilder details = new StringBuilder();
                AppendDetail(details, "Source", item.SourcePath);
                AppendDetail(details, "Object", item.ObjectPath);
                AppendDetail(details, "Term", item.TermKey);
                AppendDetail(details, "Locale", item.LocaleCode);
                AppendDetail(details, "Original value", item.OriginalValue);
                AppendDetail(details, "Details", item.Details);

                if (details.Length > 0)
                {
                    Label detailLabel = new Label(details.ToString());
                    detailLabel.AddToClassList("locsuite-review-details");
                    row.Add(detailLabel);
                }

                if (!string.IsNullOrEmpty(item.SuggestedAction))
                {
                    Label nextStepLabel = new Label("Next step: " + item.SuggestedAction);
                    nextStepLabel.AddToClassList("locsuite-review-next-step");
                    row.Add(nextStepLabel);
                }

                container.Add(row);
            }

            if (items.Count > visibleCount)
            {
                Label overflowNote = new Label(
                    "Showing first " + Count(visibleCount) + " of " + Count(items.Count) +
                    " manual review items. Click Export reports to inspect every item.");
                overflowNote.AddToClassList("locsuite-help");
                container.Add(overflowNote);
            }
        }

        private static string ResolveLocateAssetPath(ManualReviewItem item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            if (IsLocatableProjectAsset(item.SourcePath))
            {
                return NormalizeProjectRelativeAssetPath(item.SourcePath);
            }

            return string.Empty;
        }

        private static bool IsLocatableProjectAsset(string path)
        {
            string normalized = NormalizeProjectRelativeAssetPath(path);
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            return normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) &&
                   AssetDatabase.LoadMainAssetAtPath(normalized) != null;
        }

        private static string NormalizeProjectRelativeAssetPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            string normalized = path.Trim().Replace('\\', '/');
            string projectRoot = Path.GetFullPath(Directory.GetCurrentDirectory()).Replace('\\', '/').TrimEnd('/');
            if (normalized.StartsWith(projectRoot + "/", StringComparison.OrdinalIgnoreCase))
            {
                return normalized.Substring(projectRoot.Length + 1);
            }

            return normalized;
        }

        private static void PingProjectAsset(string assetPath)
        {
            UnityEngine.Object asset = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (asset != null)
            {
                EditorGUIUtility.PingObject(asset);
                Selection.activeObject = asset;
            }
        }

        private static string BuildResultSummaryText(MigrationResult result)
        {
            StringBuilder builder = new StringBuilder();
            if (result.DryRun)
            {
                builder.Append(result.Succeeded
                    ? "Read-only preview finished with zero writes to Assets or ProjectSettings."
                    : "Dry-run preview stopped before completing.");
                return builder.ToString();
            }

            builder.Append(result.Succeeded
                ? "Written changes applied cleanly:"
                : "Migration did not complete cleanly. Partial counts below:");
            builder.Append('\n');
            builder.Append("Created locale assets: ").Append(Count(result.CreatedLocaleAssets.Count));
            builder.Append("   Table asset files recorded: ").Append(Count(result.CreatedTableAssets.Count));
            builder.Append('\n');
            builder.Append("Updated existing assets: ").Append(Count(result.MutatedAssetPaths.Count));
            builder.Append("   Modified entries: ").Append(Count(result.ModifiedEntries));
            builder.Append("   Modified components: ").Append(Count(result.ModifiedComponents));
            return builder.ToString();
        }

        private static bool HasUnresolvedReviewItems(MigrationResult result, MigrationPlan plan)
        {
            if (plan != null && plan.Summary != null &&
                (plan.Summary.EntriesSkipManualReview > 0 ||
                 plan.Summary.EntriesSkipUnsupportedType > 0 ||
                 plan.Summary.ComponentsSkipManualReview > 0 ||
                 plan.Summary.ReviewActionRequiredCount > 0))
            {
                return true;
            }

            return ContainsActionRequired(result != null ? result.ManualReviewItems : null) ||
                   ContainsActionRequired(plan != null ? plan.ManualReviewItems : null);
        }

        private static bool ContainsActionRequired(List<ManualReviewItem> items)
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

        private void RevealReportFolder()
        {
            if (!HasWrittenReportFiles())
            {
                if (_exportStatusLabel != null)
                {
                    _exportStatusLabel.text = "Export reports first. No written report folder exists yet.";
                }

                return;
            }

            EditorUtility.RevealInFinder(_writtenReportDirectory);
        }

        private void UpdateExportStatus()
        {
            bool hasPlan = _activePlan != null;
            bool hasWrittenFiles = HasWrittenReportFiles();

            if (_exportReportsButton != null)
            {
                _exportReportsButton.SetEnabled(hasPlan);
            }

            if (_revealReportFolderButton != null)
            {
                _revealReportFolderButton.SetEnabled(hasWrittenFiles);
            }

            if (_exportStatusLabel == null)
            {
                return;
            }

            if (!hasPlan)
            {
                _exportStatusLabel.text = ExportReportsDisabledReason;
            }
            else if (!string.IsNullOrEmpty(LastExportError))
            {
                _exportStatusLabel.text = LastExportError;
            }
            else if (hasWrittenFiles)
            {
                _exportStatusLabel.text = "Reports exported to " + _writtenReportDirectory;
            }
            else
            {
                _exportStatusLabel.text = "Reports ready to export.";
            }
        }

        private static string FriendlyReviewCategory(ManualReviewCategory category)
        {
            switch (category)
            {
                case ManualReviewCategory.PluralRule:
                    return "Plural rule needs manual Smart String";
                case ManualReviewCategory.GenderRule:
                    return "Gender rule needs manual Smart String";
                case ManualReviewCategory.ComplexParameter:
                    return "Complex parameter expression";
                case ManualReviewCategory.NestedParameter:
                    return "Nested parameter expression";
                case ManualReviewCategory.SecondaryTermFontOverride:
                    return "Secondary term or font override";
                case ManualReviewCategory.CustomCallback:
                    return "Custom I2 callback detected";
                case ManualReviewCategory.CSharpUsage:
                    return "C# script references I2 API";
                case ManualReviewCategory.MissingComponentTarget:
                    return "Missing component target or term";
                case ManualReviewCategory.UnmappedLanguageCode:
                    return "Unmapped I2 language code";
                case ManualReviewCategory.UnsupportedTermType:
                    return "Unsupported term asset type";
                case ManualReviewCategory.DuplicateTerm:
                    return "Duplicate term key";
                case ManualReviewCategory.YamlParseFallback:
                    return "Scene or prefab inspected via YAML fallback";
                case ManualReviewCategory.InvalidConfiguration:
                    return "Invalid migration setting";
                default:
                    return category.ToString();
            }
        }

        private static void AppendDetail(StringBuilder builder, string label, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            if (builder.Length > 0)
            {
                builder.Append('\n');
            }

            builder.Append(label).Append(": ").Append(value);
        }

        private static string SeverityClass(ManualReviewSeverity severity)
        {
            switch (severity)
            {
                case ManualReviewSeverity.Info:
                    return "locsuite-severity-info";
                case ManualReviewSeverity.Warning:
                    return "locsuite-severity-warning";
                case ManualReviewSeverity.ActionRequired:
                    return "locsuite-severity-action-required";
                default:
                    return "locsuite-severity-info";
            }
        }

        private static string SeverityLabel(ManualReviewSeverity severity)
        {
            switch (severity)
            {
                case ManualReviewSeverity.Info:
                    return "Info";
                case ManualReviewSeverity.Warning:
                    return "Warning";
                case ManualReviewSeverity.ActionRequired:
                    return "Action Required";
                default:
                    return severity.ToString();
            }
        }

        private static string Count(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string DisplayValue(string value)
        {
            return string.IsNullOrEmpty(value) ? "(empty)" : value.Replace('\n', ' ').Replace('\r', ' ');
        }

        private static string DisplayPath(string path)
        {
            return string.IsNullOrEmpty(path) ? "(not written)" : path;
        }

        private List<WorkspaceFingerprint> CaptureWorkspaceFingerprintsWithOrderedSources(MigrationPlan plan, MigrationOptions options)
        {
            List<WorkspaceFingerprint> fingerprints = CaptureWorkspaceFingerprints(plan, options);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < fingerprints.Count; i++)
            {
                seen.Add(BuildFingerprintKey(fingerprints[i]));
            }

            for (int i = 0; i < _sourcePaths.Count; i++)
            {
                AddWorkspaceFingerprint(fingerprints, seen, _sourcePaths[i], WorkspaceFingerprintKind.Source);
            }

            SortWorkspaceFingerprints(fingerprints);
            return fingerprints;
        }

        private static List<WorkspaceFingerprint> CaptureWorkspaceFingerprints(MigrationPlan plan, MigrationOptions options)
        {
            List<WorkspaceFingerprint> fingerprints = new List<WorkspaceFingerprint>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

            if (plan != null && plan.Sources != null)
            {
                for (int i = 0; i < plan.Sources.Count; i++)
                {
                    AddWorkspaceFingerprint(fingerprints, seen, plan.Sources[i], WorkspaceFingerprintKind.Source);
                }
            }

            List<string> scannedPaths = CollectScannedSceneAndPrefabPaths(plan, options);
            for (int i = 0; i < scannedPaths.Count; i++)
            {
                AddWorkspaceFingerprint(fingerprints, seen, scannedPaths[i], WorkspaceFingerprintKind.ScannedSceneOrPrefab);
            }

            List<string> destinationPaths = CollectDestinationAssetPaths(options);
            for (int i = 0; i < destinationPaths.Count; i++)
            {
                AddWorkspaceFingerprint(fingerprints, seen, destinationPaths[i], WorkspaceFingerprintKind.DestinationAsset);
            }

            SortWorkspaceFingerprints(fingerprints);
            return fingerprints;
        }

        private static void SortWorkspaceFingerprints(List<WorkspaceFingerprint> fingerprints)
        {
            fingerprints.Sort(delegate (WorkspaceFingerprint left, WorkspaceFingerprint right)
            {
                int path = string.CompareOrdinal(left.NormalizedPath, right.NormalizedPath);
                return path != 0 ? path : left.Kind.CompareTo(right.Kind);
            });
        }

        private static void AddWorkspaceFingerprint(
            List<WorkspaceFingerprint> fingerprints,
            HashSet<string> seen,
            string path,
            WorkspaceFingerprintKind kind)
        {
            WorkspaceFingerprint fingerprint = ComputeFileFingerprint(path, kind);
            string key = BuildFingerprintKey(fingerprint);
            if (seen.Add(key))
            {
                fingerprints.Add(fingerprint);
            }
        }

        private static List<string> CollectScannedSceneAndPrefabPaths(MigrationPlan plan, MigrationOptions options)
        {
            SortedSet<string> paths = new SortedSet<string>(StringComparer.Ordinal);
            if (plan != null && plan.Components != null)
            {
                for (int i = 0; i < plan.Components.Count; i++)
                {
                    PlannedComponentAction component = plan.Components[i];
                    if (component != null && !string.IsNullOrEmpty(component.AssetPath))
                    {
                        paths.Add(component.AssetPath.Replace('\\', '/'));
                    }
                }
            }

            if (options != null && options.ScanScenesAndPrefabs && options.AssetSearchRoots != null)
            {
                for (int i = 0; i < options.AssetSearchRoots.Count; i++)
                {
                    string canonicalRoot;
                    if (!IsCanonicalProjectAssetsPath(options.AssetSearchRoots[i], out canonicalRoot))
                    {
                        continue;
                    }

                    string fullRoot = ResolveFullPath(canonicalRoot);
                    if (string.IsNullOrEmpty(fullRoot))
                    {
                        continue;
                    }

                    if (File.Exists(fullRoot))
                    {
                        if (IsSceneOrPrefabPath(fullRoot))
                        {
                            paths.Add(canonicalRoot);
                        }

                        continue;
                    }

                    if (!Directory.Exists(fullRoot))
                    {
                        continue;
                    }

                    string[] files;
                    try
                    {
                        files = Directory.GetFiles(fullRoot, "*", SearchOption.AllDirectories);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
                    {
                        if (!IsSceneOrPrefabPath(files[fileIndex]))
                        {
                            continue;
                        }

                        string projectRelative;
                        if (TryGetProjectAssetRelativePath(files[fileIndex], out projectRelative))
                        {
                            paths.Add(projectRelative);
                        }
                    }
                }
            }

            return new List<string>(paths);
        }

        private static bool IsSceneOrPrefabPath(string path)
        {
            string extension = Path.GetExtension(path);
            return string.Equals(extension, ".prefab", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(extension, ".unity", StringComparison.OrdinalIgnoreCase);
        }

        private static List<string> CollectDestinationAssetPaths(MigrationOptions options)
        {
            SortedSet<string> paths = new SortedSet<string>(StringComparer.Ordinal);
            string canonicalOutputDirectory = null;
            if (options != null && IsCanonicalProjectAssetsPath(options.OutputDirectory, out canonicalOutputDirectory))
            {
                string fullOutputDirectory = ResolveFullPath(canonicalOutputDirectory);
                if (!string.IsNullOrEmpty(fullOutputDirectory) && Directory.Exists(fullOutputDirectory))
                {
                    string[] files;
                    try
                    {
                        files = Directory.GetFiles(fullOutputDirectory, "*.asset", SearchOption.AllDirectories);
                    }
                    catch (Exception)
                    {
                        files = new string[0];
                    }

                    for (int i = 0; i < files.Length; i++)
                    {
                        string projectRelative;
                        if (TryGetProjectAssetRelativePath(files[i], out projectRelative))
                        {
                            paths.Add(projectRelative);
                        }
                    }
                }
            }

            UnityEngine.Object activeSettings = LocalizationEditorSettings.ActiveLocalizationSettings;
            string settingsPath = activeSettings != null ? AssetDatabase.GetAssetPath(activeSettings) : string.Empty;
            if (!string.IsNullOrEmpty(settingsPath) &&
                string.Equals(Path.GetExtension(settingsPath), ".asset", StringComparison.OrdinalIgnoreCase) &&
                !IsSameOrNestedProjectPath(settingsPath.Replace('\\', '/'), canonicalOutputDirectory))
            {
                string canonicalSettingsPath;
                paths.Add(IsCanonicalProjectAssetsPath(settingsPath, out canonicalSettingsPath)
                    ? canonicalSettingsPath
                    : settingsPath.Replace('\\', '/'));
            }

            string[] localizationFilters =
            {
                "t:LocalizationSettings",
                "t:Locale",
                "t:StringTableCollection",
                "t:StringTable",
                "t:AssetTableCollection",
                "t:AssetTable",
                "t:SharedTableData"
            };
            for (int filterIndex = 0; filterIndex < localizationFilters.Length; filterIndex++)
            {
                string[] guids = AssetDatabase.FindAssets(localizationFilters[filterIndex]);
                if (guids == null)
                {
                    continue;
                }

                for (int guidIndex = 0; guidIndex < guids.Length; guidIndex++)
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(guids[guidIndex]);
                    string canonicalAssetPath;
                    if (!string.IsNullOrEmpty(assetPath) &&
                        string.Equals(Path.GetExtension(assetPath), ".asset", StringComparison.OrdinalIgnoreCase) &&
                        IsCanonicalProjectAssetsPath(assetPath, out canonicalAssetPath))
                    {
                        paths.Add(canonicalAssetPath);
                    }
                }
            }

            return new List<string>(paths);
        }

        private static bool IsSameOrNestedProjectPath(string path, string folder)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder))
            {
                return false;
            }

            string normalizedPath = path.Replace('\\', '/').TrimEnd('/');
            string normalizedFolder = folder.Replace('\\', '/').TrimEnd('/');
            return string.Equals(normalizedPath, normalizedFolder, StringComparison.Ordinal) ||
                   normalizedPath.StartsWith(normalizedFolder + "/", StringComparison.Ordinal);
        }

        private static WorkspaceFingerprint ComputeFileFingerprint(string path, WorkspaceFingerprintKind kind)
        {
            WorkspaceFingerprint fingerprint = new WorkspaceFingerprint
            {
                Kind = kind,
                NormalizedPath = NormalizeFingerprintPath(path),
                Exists = false,
                Length = -1L,
                LastWriteUtcTicks = 0L,
                Sha256Hex = string.Empty
            };

            if (string.IsNullOrEmpty(fingerprint.NormalizedPath))
            {
                return fingerprint;
            }

            try
            {
                string fullPath = ResolveFullPath(fingerprint.NormalizedPath);
                if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
                {
                    return fingerprint;
                }

                FileInfo info = new FileInfo(fullPath);
                byte[] bytes = File.ReadAllBytes(fullPath);
                byte[] hash;
                using (SHA256 sha = SHA256.Create())
                {
                    hash = sha.ComputeHash(bytes);
                }

                fingerprint.Exists = true;
                fingerprint.Length = info.Length;
                fingerprint.LastWriteUtcTicks = info.LastWriteTimeUtc.Ticks;
                fingerprint.Sha256Hex = BitConverter.ToString(hash);
            }
            catch (Exception)
            {
                fingerprint.Sha256Hex = "<unreadable>";
            }

            return fingerprint;
        }

        private static string NormalizeFingerprintPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            string fullPath = ResolveFullPath(path);
            string projectRelative;
            if (!string.IsNullOrEmpty(fullPath) && TryGetProjectAssetRelativePath(fullPath, out projectRelative))
            {
                return projectRelative;
            }

            return path.Replace('\\', '/');
        }

        private static bool WorkspaceFingerprintsMatch(
            IReadOnlyList<WorkspaceFingerprint> expected,
            IReadOnlyList<WorkspaceFingerprint> current,
            out string mismatchReason)
        {
            mismatchReason = string.Empty;
            if (expected == null || current == null || expected.Count == 0)
            {
                mismatchReason = "The dry-run workspace fingerprint is missing. Re-run the preview.";
                return false;
            }

            Dictionary<string, WorkspaceFingerprint> expectedByKey = IndexFingerprints(expected);
            Dictionary<string, WorkspaceFingerprint> currentByKey = IndexFingerprints(current);
            for (int i = 0; i < expected.Count; i++)
            {
                WorkspaceFingerprint expectedFingerprint = expected[i];
                string key = BuildFingerprintKey(expectedFingerprint);
                WorkspaceFingerprint currentFingerprint;
                if (!currentByKey.TryGetValue(key, out currentFingerprint))
                {
                    mismatchReason = DescribeFingerprintChange(expectedFingerprint.Kind, expectedFingerprint.NormalizedPath, "was deleted");
                    return false;
                }

                if (!FingerprintContentsMatch(expectedFingerprint, currentFingerprint))
                {
                    string change = expectedFingerprint.Exists && !currentFingerprint.Exists
                        ? "was deleted"
                        : !expectedFingerprint.Exists && currentFingerprint.Exists
                            ? "was added"
                            : "changed";
                    mismatchReason = DescribeFingerprintChange(expectedFingerprint.Kind, expectedFingerprint.NormalizedPath, change);
                    return false;
                }
            }

            for (int i = 0; i < current.Count; i++)
            {
                WorkspaceFingerprint currentFingerprint = current[i];
                if (!expectedByKey.ContainsKey(BuildFingerprintKey(currentFingerprint)))
                {
                    mismatchReason = DescribeFingerprintChange(currentFingerprint.Kind, currentFingerprint.NormalizedPath, "was added");
                    return false;
                }
            }

            return true;
        }

        private static Dictionary<string, WorkspaceFingerprint> IndexFingerprints(IReadOnlyList<WorkspaceFingerprint> fingerprints)
        {
            Dictionary<string, WorkspaceFingerprint> indexed = new Dictionary<string, WorkspaceFingerprint>(StringComparer.Ordinal);
            for (int i = 0; i < fingerprints.Count; i++)
            {
                indexed[BuildFingerprintKey(fingerprints[i])] = fingerprints[i];
            }

            return indexed;
        }

        private static string BuildFingerprintKey(WorkspaceFingerprint fingerprint)
        {
            return fingerprint.Kind.ToString() + "|" + fingerprint.NormalizedPath;
        }

        private static bool FingerprintContentsMatch(WorkspaceFingerprint left, WorkspaceFingerprint right)
        {
            return left.Exists == right.Exists &&
                   left.Length == right.Length &&
                   left.LastWriteUtcTicks == right.LastWriteUtcTicks &&
                   string.Equals(left.Sha256Hex, right.Sha256Hex, StringComparison.Ordinal);
        }

        private static string DescribeFingerprintChange(WorkspaceFingerprintKind kind, string path, string change)
        {
            string subject = kind == WorkspaceFingerprintKind.Source
                ? "I2 source"
                : kind == WorkspaceFingerprintKind.ScannedSceneOrPrefab
                    ? "Scanned scene or prefab"
                    : "Destination Localization asset";
            return subject + " " + change + " after the preview: " + path;
        }

        private enum WorkspaceFingerprintKind
        {
            Source = 0,
            ScannedSceneOrPrefab = 1,
            DestinationAsset = 2
        }

        private sealed class WorkspaceFingerprint
        {
            public WorkspaceFingerprintKind Kind;
            public string NormalizedPath = string.Empty;
            public bool Exists;
            public long Length;
            public long LastWriteUtcTicks;
            public string Sha256Hex = string.Empty;
        }

        private sealed class LocaleOverrideEntry
        {
            public string I2Code;
            public string UnityCode;

            public LocaleOverrideEntry(string i2Code, string unityCode)
            {
                I2Code = i2Code ?? string.Empty;
                UnityCode = unityCode ?? string.Empty;
            }
        }
    }
}
