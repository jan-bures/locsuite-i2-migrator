# Changelog

All notable changes to LocSuite I2 Migrator are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 09.12.2026

First stable release of LocSuite I2 Migrator: a free, MIT-licensed, Editor-only Unity 6 tool that migrates I2 Localization content to Unity's official Localization package (`com.unity.localization`).

### Added

- **I2 source parsing** — Unity YAML parser for `I2Languages.asset` / `LanguageSource` prefabs and LanguageSource components, plus an RFC-4180 compliant CSV/TSV parser for I2 exports.
- **Smart Strings converter** — converts I2 `{[PARAM]}` parameter syntax to Unity Smart Strings `{PARAM}` and flags I2-specific patterns (plurals, gender, complex or nested parameters) for manual review.
- **Deterministic dry-run preview** — a strictly read-only analysis pass that produces a full migration plan and diff before anything is written. The preview goes stale when sources or options change, so you can only ever apply the plan you reviewed.
- **Idempotent Locale & StringTable upsert** — creates and updates `Locale` assets and `StringTableCollection`s (single table, top-level prefix split, or custom regex split) without duplicating entries on rerun.
- **Scene & prefab migration** — live-component scanning plus a YAML fallback scanner finds `I2.Loc.Localize` bindings (`TMP_Text`, legacy `Text`, `Image`, `SpriteRenderer`) and surgically rewrites them to `LocalizeStringEvent` / `LocalizeSpriteEvent`.
- **C# callsite scanner** — detects `LocalizationManager.GetTranslation(...)` and related I2 API usage in scripts and reports them as manual review items.
- **Deterministic reports** — every run emits `migration-report.json` and `migration-report.md` (UTF-8, no BOM, LF endings) with a full action list and manual review queue.
- **UI Toolkit Editor window** — four-step workflow (**Window > LocSuite > I2 Migrator**): `1. Source` → `2. Preview` → `3. Migrate` → `4. Report`, styled for both dark and light Unity Editor themes.
- **Headless batchmode CLI** — `I2MigratorCli.RunFromCommandLine` via `-executeMethod` with `--*` flags for sources, modes, table splitting, locale maps, and review gating; exit codes `0`/`1`/`2` for CI. Ships with a PowerShell wrapper at `scripts/run-i2-migration.ps1`.

### Guarantees

- **Zero compile-time dependency on I2 Localization** — all I2 assets and prefabs are parsed via Unity YAML, CSV/TSV text, and `SerializedObject`/reflection inspection of live components. The package compiles and runs without `I2.Loc` assemblies present.
- **Editor-only footprint** — the entire package lives under an Editor-only `asmdef` (`includePlatforms: ["Editor"]`). Zero runtime code, zero release-build bloat, and zero idle Editor `Update` polling (Asset Store Guideline `1.1.m` compliant).
- **Non-destructive by default** — dry-run first, explicit apply of the reviewed plan, and I2 component removal is off by default.
- **Clean-room tested** — the test suite uses synthetic fixtures only; no third-party I2 Localization source code is included or required.

### Verification

- **304 NUnit EditMode tests**, 0 failures, 0 warnings.
- Verified in Unity batchmode on Editor versions **6000.3.11f1** and **6000.6.8f1** (declared support floor: Unity **6000.0**+).

[1.0.0]: https://github.com/jan-bures/locsuite-i2-migrator/releases/tag/v1.0.0
