# LocSuite I2 Migrator

Free, open-source (MIT) Unity 6 **Editor-only** tool that migrates [I2 Localization](https://assetstore.unity.com/packages/tools/localization/i2-localization-14884) projects to Unity's official Localization package (`com.unity.localization`).

Part of **LocSuite** by [Jan Bureš](https://janbures.dev).

## What it does

- Parses I2 `LanguageSource` assets and prefabs via Unity YAML — **no compile-time dependency on I2 Localization scripts**, so it works even after I2 has been removed or broken on Unity 6.
- Imports I2 CSV/TSV exports.
- Maps I2 language codes to Unity `Locale` assets and builds `StringTableCollection`s (single table or split by key prefix).
- Converts I2 `{[PARAM]}` parameters to Unity Smart Strings `{PARAM}`.
- Flags I2-specific constructs (custom plurals/gender, font overrides, callbacks, `LocalizationManager` callsites) in a manual-review report.
- Scans scenes and prefabs for `I2.Loc.Localize` components and rewrites them to `LocalizeStringEvent` / `LocalizeSpriteEvent`.
- Always dry-run first: every migration previews the plan first and can emit `migration-report.json` / `migration-report.md` before touching assets (`--fail-on-review` blocks CLI execution when action-required items remain).

## Requirements

| | |
|---|---|
| **Unity support floor** | Unity **6000.0** or later (`"unity": "6000.0"`) |
| **Verified Editor versions** | `6000.0.85f2`, `6000.3.11f1`, and `6000.7.0f1` LTS (batchmode NUnit EditMode suite, zero compiler or package warnings) |
| **Dependencies** | `com.unity.localization` 1.5.14+, `com.unity.ugui` 2.0.0 |

> The package declares a `6000.0` floor and is verified on the three Editor versions listed above. Other 6.x patch releases may work but are untested.

## Install

Add via UPM (`Packages/manifest.json` or **Window > Package Manager > + > Add package from git URL**):

```json
"dev.janbures.locsuite.i2-migrator": "https://github.com/jan-bures/locsuite-i2-migrator.git?path=/Packages/dev.janbures.locsuite.i2-migrator"
```

## Usage

### Editor window

Open **Window > LocSuite > I2 Migrator**. The window walks through four steps:

1. **Source** — add I2 assets, prefabs, scenes, or CSV/TSV exports and configure migration options (table split, locale overrides, Smart Strings, scanning).
2. **Preview** — run a strictly read-only dry run and review the exact plan plus manual review items. Changing sources or options marks the preview stale.
3. **Migrate** — apply the exact reviewed plan. Removing I2 components afterward is opt-in (off by default).
4. **Report** — review results and export `migration-report.json` / `migration-report.md`.

### Headless CLI

Invoke in batchmode for CI or scripted runs:

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.3.11f1\Editor\Unity.exe" `
    -batchmode -nographics -quit `
    -projectPath "D:\Projects\MyGame" `
    -executeMethod LocSuite.I2Migrator.Editor.Batch.I2MigratorCli.RunFromCommandLine `
    --source "Assets/I2/Terms.csv" --mode execute `
    --report-dir "Reports/Migration"
```

The CLI **always runs a dry run first**, logs the summary and manual review items, and exports reports before writing assets. Under `--mode execute`, it applies that plan in the same invocation unless `--fail-on-review` aborts first (exit code `2`). Key flags:

| Flag | Meaning |
|---|---|
| `--source <path>` | I2 source file (repeatable, required) |
| `--mode dry-run\|execute` | Preview (default) or apply |
| `--output-dir`, `--report-dir` | Output and report folders |
| `--split single\|prefix\|regex`, `--default-table`, `--custom-regex` | Table partitioning |
| `--locale-map <i2=unity>` | Locale code override (repeatable) |
| `--smart-strings` / `--no-smart-strings` | Smart String conversion (default on) |
| `--preserve-existing` / `--overwrite-existing` | Keep existing entries on rerun (default preserve) |
| `--remove-i2-components` | Remove I2 components after migration (default off) |
| `--include-disabled-languages` | Migrate I2-disabled languages (default off) |
| `--scan-scenes` / `--no-scan-scenes`, `--scan-scripts` / `--no-scan-scripts` | Scene/prefab and C# scanning (default on) |
| `--asset-root`, `--explicit-asset`, `--explicit-script` | Scan scope (repeatable) |
| `--fail-on-review` | Exit 2 when action-required review items remain |

Exit codes: **0** success, **1** failure, **2** success with action-required review items (with `--fail-on-review`).

A PowerShell wrapper is included at [`scripts/run-i2-migration.ps1`](../../scripts/run-i2-migration.ps1) in the repository.

## Footprint

- All code lives under `Editor/` in an Editor-only assembly (`includePlatforms: ["Editor"]`). Zero runtime overhead, zero player-build cost.
- Zero `EditorApplication.update` polling in shipping `Editor/` code; all work is event-driven or on-demand (`AssemblyGuardTests` uses a temporary probe removed in `finally`).

## License

MIT — see [LICENSE.md](LICENSE.md).
