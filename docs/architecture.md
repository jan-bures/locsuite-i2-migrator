# Architecture — LocSuite I2 Migrator

Technical design for `dev.janbures.locsuite.i2-migrator` (Unity 6, Editor-only UPM package, MIT).

## 1. Design Principles

1. **Zero compile-time dependency on I2 Localization:** Works whether I2 scripts are still installed in the project or have already been removed/broken on Unity 6.
2. **Editor-only package:** Ships exclusively in an `Editor` assembly (`LocSuite.I2Migrator.Editor.asmdef`) so it adds zero runtime overhead to player builds.
3. **Dry-run first, deterministic always:** Every migration produces a structured `MigrationPlan` (JSON/Markdown exportable) and a `ManualReviewReport` before writing any Unity assets or modifying any scene/prefab.
4. **Clean-room testability:** All YAML/CSV parsers, parameter converters, table planners, and report generators live in pure C# modules testable with both `.NET 8` NUnit tests and Unity EditMode tests using synthetic clean-room fixtures (never real I2 source files).

## 2. Package Layout

```text
Packages/dev.janbures.locsuite.i2-migrator/
├── package.json
├── CHANGELOG.md
├── README.md
├── LICENSE.md
├── Editor/
│   ├── AssemblyInfo.cs
│   ├── LocSuite.I2Migrator.Editor.asmdef
│   ├── Model/
│   │   ├── I2SourceModel.cs               # Normalized languages, terms, translations, flags
│   │   ├── ManualReviewItem.cs            # Flagged items: plurals, gender, callbacks, C# refs
│   │   ├── MigrationOptions.cs            # Table split strategy, locale mapping, SmartString rules
│   │   └── MigrationPlan.cs               # Deterministic preview: tables, keys, rewrites, warnings
│   ├── Parsing/
│   │   ├── I2CsvParser.cs                 # RFC-4180 CSV + TSV parser (I2 & Google Sheets exports)
│   │   ├── I2ParameterConverter.cs        # {[PARAM]} -> {PARAM}, SmartString & plural review rules
│   │   └── I2YamlSourceParser.cs          # Reads I2 LanguageSourceAsset / LanguageSource prefab YAML
│   ├── Scanning/
│   │   ├── CSharpUsageScanner.cs          # Scans C# scripts for I2 API callsites
│   │   ├── ScenePrefabScanner.cs          # Scans scenes/prefabs for I2 Localize components
│   │   └── YamlScenePrefabScanner.cs      # YAML fallback scanner when I2 scripts are absent
│   ├── Execution/
│   │   ├── ComponentMigrator.cs           # Wires LocalizeStringEvent / LocalizeSpriteEvent
│   │   ├── LocaleProvisioner.cs           # Creates/reuses Unity Locale assets & settings
│   │   ├── MigrationEngine.cs             # Coordinates reviewed plan execution
│   │   ├── MigrationPlanner.cs            # Computes deterministic dry-run plans & diffs
│   │   ├── ReportExporter.cs              # Outputs deterministic JSON + Markdown reports
│   │   ├── StringTableWriter.cs           # Creates/updates StringTableCollection assets cleanly
│   │   └── UnityLocalizationSnapshot.cs   # Snapshots existing Unity Localization assets for reuse/staleness
│   ├── Batch/
│   │   ├── CliArguments.cs                # Pure-C# CLI argument parser
│   │   └── I2MigratorCli.cs               # Headless -executeMethod entry point for CI
│   └── UI/
│       ├── I2MigratorWindow.cs            # Unity 6 UI Toolkit EditorWindow (Source -> Preview -> Migrate -> Report)
│       ├── I2MigratorWindow.uxml
│       ├── I2MigratorWindow.uss
│       ├── OptionToggleRow.cs             # Aligned option checkbox row control
│       ├── PathPickerRow.cs               # Shared project/external path picker control
│       ├── PlannedActionsView.cs          # Grouped/filtered/paginated planned-action list
│       └── SummaryStripView.cs            # Summary KPI strip view
└── Tests/
    └── Editor/
        ├── LocSuite.I2Migrator.Editor.Tests.asmdef
        ├── Fixtures/                      # Clean-room synthetic I2 YAML, CSV, and prefab fixtures
        ├── TestDoubles/                   # Clean-room ScriptableObject doubles
        └── ...                            # 392 EditMode tests (294 runnable pure-C# under net8.0)
```

## 3. Core Migration Pipeline

1. **Ingest:** Load one or more I2 sources (`I2Languages.asset`, `LanguageSource` prefab YAML, or `.csv`/`.tsv` export) into `I2SourceModel`.
2. **Analyze & Plan (`Dry Run`):**
   - Map I2 language codes (e.g. `en`, `zh-CN`, `zh-TW`, `ja`, `ko`, `pt-BR`) to Unity `LocaleIdentifier` codes (`zh-Hans`, `zh-Hant`, etc. with explicit mapping overrides).
   - Partition terms into `StringTableCollection`s: single table, top-level prefix (`UI/Menu/Play` → table `UI`, key `Menu/Play`), or custom regex/prefix rules.
   - Convert `{[PARAM]}` → `{PARAM}` and mark entries as Smart Strings (`IsSmart = true`) when parameters exist; flag I2-specific constructs (`[i2p_*]` plurals, gender rules, `mTermSecondary` font overrides, `LocalizeCallBack` UnityEvents, `LocalizationManager.*` code calls) in `ManualReviewReport`.
   - Scan selected scenes and prefabs for `I2.Loc.Localize` components, identifying target components (`TMP_Text`, legacy `UI.Text`, `UI.Image`, `SpriteRenderer`) and previewing exact `LocalizeStringEvent` / `LocalizeSpriteEvent` replacements.
3. **Apply (Non-Destructive by Default):**
   - Create/update `Locale` assets and `StringTableCollection`s (preserving existing Unity entries on re-run via idempotent upsert).
   - Wire `LocalizeStringEvent` / `LocalizeSpriteEvent` (keeping existing I2 components untouched unless opt-in removal is selected).
   - Export `migration-report.md` and `migration-report.json` with every migrated item, every C# callsite needing manual swap, and every manual review item.

## 4. Verification Matrix

- **Unity 6.0 (floor):** `6000.0.85f2` (NUnit EditMode tests & headless CLI smoke; declared floor `"unity": "6000.0"`)
- **Unity 6.3 (LTS):** `6000.3.11f1` (NUnit EditMode tests & headless CLI smoke)
- **Unity 6.7 (LTS):** `6000.7.0f1` (NUnit EditMode tests, headless CLI smoke, & UI screenshot verification)
- **Zero compiler/package warnings:** Package compiles and executes **392** EditMode tests (**294** pure-C# under `.NET 8`) with zero compiler warnings and zero package warnings across all three versions.
