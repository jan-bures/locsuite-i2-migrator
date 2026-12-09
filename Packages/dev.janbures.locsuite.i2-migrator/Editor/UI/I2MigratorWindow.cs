using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using LocSuite.I2Migrator.Editor.Execution;
using LocSuite.I2Migrator.Editor.Model;
using UnityEditor;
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
        private const string ErrorBadgeClass = "locsuite-badge-error";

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

        private readonly List<string> _sourcePaths = new List<string>();
        private readonly List<LocaleOverrideEntry> _localeOverrides = new List<LocaleOverrideEntry>();

        private VisualElement _rootContainer;
        private VisualElement _sourceListContainer;
        private VisualElement _localeOverridesContainer;
        private Label _sourceEmptyLabel;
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
        private Label _previewFreshnessBadge;
        private Label _previewFreshnessDetails;
        private Button _applyReviewedPlanButton;
        private Label _reportStatusBadge;
        private Label _reportSummaryText;
        private Label _reportErrorsText;
        private Label _reportPathsText;
        private VisualElement _reportReviewList;
        private Button _exportReportsButton;
        private Button _revealReportFolderButton;
        private Label _exportStatusLabel;

        private MigrationResult _lastDryRunResult;
        private MigrationResult _lastExecutionResult;
        private MigrationResult _activeResult;
        private MigrationPlan _activePlan;
        private List<string> _lastPreviewSources = new List<string>();
        private List<SourceFingerprint> _lastPreviewSourceFingerprints = new List<SourceFingerprint>();
        private int _activeStepIndex;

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
            window.minSize = new Vector2(720f, 540f);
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

        /// <summary>Adds a source path if it is non-empty and not already present.</summary>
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

            int index = _sourcePaths.IndexOf(sourcePath);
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
            if (_lastDryRunResult == null ||
                !_lastDryRunResult.Succeeded ||
                _lastDryRunResult.Plan == null ||
                _lastPreviewSources.Count != _sourcePaths.Count ||
                _lastPreviewSourceFingerprints.Count != _sourcePaths.Count)
            {
                return false;
            }

            for (int i = 0; i < _sourcePaths.Count; i++)
            {
                if (!string.Equals(_lastPreviewSources[i], _sourcePaths[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            List<SourceFingerprint> currentFingerprints = CaptureSourceFingerprints(_sourcePaths);
            if (!FingerprintsMatch(_lastPreviewSourceFingerprints, currentFingerprints))
            {
                return false;
            }

            return MigrationPlanner.AreOptionsEquivalent(_lastDryRunResult.Plan.OptionsSnapshot, BuildCurrentOptions());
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
            _lastPreviewSourceFingerprints = result.Succeeded
                ? CaptureSourceFingerprints(_sourcePaths)
                : new List<SourceFingerprint>();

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
                LastExportError = "Run a dry-run preview before exporting reports.";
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
            _convertParametersToggle = rootVisualElement.Q<Toggle>("convert-parameters-toggle");
            _preserveExistingToggle = rootVisualElement.Q<Toggle>("preserve-existing-toggle");
            _removeI2ComponentsToggle = rootVisualElement.Q<Toggle>("remove-i2-components-toggle");
            _removeI2Warning = rootVisualElement.Q<Label>("remove-i2-warning");
            _includeDisabledLanguagesToggle = rootVisualElement.Q<Toggle>("include-disabled-languages-toggle");
            _scanScenesPrefabsToggle = rootVisualElement.Q<Toggle>("scan-scenes-prefabs-toggle");
            _scanCSharpScriptsToggle = rootVisualElement.Q<Toggle>("scan-csharp-scripts-toggle");
            _newI2CodeField = rootVisualElement.Q<TextField>("new-i2-code-field");
            _newUnityCodeField = rootVisualElement.Q<TextField>("new-unity-code-field");
            _previewStatusLabel = rootVisualElement.Q<Label>("preview-status-label");
            _previewSummaryText = rootVisualElement.Q<Label>("preview-summary-text");
            _previewActionsText = rootVisualElement.Q<Label>("preview-actions-text");
            _previewReviewList = rootVisualElement.Q<VisualElement>("preview-review-list");
            _previewFreshnessBadge = rootVisualElement.Q<Label>("preview-freshness-badge");
            _previewFreshnessDetails = rootVisualElement.Q<Label>("preview-freshness-details");
            _applyReviewedPlanButton = rootVisualElement.Q<Button>("apply-reviewed-plan-button");
            _reportStatusBadge = rootVisualElement.Q<Label>("report-status-badge");
            _reportSummaryText = rootVisualElement.Q<Label>("report-summary-text");
            _reportErrorsText = rootVisualElement.Q<Label>("report-errors-text");
            _reportPathsText = rootVisualElement.Q<Label>("report-paths-text");
            _reportReviewList = rootVisualElement.Q<VisualElement>("report-review-list");
            _exportReportsButton = rootVisualElement.Q<Button>("export-reports-button");
            _revealReportFolderButton = rootVisualElement.Q<Button>("reveal-report-folder-button");
            _exportStatusLabel = rootVisualElement.Q<Label>("export-status-label");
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
        }

        private void WireCallbacks()
        {
            Button browseButton = rootVisualElement.Q<Button>("browse-source-button");
            if (browseButton != null)
            {
                browseButton.clicked += BrowseForSource;
            }

            Button addSourceButton = rootVisualElement.Q<Button>("add-source-path-button");
            if (addSourceButton != null)
            {
                addSourceButton.clicked += AddManualSourcePath;
            }

            Button clearSourcesButton = rootVisualElement.Q<Button>("clear-sources-button");
            if (clearSourcesButton != null)
            {
                clearSourcesButton.clicked += ClearSources;
            }

            Button addOverrideButton = rootVisualElement.Q<Button>("add-locale-override-button");
            if (addOverrideButton != null)
            {
                addOverrideButton.clicked += AddLocaleOverride;
            }

            Button runDryRunButton = rootVisualElement.Q<Button>("run-dry-run-button");
            if (runDryRunButton != null)
            {
                runDryRunButton.clicked += RunDryRunPreview;
            }

            if (_applyReviewedPlanButton != null)
            {
                _applyReviewedPlanButton.clicked += ApplyReviewedPlan;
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
                    stepButton.clicked += () => SetStep(capturedIndex);
                }
            }

            RegisterOptionField(_outputDirectoryField);
            RegisterOptionField(_reportOutputDirectoryField);
            RegisterOptionField(_defaultTableNameField);
            RegisterOptionField(_customTableRegexField);
            RegisterOptionField(_assetSearchRootsField);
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

        private void BrowseForSource()
        {
            string selected = EditorUtility.OpenFilePanel(
                "Choose an I2 source",
                "Assets",
                "asset,prefab,unity,csv,tsv,txt");
            if (!string.IsNullOrEmpty(selected))
            {
                AddSourcePath(selected);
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
            }
        }

        private bool AddSourcePath(string sourcePath)
        {
            if (string.IsNullOrEmpty(sourcePath))
            {
                return false;
            }

            string normalized = sourcePath.Trim().Replace('\\', '/');
            if (normalized.Length == 0 || _sourcePaths.Contains(normalized))
            {
                return false;
            }

            _sourcePaths.Add(normalized);
            RebuildSourceList();
            RefreshWorkflowState();
            return true;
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
            bool current = IsPreviewCurrent();
            if (_applyReviewedPlanButton != null)
            {
                _applyReviewedPlanButton.SetEnabled(current);
            }

            if (_previewFreshnessBadge != null)
            {
                _previewFreshnessBadge.text = current ? "Preview Ready" : "Stale — Re-run Dry-Run Preview";
                _previewFreshnessBadge.EnableInClassList(ReadyBadgeClass, current);
                _previewFreshnessBadge.EnableInClassList(StaleBadgeClass, !current);
            }

            if (_previewFreshnessDetails != null)
            {
                if (current)
                {
                    _previewFreshnessDetails.text = "The sources and plan-affecting options still match the reviewed dry run.";
                }
                else if (_lastDryRunResult != null && !_lastDryRunResult.Succeeded)
                {
                    _previewFreshnessDetails.text = "The last preview did not succeed. Fix the problem and run it again.";
                }
                else if (_lastDryRunResult != null)
                {
                    _previewFreshnessDetails.text = "A source or plan-affecting option changed after the preview.";
                }
                else
                {
                    _previewFreshnessDetails.text = "No successful dry-run preview has been reviewed yet.";
                }
            }

            if (_exportReportsButton != null)
            {
                _exportReportsButton.SetEnabled(_activePlan != null);
            }

            if (_revealReportFolderButton != null)
            {
                _revealReportFolderButton.SetEnabled(true);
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
                    : "No plan is available yet.";
            }

            if (_previewActionsText != null)
            {
                _previewActionsText.text = plan != null
                    ? BuildPlannedActionsText(plan)
                    : string.Empty;
            }

            PopulateReviewList(_previewReviewList, plan != null ? plan.ManualReviewItems : null);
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
                string text = "No run yet";
                if (result != null)
                {
                    if (result.DryRun)
                    {
                        text = result.Succeeded ? "Dry-run preview ready" : "Dry-run failed";
                    }
                    else
                    {
                        text = result.Succeeded ? "Migration succeeded" : "Migration failed";
                    }
                }

                _reportStatusBadge.text = text;
                bool success = result != null && result.Succeeded;
                bool error = result != null && !result.Succeeded;
                _reportStatusBadge.EnableInClassList(SuccessBadgeClass, success);
                _reportStatusBadge.EnableInClassList(ErrorBadgeClass, error);
            }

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

            if (_reportErrorsText != null)
            {
                _reportErrorsText.text = result != null && result.Errors.Count > 0
                    ? "Errors\n" + string.Join("\n", result.Errors)
                    : string.Empty;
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
            RefreshWorkflowState();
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

            int count = Math.Min(items.Count, 200);
            for (int i = 0; i < count; i++)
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

            if (items.Count > count)
            {
                Label more = new Label("Showing " + count.ToString(CultureInfo.InvariantCulture) + " of " +
                                       items.Count.ToString(CultureInfo.InvariantCulture) + " review items. Export the report for the full list.");
                more.AddToClassList("locsuite-empty-label");
                container.Add(more);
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
                ", skip unsupported " + Count(summary.EntriesSkipUnsupportedType) + "\n" +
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
            builder.Append("Created locale assets: ").Append(result.CreatedLocaleAssets.Count.ToString(CultureInfo.InvariantCulture));
            builder.Append("   Created table assets: ").Append(result.CreatedTableAssets.Count.ToString(CultureInfo.InvariantCulture));
            builder.Append('\n');
            builder.Append("Mutated existing assets: ").Append(result.MutatedAssetPaths.Count.ToString(CultureInfo.InvariantCulture));
            builder.Append("   Modified entries: ").Append(result.ModifiedEntries.ToString(CultureInfo.InvariantCulture));
            builder.Append("   Modified components: ").Append(result.ModifiedComponents.ToString(CultureInfo.InvariantCulture));
            if (result.Plan != null)
            {
                builder.Append('\n').Append(BuildSummaryText(result.Plan.Summary));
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
                    .Append(" -> ").Append(DisplayValue(locale.ResolvedLocaleCode)).Append('\n');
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
                builder.Append("  ").Append(entry.Action).Append("  ")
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

        private static List<SourceFingerprint> CaptureSourceFingerprints(IReadOnlyList<string> sourcePaths)
        {
            List<SourceFingerprint> list = new List<SourceFingerprint>();
            if (sourcePaths == null)
            {
                return list;
            }

            for (int i = 0; i < sourcePaths.Count; i++)
            {
                list.Add(CaptureSourceFingerprint(sourcePaths[i]));
            }

            return list;
        }

        private static SourceFingerprint CaptureSourceFingerprint(string sourcePath)
        {
            SourceFingerprint fingerprint = new SourceFingerprint
            {
                NormalizedPath = sourcePath ?? string.Empty
            };

            if (string.IsNullOrEmpty(sourcePath))
            {
                return fingerprint;
            }

            try
            {
                string fullPath = Path.IsPathRooted(sourcePath)
                    ? Path.GetFullPath(sourcePath)
                    : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), sourcePath.Replace('/', Path.DirectorySeparatorChar)));
                if (!File.Exists(fullPath))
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

        private static bool FingerprintsMatch(IReadOnlyList<SourceFingerprint> left, IReadOnlyList<SourceFingerprint> right)
        {
            if (left == null || right == null || left.Count != right.Count)
            {
                return false;
            }

            for (int i = 0; i < left.Count; i++)
            {
                SourceFingerprint a = left[i];
                SourceFingerprint b = right[i];
                if (a.Exists != b.Exists ||
                    a.Length != b.Length ||
                    a.LastWriteUtcTicks != b.LastWriteUtcTicks ||
                    !string.Equals(a.NormalizedPath, b.NormalizedPath, StringComparison.Ordinal) ||
                    !string.Equals(a.Sha256Hex, b.Sha256Hex, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private sealed class SourceFingerprint
        {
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
