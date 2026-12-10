# Changelog

All notable changes to LocSuite I2 Migrator are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.1.0] - 10.12.2026

### Changed

- **Redesigned `Planned actions` preview** — grouped preview items by category (`LOCALES`, `TABLES`, `ENTRIES`, `COMPONENTS`, `C# REFERENCES`) with filter pills, 50-row pagination, clean action badges, and expandable item details.
- **4-step workflow polish** — added one-click `Find I2 sources` discovery, live stale-preview warning reasons, aligned option toggle rows, and dark/light Editor theme polish.
- **Unity 6.7 LTS compatibility** — resolved Unity 6.7 LTS (`6000.7.0f1`) `UAL0010`/`UAL0013` diagnostics and `com.unity.localization@2.0.0` SmartFormat `CS0618` deprecation warnings while preserving compatibility back to Unity `6000.0`.
- **Documentation & media** — refreshed dark-mode workflow screenshots and animated preview GIF (`docs/media/workflow-demo.gif`) and removed internal release drafts.

### Verification

- **392 NUnit EditMode tests** (plus **294 pure-C# NUnit tests** via `scripts/run-pure-csharp-tests.ps1`), 0 failures, 0 compiler warnings, 0 package warnings across **6000.0.85f2**, **6000.3.11f1**, and **6000.7.0f1** LTS in GitHub Actions CI.

## [1.0.0] - 09.12.2026

First stable release of LocSuite I2 Migrator: a free, MIT-licensed, Editor-only Unity 6 tool that migrates I2 Localization content to Unity's official Localization package (`com.unity.localization`).

### Added

- **I2 source parsing** — Unity YAML parser for `I2Languages.asset` / `LanguageSource` prefabs and LanguageSource components, plus an RFC-4180 compliant CSV/TSV parser for I2 exports.
- **Smart Strings & plural safety** — converts I2 `{[PARAM]}` parameter syntax to Unity Smart Strings `{PARAM}` and holds all detected I2 `[i2p_*]` plural forms unresolved (`SkipManualReview`) with full original text, concrete blocker reasons, and Smart String/manual remediation guidance rather than guessing or partially promoting.
- **Deterministic dry-run preview** — in the Editor window, a strictly read-only analysis pass checks sources, scanned scenes/prefabs, destination Localization assets, and options, producing a full migration plan and diff that goes stale when any input changes so **Apply migration** only applies the exact plan you reviewed. In the CLI, `--mode dry-run` writes no assets; `--mode execute` builds a fresh dry-run preview, logs review items, optionally writes pre-write reports, and honors `--fail-on-review` before writing.
- **Idempotent Locale & StringTable upsert** — creates and updates `Locale` assets and `StringTableCollection`s (single table, top-level prefix split, or custom regex split) without duplicating entries on rerun.
- **Scene & prefab migration** — live-component scanning plus a YAML fallback scanner finds `I2.Loc.Localize` bindings (`TMP_Text`, legacy `Text`, `Image`, `SpriteRenderer`) and surgically rewrites them to `LocalizeStringEvent` / `LocalizeSpriteEvent`.
- **C# callsite scanner** — detects `LocalizationManager.GetTranslation(...)` and related I2 API usage in scripts and reports them as manual review items.
- **Deterministic reports** — when a report folder is configured (via CLI `--report-dir`, `MigrationOptions.ReportOutputDirectory`, or **Export reports** in the Editor window), writes `migration-report.json` and `migration-report.md` (UTF-8, no BOM, LF endings) with explicit run status (`AppliedWithManualReview`, `Succeeded`, `DryRun`, `Failed`), full action list, and manual review queue.
- **UI Toolkit Editor window** — four-step workflow (**Window > LocSuite > I2 Migrator**): `1. Source` → `2. Preview` → `3. Migrate` → `4. Report`, featuring shared path pickers, aligned option rows, collapsed `Advanced settings`, native arrow-free step actions, and dark/light Unity Editor themes.
- **Headless batchmode CLI** — `I2MigratorCli.RunFromCommandLine` via `-executeMethod` with `--*` flags for sources, modes, table splitting, locale maps, and review gating; exit codes `0`/`1`/`2` for CI. Ships with a PowerShell wrapper at `scripts/run-i2-migration.ps1`.

### Guarantees

- **Zero compile-time dependency on I2 Localization** — all I2 assets and prefabs are parsed via Unity YAML, CSV/TSV text, and `SerializedObject`/reflection inspection of live components. The package compiles and runs without `I2.Loc` assemblies present.
- **Editor-only footprint** — the entire package lives under an Editor-only `asmdef` (`includePlatforms: ["Editor"]`). Zero runtime code, zero release-build bloat, and zero `EditorApplication.update` subscriptions in shipping Editor code (`AssemblyGuardTests` temporarily subscribes a probe and removes it in `finally`).
- **Non-destructive by default** — dry-run first, explicit reviewed apply in the Editor window (or `--mode execute` with optional `--fail-on-review` pre-write gate in CLI), and I2 component removal is off by default.
- **Clean-room tested** — the test suite uses synthetic fixtures only; no third-party I2 Localization source code is included or required.

### Verification

- **388 NUnit EditMode tests** (plus **294 pure-C# NUnit tests** via `scripts/run-pure-csharp-tests.ps1`), 0 failures, 0 compiler warnings, 0 package warnings (fresh-project runs emit upstream `com.unity.localization` 1.5.14 Addressables `OnlyHash` log warnings).
- Verified in Unity batchmode on Editor versions **6000.0.85f2**, **6000.3.11f1**, and **6000.6.8f1** (declared support floor: Unity **6000.0**+).

[1.1.0]: https://github.com/jan-bures/locsuite-i2-migrator/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/jan-bures/locsuite-i2-migrator/releases/tag/v1.0.0
