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
        private readonly List<LocaleOverrideEntry> _localeOverrides = new List<LocaleOverrideEntry>();
        private readonly List<string> _inputValidationErrors = new List<string>();

        private VisualElement _rootContainer;
        private VisualElement _sourceListContainer;
        private VisualElement _localeOverridesContainer;
        private Label _sourceEmptyLabel;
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
        private Label _previewStatusLabel;
        private Label _previewSummaryText;
        private Label _previewActionsText;
        private VisualElement _previewReviewList;
        private VisualElement _previewStateBanner;
        private Label _previewStateTitle;
        private Label _previewStateDetails;
        private Label _previewFreshnessBadge;
        private Label _previewFreshnessDetails;
        private Button _applyReviewedPlanButton;
        private Label _migratePlanSummaryText;
        private Label _migrateDestructiveIndicator;
        private Label _migrateManualReviewReminder;
        private VisualElement _migrateStaleWarning;
        private Label _reportStatusBadge;
        private Label _reportSummaryText;
        private Label _reportErrorsText;
        private Label _reportPathsText;
        private VisualElement _reportErrorBanner;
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
        private string _outputPickerError = string.Empty;
        private string _reportPickerError = string.Empty;
        private string _assetRootsPickerError = string.Empty;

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
                _lastDryRunResult.Plan == null ||
                _lastPreviewSources.Count != _sourcePaths.Count)
            {
                _previewFreshnessFailureReason = "No successful dry-run preview has been reviewed yet.";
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
                UpdateReportPanel(_activeResult);
                if (_exportStatusLabel != null)
                {
                    _exportStatusLabel.text = "Reports exported to " + reportDirectory;
                }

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
                RefreshWorkflowState);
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

            Label label = new Label("Pick project asset");
            label.AddToClassList("locsuite-path-label");
            header.Add(label);

            Label projectBadge = new Label("Project");
            projectBadge.AddToClassList("locsuite-field-badge");
            projectBadge.AddToClassList("locsuite-field-badge-scope");
            header.Add(projectBadge);

            VisualElement row = new VisualElement();
            row.AddToClassList("locsuite-path-row");
            group.Add(row);

            _sourceAssetObjectField = new ObjectField
            {
                name = "source-asset-object-field",
                label = "Pick project asset",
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
                "Rewrites I2 numeric and replacement parameters into Unity Smart String placeholders before entries are compared or written.",
                out _convertParametersToggle);

            ReplaceOptionHost(
                "preserve-existing-option-host",
                "preserve-existing-option-row",
                "preserve-existing-toggle",
                "Preserve existing entries on rerun",
                "Keeps entries that already exist in Unity Localization unless the reviewed plan explicitly updates them.",
                out _preserveExistingToggle);

            ReplaceOptionHost(
                "scan-scenes-option-host",
                "scan-scenes-option-row",
                "scan-scenes-prefabs-toggle",
                "Scan scenes and prefabs",
                "Finds I2 Localize components in scenes and prefabs so the preview can plan Unity Localization component replacements.",
                out _scanScenesPrefabsToggle);

            ReplaceOptionHost(
                "scan-scripts-option-host",
                "scan-scripts-option-row",
                "scan-csharp-scripts-toggle",
                "Scan C# scripts",
                "Finds I2 API call sites in project scripts and adds review guidance without changing code during preview.",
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
            _sourceListContainer = rootVisualElement.Q<VisualElement>("source-list-container");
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
            _previewStatusLabel = rootVisualElement.Q<Label>("preview-status-label");
            _previewSummaryText = rootVisualElement.Q<Label>("preview-summary-text");
            _previewActionsText = rootVisualElement.Q<Label>("preview-actions-text");
            _previewReviewList = rootVisualElement.Q<VisualElement>("preview-review-list");
            _previewStateBanner = rootVisualElement.Q<VisualElement>("preview-state-banner");
            _previewStateTitle = rootVisualElement.Q<Label>("preview-state-title");
            _previewStateDetails = rootVisualElement.Q<Label>("preview-state-details");
            _previewFreshnessBadge = rootVisualElement.Q<Label>("preview-freshness-badge");
            _previewFreshnessDetails = rootVisualElement.Q<Label>("preview-freshness-details");
            _applyReviewedPlanButton = rootVisualElement.Q<Button>("apply-reviewed-plan-button");
            _migratePlanSummaryText = rootVisualElement.Q<Label>("migrate-plan-summary-text");
            _migrateDestructiveIndicator = rootVisualElement.Q<Label>("migrate-destructive-indicator");
            _migrateManualReviewReminder = rootVisualElement.Q<Label>("migrate-manual-review-reminder");
            _migrateStaleWarning = rootVisualElement.Q<VisualElement>("migrate-stale-warning");
            _reportStatusBadge = rootVisualElement.Q<Label>("report-status-badge");
            _reportSummaryText = rootVisualElement.Q<Label>("report-summary-text");
            _reportErrorsText = rootVisualElement.Q<Label>("report-errors-text");
            _reportPathsText = rootVisualElement.Q<Label>("report-paths-text");
            _reportErrorBanner = rootVisualElement.Q<VisualElement>("report-error-banner");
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
            HideHorizontalScroller("preview-actions-scroll");
            HideHorizontalScroller("preview-review-scroll");
            HideHorizontalScroller("report-review-scroll");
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
            if (string.IsNullOrEmpty(value))
            {
                _sourceInputError = string.Empty;
                return;
            }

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
            if (_sourcePaths.Count == 0)
            {
                return "Add at least one I2 source.";
            }

            for (int i = 0; i < _sourcePaths.Count; i++)
            {
                string fullPath = ResolveFullPath(_sourcePaths[i]);
                if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
                {
                    return "I2 source file is missing: " + _sourcePaths[i];
                }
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

        private void AddManualSourcePath()
        {
            if (_manualSourcePathField == null)
            {
                return;
            }

            if (AddSourcePath(_manualSourcePathField.value))
            {
                _manualSourcePathField.value = string.Empty;
                _sourceInputError = string.Empty;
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
                RefreshWorkflowState();
                return false;
            }

            _sourcePaths.Add(normalized);
            _sourceInputError = string.Empty;
            RebuildSourceList();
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
                RefreshWorkflowState();
                return;
            }

            string extension = Path.GetExtension(assetPath);
            if (!IsSupportedSourceExtension(extension))
            {
                _sourceInputError = "Unsupported project asset type '" + extension + "'. Use .asset, .prefab, .unity, .csv, .tsv, or .txt.";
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
            RebuildSourceList();
            RefreshWorkflowState();
        }

        private void RebuildSourceList()
        {
            if (_sourceListContainer == null)
            {
                return;
            }

            _sourceListContainer.Clear();
            for (int i = 0; i < _sourcePaths.Count; i++)
            {
                int capturedIndex = i;
                VisualElement row = new VisualElement();
                row.AddToClassList("locsuite-source-row");

                Label pathLabel = new Label((i + 1).ToString(CultureInfo.InvariantCulture) + ".  " + _sourcePaths[i]);
                pathLabel.AddToClassList("locsuite-source-path-label");
                row.Add(pathLabel);

                Button removeButton = new Button(() => RemoveSourceAt(capturedIndex))
                {
                    text = "×",
                    name = "remove-source-button-" + i.ToString(CultureInfo.InvariantCulture)
                };
                removeButton.AddToClassList("locsuite-remove-row-button");
                row.Add(removeButton);

                _sourceListContainer.Add(row);
            }

            if (_sourceEmptyLabel != null)
            {
                _sourceEmptyLabel.style.display = _sourcePaths.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_clearSourcesButton != null)
            {
                _clearSourcesButton.SetEnabled(_sourcePaths.Count > 0);
            }
        }

        private void RemoveSourceAt(int index)
        {
            if (index < 0 || index >= _sourcePaths.Count)
            {
                return;
            }

            _sourcePaths.RemoveAt(index);
            RebuildSourceList();
            RefreshWorkflowState();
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
                    ? "Ready. Preview is read-only and preserves every input."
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
                _previewFreshnessBadge.text = current ? "Preview ready" : "Stale — Re-run dry-run preview";
                _previewFreshnessBadge.EnableInClassList(ReadyBadgeClass, current);
                _previewFreshnessBadge.EnableInClassList(StaleBadgeClass, !current);
            }

            if (_previewFreshnessDetails != null)
            {
                if (current)
                {
                    _previewFreshnessDetails.text = "The sources and plan-affecting options still match the reviewed dry run.";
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

            UpdateMigratePanel(current);

            if (_exportReportsButton != null)
            {
                _exportReportsButton.SetEnabled(_activePlan != null);
            }

            if (_revealReportFolderButton != null)
            {
                _revealReportFolderButton.SetEnabled(true);
            }

            if (_exportStatusLabel != null && _activePlan == null)
            {
                _exportStatusLabel.text = ExportReportsDisabledReason;
            }
        }

        private void UpdatePreviewPanel(MigrationResult result)
        {
            if (_previewStatusLabel != null)
            {
                if (result == null)
                {
                    _previewStatusLabel.text = "No preview has run yet.";
                }
                else if (result.Succeeded)
                {
                    _previewStatusLabel.text = "Preview ready. Nothing was written.";
                }
                else
                {
                    _previewStatusLabel.text = "Preview failed. Review the errors below.";
                }
            }

            MigrationPlan plan = result != null ? result.Plan : null;
            if (_previewSummaryText != null)
            {
                _previewSummaryText.text = plan != null
                    ? BuildSummaryText(plan.Summary)
                    : result != null && result.Errors.Count > 0
                        ? "Errors\n" + string.Join("\n", result.Errors)
                        : "No plan is available yet.";
            }

            if (_previewActionsText != null)
            {
                _previewActionsText.text = plan != null
                    ? BuildPlannedActionsText(plan)
                    : string.Empty;
            }

            UpdatePreviewState(result, plan);
            PopulateReviewList(_previewReviewList, plan != null ? plan.ManualReviewItems : null);
        }

        private void UpdatePreviewState(MigrationResult result, MigrationPlan plan)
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

            if (result == null)
            {
                _previewStateBanner.AddToClassList("locsuite-state-empty");
                _previewStateTitle.text = "No preview yet";
                _previewStateDetails.text = "Run a dry-run preview to inspect the planned migration. Nothing is written.";
                return;
            }

            if (!result.Succeeded)
            {
                _previewStateBanner.AddToClassList("locsuite-state-error");
                _previewStateTitle.text = "Preview needs attention";
                _previewStateDetails.text = result.Errors.Count > 0
                    ? string.Join("\n", result.Errors)
                    : "The dry-run preview did not complete.";
                return;
            }

            int reviewCount = plan != null && plan.ManualReviewItems != null ? plan.ManualReviewItems.Count : 0;
            if (plan != null && !PlanHasVisibleChanges(plan) && reviewCount == 0)
            {
                _previewStateBanner.AddToClassList("locsuite-state-no-change");
                _previewStateTitle.text = "No changes planned";
                _previewStateDetails.text = "The reviewed sources produced zero adds, updates, and component rewrites. You can still inspect the plan or export reports.";
                return;
            }

            if (reviewCount > 0)
            {
                _previewStateBanner.AddToClassList("locsuite-state-warning");
                _previewStateTitle.text = PlanHasVisibleChanges(plan)
                    ? "Ready with manual review"
                    : "Manual review required";
                _previewStateDetails.text = reviewCount.ToString(CultureInfo.InvariantCulture) +
                    " item(s) need a human decision. Unresolved plural or unsupported items stay skipped.";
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
            if (plan == null || plan.Summary == null)
            {
                return false;
            }

            MigrationPlanSummary summary = plan.Summary;
            return summary.LocalesCreate > 0 ||
                   summary.TablesCreate > 0 ||
                   summary.EntriesAdd > 0 ||
                   summary.EntriesUpdate > 0 ||
                   summary.ComponentsMigrate > 0;
        }

        private void UpdateMigratePanel(bool previewCurrent)
        {
            MigrationPlan plan = _lastDryRunResult != null ? _lastDryRunResult.Plan : null;
            if (_migratePlanSummaryText != null)
            {
                if (plan == null)
                {
                    _migratePlanSummaryText.text = "No reviewed plan is available yet.";
                }
                else
                {
                    MigrationPlanSummary summary = plan.Summary;
                    _migratePlanSummaryText.text =
                        "Sources: " + Count(plan.Sources != null ? plan.Sources.Count : _lastPreviewSources.Count) + "\n" +
                        "Destination folder: " + DisplayValue(plan.OptionsSnapshot != null ? plan.OptionsSnapshot.OutputDirectory : string.Empty) + "\n" +
                        "Locales planned: " + Count(plan.Locales != null ? plan.Locales.Count : 0) +
                        "   Tables planned: " + Count(plan.Tables != null ? plan.Tables.Count : 0) + "\n" +
                        "Entries planned: " + Count(plan.Entries != null ? plan.Entries.Count : 0) +
                        "   Components planned: " + Count(plan.Components != null ? plan.Components.Count : 0) + "\n" +
                        "Writes: locales create " + Count(summary.LocalesCreate) +
                        ", tables create " + Count(summary.TablesCreate) +
                        ", entries add " + Count(summary.EntriesAdd) +
                        ", entries update " + Count(summary.EntriesUpdate) +
                        ", components migrate " + Count(summary.ComponentsMigrate);
                }
            }

            bool destructive = plan != null && plan.OptionsSnapshot != null && plan.OptionsSnapshot.RemoveI2ComponentsAfterMigration;
            if (_migrateDestructiveIndicator != null)
            {
                _migrateDestructiveIndicator.text = destructive
                    ? "Destructive I2 removal is part of the reviewed plan."
                    : "Safe mode: I2 components stay in place after migration.";
            }

            int manualReviewCount = plan != null && plan.ManualReviewItems != null ? plan.ManualReviewItems.Count : 0;
            if (_migrateManualReviewReminder != null)
            {
                _migrateManualReviewReminder.text = manualReviewCount > 0
                    ? "Manual review reminder: " + manualReviewCount.ToString(CultureInfo.InvariantCulture) +
                      " unresolved item(s) remain visible in Preview and Report. Applying the plan does not hide them."
                    : "Manual review: no unresolved items in the reviewed plan.";
            }

            if (_migrateStaleWarning != null)
            {
                _migrateStaleWarning.style.display = previewCurrent ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        private void UpdateReportPanel(MigrationResult result)
        {
            MigrationPlan plan = result != null && result.Plan != null ? result.Plan : _activePlan;
            if (result != null)
            {
                plan = result.Plan != null ? result.Plan : plan;
            }

            if (_reportStatusBadge != null)
            {
                bool hasManualReview = result != null && HasUnresolvedReviewItems(result, plan);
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

            UpdateReportKpis(result, plan);

            if (_reportSummaryText != null)
            {
                if (result == null)
                {
                    _reportSummaryText.text = "Run a dry-run preview, then apply the reviewed plan.";
                }
                else
                {
                    _reportSummaryText.text = BuildResultSummaryText(result);
                }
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

            if (_reportPathsText != null)
            {
                if (result == null)
                {
                    _reportPathsText.text = string.Empty;
                }
                else
                {
                    _reportPathsText.text =
                        "JSON report: " + DisplayPath(result.JsonReportPath) + "\n" +
                        "Markdown report: " + DisplayPath(result.MarkdownReportPath);
                }
            }

            PopulateReviewList(_reportReviewList, plan != null ? plan.ManualReviewItems : null);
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

            for (int i = 0; i < items.Count; i++)
            {
                ManualReviewItem item = items[i];
                VisualElement row = new VisualElement();
                row.AddToClassList("locsuite-review-row");
                row.AddToClassList(SeverityClass(item.Severity));

                Label severity = new Label(SeverityLabel(item.Severity));
                severity.AddToClassList("locsuite-severity-badge");
                row.Add(severity);

                Label title = new Label(item.Category.ToString());
                title.AddToClassList("locsuite-review-title");
                row.Add(title);

                StringBuilder details = new StringBuilder();
                AppendDetail(details, "Source", item.SourcePath);
                AppendDetail(details, "Object", item.ObjectPath);
                AppendDetail(details, "Term", item.TermKey);
                AppendDetail(details, "Locale", item.LocaleCode);
                AppendDetail(details, "Value", item.OriginalValue);
                AppendDetail(details, "Suggested action", item.SuggestedAction);
                AppendDetail(details, "Details", item.Details);

                Label detailLabel = new Label(details.ToString());
                detailLabel.AddToClassList("locsuite-review-details");
                row.Add(detailLabel);

                container.Add(row);
            }
        }

        private static string BuildSummaryText(MigrationPlanSummary summary)
        {
            if (summary == null)
            {
                return "No summary is available.";
            }

            return
                "Locales: create " + Count(summary.LocalesCreate) +
                ", reuse " + Count(summary.LocalesReuse) +
                ", skip disabled " + Count(summary.LocalesSkipDisabled) +
                ", unmapped " + Count(summary.LocalesUnmapped) + "\n" +
                "Tables: create " + Count(summary.TablesCreate) +
                ", reuse " + Count(summary.TablesReuse) + "\n" +
                "Entries: add " + Count(summary.EntriesAdd) +
                ", update " + Count(summary.EntriesUpdate) +
                ", skip existing " + Count(summary.EntriesSkipExisting) +
                ", unchanged " + Count(summary.EntriesUnchanged) +
                ", skip unsupported " + Count(summary.EntriesSkipUnsupportedType) +
                ", skip manual review " + Count(summary.EntriesSkipManualReview) + "\n" +
                "Components: migrate " + Count(summary.ComponentsMigrate) +
                ", already migrated " + Count(summary.ComponentsAlreadyMigrated) +
                ", skip for review " + Count(summary.ComponentsSkipManualReview) + "\n" +
                "C# call sites: " + Count(summary.CSharpUsageCount) + "\n" +
                "Manual review: info " + Count(summary.ReviewInfoCount) +
                ", warning " + Count(summary.ReviewWarningCount) +
                ", action required " + Count(summary.ReviewActionRequiredCount);
        }

        private static string BuildResultSummaryText(MigrationResult result)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append(result.DryRun ? "Dry-run" : "Migration");
            builder.Append(result.Succeeded ? " completed without errors." : " did not complete cleanly.");
            builder.Append('\n');
            builder.Append("Applied changes:\n");
            builder.Append("  Created locale assets: ").Append(result.CreatedLocaleAssets.Count.ToString(CultureInfo.InvariantCulture));
            builder.Append("   Created table assets: ").Append(result.CreatedTableAssets.Count.ToString(CultureInfo.InvariantCulture));
            builder.Append('\n');
            builder.Append("  Mutated existing assets: ").Append(result.MutatedAssetPaths.Count.ToString(CultureInfo.InvariantCulture));
            builder.Append("   Modified entries: ").Append(result.ModifiedEntries.ToString(CultureInfo.InvariantCulture));
            builder.Append("   Modified components: ").Append(result.ModifiedComponents.ToString(CultureInfo.InvariantCulture));
            if (result.Plan != null)
            {
                builder.Append('\n').Append("Reviewed plan counts:\n").Append(BuildSummaryText(result.Plan.Summary));
            }

            return builder.ToString();
        }

        private static string BuildPlannedActionsText(MigrationPlan plan)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("LOCALES\n");
            if (plan.Locales.Count == 0)
            {
                builder.Append("  None\n");
            }

            for (int i = 0; i < plan.Locales.Count; i++)
            {
                PlannedLocaleAction locale = plan.Locales[i];
                builder.Append("  ").Append(locale.Action).Append("  ")
                    .Append(DisplayValue(locale.SourceName)).Append(" [").Append(DisplayValue(locale.SourceCode)).Append("]")
                    .Append(" to ").Append(DisplayValue(locale.ResolvedLocaleCode)).Append('\n');
            }

            builder.Append("\nTABLES\n");
            if (plan.Tables.Count == 0)
            {
                builder.Append("  None\n");
            }

            for (int i = 0; i < plan.Tables.Count; i++)
            {
                PlannedTableAction table = plan.Tables[i];
                builder.Append("  ").Append(table.Action).Append("  ").Append(DisplayValue(table.TableName)).Append('\n');
            }

            builder.Append("\nENTRIES\n");
            if (plan.Entries.Count == 0)
            {
                builder.Append("  None\n");
            }

            int entryCount = Math.Min(plan.Entries.Count, 160);
            for (int i = 0; i < entryCount; i++)
            {
                PlannedEntryAction entry = plan.Entries[i];
                builder.Append("  ").Append(DescribeEntryAction(entry.Action)).Append("  ")
                    .Append(DisplayValue(entry.TableName)).Append(" / ").Append(DisplayValue(entry.EntryKey))
                    .Append(" [").Append(DisplayValue(entry.LocaleCode)).Append("]  ")
                    .Append(DisplayValue(entry.ConvertedValue)).Append('\n');
            }

            if (plan.Entries.Count > entryCount)
            {
                builder.Append("  ... ").Append((plan.Entries.Count - entryCount).ToString(CultureInfo.InvariantCulture))
                    .Append(" more entries. Export the report for the full list.\n");
            }

            builder.Append("\nCOMPONENTS\n");
            if (plan.Components.Count == 0)
            {
                builder.Append("  None\n");
            }

            for (int i = 0; i < plan.Components.Count; i++)
            {
                PlannedComponentAction component = plan.Components[i];
                builder.Append("  ").Append(component.Action).Append("  ")
                    .Append(DisplayValue(component.AssetPath)).Append("  ")
                    .Append(DisplayValue(component.HierarchyPath)).Append("  ")
                    .Append(DisplayValue(component.PrimaryTerm)).Append('\n');
            }

            builder.Append("\nC# CALL SITES\n");
            if (plan.CSharpUsages.Count == 0)
            {
                builder.Append("  None\n");
            }

            for (int i = 0; i < plan.CSharpUsages.Count; i++)
            {
                PlannedCSharpUsage usage = plan.CSharpUsages[i];
                builder.Append("  ").Append(DisplayValue(usage.AssetPath)).Append(':')
                    .Append(usage.LineNumber.ToString(CultureInfo.InvariantCulture)).Append("  ")
                    .Append(DisplayValue(usage.Symbol)).Append('\n');
            }

            return builder.ToString();
        }

        private static string DescribeEntryAction(EntryActionKind action)
        {
            return action == EntryActionKind.SkipManualReview
                ? "Skipped · plural review required"
                : action.ToString();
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
            string reportDirectory = ResolveReportDirectory();
            if (string.IsNullOrEmpty(reportDirectory) || !Directory.Exists(reportDirectory))
            {
                if (_exportStatusLabel != null)
                {
                    _exportStatusLabel.text = "The report folder does not exist yet.";
                }

                return;
            }

            EditorUtility.RevealInFinder(reportDirectory);
        }

        private void UpdateExportStatus()
        {
            if (_exportStatusLabel != null)
            {
                _exportStatusLabel.text = string.IsNullOrEmpty(LastExportError)
                    ? string.Empty
                    : LastExportError;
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
