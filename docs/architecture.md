# Architecture — LocSuite I2 Migrator

Technical design for `dev.janbures.locsuite.i2-migrator` (Unity 6, Editor-only UPM package, MIT).

## 1. Design Principles

1. **Zero compile-time dependency on I2 Localization:** Works whether I2 scripts are still installed in the project or have already been removed/broken on Unity 6.
2. **Editor-only package:** Ships exclusively in an `Editor` assembly (`LocSuite.I2Migrator.Editor.asmdef`) so it adds zero runtime overhead to player builds.
3. **Dry-run first, deterministic always:** Every migration produces a structured `MigrationPlan` (JSON/Markdown exportable) and a `ManualReviewReport` before writing any Unity assets or modifying any scene/prefab.
4. **Clean-room testability:** All YAML/CSV parsers, parameter converters, table planners, and report generators live in pure C# modules testable with NUnit EditMode tests using synthetic clean-room fixtures (never real I2 source files).

## 2. Package Layout

```text
Packages/dev.janbures.locsuite.i2-migrator/
├── package.json
├── README.md
├── LICENSE.md
├── Editor/
│   ├── LocSuite.I2Migrator.Editor.asmdef
│   ├── Model/
│   │   ├── I2SourceModel.cs           # Normalized languages, terms, translations, flags
│   │   ├── MigrationOptions.cs        # Table split strategy, locale mapping, SmartString rules
│   │   ├── MigrationPlan.cs           # Deterministic preview: tables, keys, component rewrites, warnings
│   │   └── ManualReviewItem.cs        # Flagged items: custom callbacks, I2 plurals/gender, missing refs
│   ├── Parsing/
│   │   ├── I2YamlSourceParser.cs      # Reads I2 LanguageSourceAsset / LanguageSource prefab YAML
│   │   ├── I2CsvParser.cs             # RFC-4180 CSV + TSV parser (I2 & Google Sheets exports)
│   │   └── I2ParameterConverter.cs    # {[PARAM]} -> {PARAM}, SmartString detection & warning rules
│   ├── Scanning/
│   │   ├── ScenePrefabScanner.cs      # Scans scenes & prefabs for I2 Localize components (SerializedObject + YAML fallback)
│   │   └── CSharpUsageScanner.cs      # Optional grep/regex scan for LocalizationManager.GetTranslation(...) calls
│   ├── Execution/
│   │   ├── LocaleProvisioner.cs       # Creates/maps Unity Locale assets & LocalizationSettings
│   │   ├── StringTableWriter.cs       # Creates/updates StringTableCollection assets cleanly
│   │   ├── ComponentMigrator.cs       # Replaces/adds LocalizeStringEvent & LocalizeSpriteEvent on uGUI/TMP/SpriteRenderer
│   │   └── ReportExporter.cs          # Outputs JSON + Markdown migration & manual-review reports
│   ├── Batch/
│   │   └── I2MigratorCli.cs           # Headless -executeMethod entry point for CI & AI agents
│   └── UI/
│       ├── I2MigratorWindow.cs        # Unity 6 UI Toolkit EditorWindow (Source -> Preview -> Migrate -> Report)
│       ├── I2MigratorWindow.uxml
│       └── I2MigratorWindow.uss
└── Tests/
    └── Editor/
        ├── LocSuite.I2Migrator.Editor.Tests.asmdef
        ├── Fixtures/                  # Clean-room synthetic I2 YAML, CSV, and prefab fixtures
        └── ...                        # NUnit tests verified on Unity 6000.3 & 6000.6
```

## 3. Core Migration Pipeline

1. **Ingest:** Load one or more I2 sources (`I2Languages.asset`, `LanguageSource` prefab YAML, or `.csv`/`.tsv` export) into `I2SourceModel`.
2. **Analyze & Plan (`Dry Run`):**
   - Map I2 language codes (e.g. `en`, `zh-CN`, `zh-TW`, `ja`, `ko`, `pt-BR`) to Unity `LocaleIdentifier` codes (`zh-Hans`, `zh-Hant`, etc. with explicit mapping overrides).
   - Partition terms into `StringTableCollection`s: single table, top-level prefix (`UI/Menu/Play` → table `UI`, key `Menu/Play`), or custom regex/prefix rules.
   - Convert `{[PARAM]}` → `{PARAM}` and mark entries as Smart Strings (`IsSmart = true`) when parameters exist; flag I2-specific constructs (`{[PARAM]}` with custom plural/gender rules, `mTermSecondary` font overrides, `LocalizeCallBack` UnityEvents, `LocalizationManager.GetTranslation` code calls) in `ManualReviewReport`.
   - Scan selected scenes and prefabs for `I2.Loc.Localize` components, identifying target components (`TMP_Text`, legacy `UI.Text`, `UI.Image`, `SpriteRenderer`) and previewing exact `LocalizeStringEvent` / `LocalizeSpriteEvent` replacements.
3. **Apply (Non-Destructive Option):**
   - Create/update `Locale` assets and `StringTableCollection`s (preserving existing Unity entries on re-run via idempotent upsert).
   - Wire `LocalizeStringEvent` / `LocalizeSpriteEvent` (with option to keep I2 components disabled during verification or remove them cleanly).
   - Export `migration-report.md` and `migration-report.json` with every migrated item, every C# callsite needing manual swap, and every I2 secondary font override (noting per-language font switching as the next step in **LocSuite**).

## 4. Verification Matrix

- **Unity 6.0 (floor):** `6000.0.85f2` (batchmode NUnit EditMode tests & headless CLI smoke via disposable project; declared floor `"unity": "6000.0"`)
- **Unity 6.3:** `6000.3.11f1` (batchmode NUnit EditMode tests & headless CLI smoke)
- **Unity 6.6:** `6000.6.8f1` (batchmode NUnit EditMode tests & headless CLI smoke)
- **Zero compiler/package warnings:** Package compiles and executes tests with zero compiler warnings and zero package warnings across all three versions.
