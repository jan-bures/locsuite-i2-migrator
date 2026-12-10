# Getting Started — LocSuite I2 Migrator

LocSuite I2 Migrator moves your **I2 Localization** content into Unity's official Localization package (`com.unity.localization`). It works two ways: a guided **Editor window** for interactive projects, and a **headless batchmode CLI** for CI and scripted runs.

## Requirements

| | |
|---|---|
| **Unity support floor** | Unity **6000.0** or later (`"unity": "6000.0"`) |
| **Verified Editor versions** | `6000.0.85f2`, `6000.3.11f1`, and `6000.7.0f1` (LTS) |
| **Dependencies** | `com.unity.localization` **1.5.14**+, `com.unity.ugui` **2.0.0** |

The package declares a `6000.0` floor and is verified on the three Editor versions listed above. Other Unity 6 releases may work but are untested. The package is Editor-only: it adds zero runtime code and zero player-build cost.

## Install

Add the package through the Unity Package Manager — either edit your project's `Packages/manifest.json`:

```json
{
  "dependencies": {
    "dev.janbures.locsuite.i2-migrator": "https://github.com/jan-bures/locsuite-i2-migrator.git?path=/Packages/dev.janbures.locsuite.i2-migrator"
  }
}
```

or use **Window > Package Manager > + > Add package from git URL** with the same URL. Unity resolves `com.unity.localization` and `com.unity.ugui` from the package's own dependencies.

## Editor Window workflow

Open the window via **Window > LocSuite > I2 Migrator**. The workflow is four steps:

![Editor window showing the four-step workflow](media/workflow-demo.gif)

### 1. Source

![Source step](media/editor-window-source.png)

Add every I2 source you want merged — `I2Languages.asset` / `LanguageSource` prefabs, scenes, or CSV/TSV exports — using **Find I2 sources**, **Browse...**, **Add**, or by picking a project asset. Sources are processed in the order listed.

Below the source list, set your migration options:

- **Unity output folder** — where generated Locale assets and `StringTableCollection`s are written (default `Assets/Localization`).
- **Report folder** — where `migration-report.json` and `migration-report.md` are written.
- **Table split** — `SingleTable`, `TopLevelPrefix`, or `CustomRegex`.
- **Smart Strings, preserve existing entries, scan scenes/prefabs, scan C# scripts** — on by default.
- **Remove I2 components after migration** — **off by default**. The migrated components stay in place until you verify the result, so you can always roll back.
- **Locale code overrides** — map I2 codes to Unity locale codes (e.g. `zh-CN` → `zh-Hans`) when the automatic mapping is wrong.

### 2. Preview

![Preview step](media/editor-window-preview.png)

Click **Preview migration** from Source (or **Run dry-run preview** inside Preview). The preview is strictly read-only: it shows exactly what would be created, updated, or skipped — locales, tables, entries, and component rewrites — plus the manual review list. Nothing in your project changes.

Changing a source, scanned scene/prefab, destination asset, or migration option marks the preview **stale**; you must re-run the dry run before migrating so the applied plan always matches what you reviewed.

### 3. Migrate

![Migrate step](media/editor-window-migrate.png)

Click **Continue to migration**, review the summary, and click **Apply migration**. The migrator executes the *exact* plan you just reviewed — it never replans behind your back. If the preview is stale, the button refuses to run until you preview again.

### 4. Report

![Report step](media/editor-window-report.png)

The Report step summarizes the result and lists every manual review item. Click **Export reports** to write `migration-report.json` and `migration-report.md` to the report folder, or **Reveal report folder** to open it in your file browser.

## Headless batchmode CLI

For CI, scripted runs, or projects without the Editor window open, invoke the CLI through `-executeMethod`:

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.3.11f1\Editor\Unity.exe" `
    -batchmode -nographics -quit `
    -projectPath "D:\Projects\MyGame" `
    -executeMethod LocSuite.I2Migrator.Editor.Batch.I2MigratorCli.RunFromCommandLine `
    -logFile "migration.log" `
    --source "Assets/I2/Terms.csv" --mode dry-run `
    --report-dir "Reports/Migration"
```

The CLI **always runs a dry run first**, logs the summary and manual review items, and exports reports before writing assets. Under `--mode execute`, it applies that plan in the same invocation unless `--fail-on-review` aborts first (exit code `2`).

### Flags

Value flags:

| Flag | Meaning |
|---|---|
| `--source <path>` | I2 source file (repeatable; required at least once) |
| `--mode dry-run\|execute` | Preview only (default) or apply the plan |
| `--output-dir <path>` | Project-relative folder for generated assets (default `Assets/Localization`) |
| `--report-dir <path>` | Folder for `migration-report.json` / `migration-report.md` |
| `--split single\|prefix\|regex` | Table split strategy (default `prefix`) |
| `--default-table <name>` | Table name for `single` mode or unprefixed keys (default `Localization`) |
| `--custom-regex <regex>` | Regex for `--split regex`; group 1 = table, group 2 = key |
| `--locale-map <i2=unity>` | Locale code override (repeatable, e.g. `--locale-map zh-CN=zh-Hans`) |
| `--asset-root <path>` | Project-relative folder to scan for scenes/prefabs/scripts (repeatable, default `Assets`) |
| `--explicit-asset <path>` | Explicit scene/prefab path to include in the scan |
| `--explicit-script <path>` | Explicit C# script path to include in the scan |

Boolean flags:

| Flag | Meaning |
|---|---|
| `--smart-strings` / `--no-smart-strings` | Convert `{[PARAM]}` to Smart Strings (default on) |
| `--preserve-existing` / `--overwrite-existing` | Keep existing table entries on rerun (default preserve) |
| `--remove-i2-components` | Remove I2 components after migration (default off) |
| `--include-disabled-languages` | Also migrate languages I2 has disabled (default off) |
| `--scan-scenes` / `--no-scan-scenes` | Scan scenes and prefabs (default on) |
| `--scan-scripts` / `--no-scan-scripts` | Scan C# scripts for I2 API usage (default on) |
| `--fail-on-review` | Exit code 2 when action-required review items remain |

### Exit codes

| Code | Meaning |
|---|---|
| `0` | Success |
| `1` | Failure — parse error, dry-run errors, or execution errors (see the log) |
| `2` | Success, but `--fail-on-review` was set and action-required manual review items remain |

### PowerShell wrapper

The repo ships [`scripts/run-i2-migration.ps1`](../scripts/run-i2-migration.ps1), which builds the Unity command line with Win32-safe argument quoting, captures the log, prints `[LocSuite.I2Migrator]` output lines, and returns Unity's exit code unchanged:

```powershell
# Dry run against the bundled synthetic fixture inside TestProject
# (relative -Sources paths resolve from -ProjectPath, or pass an absolute path)
powershell -ExecutionPolicy Bypass -File scripts/run-i2-migration.ps1 `
    -Sources "../Packages/dev.janbures.locsuite.i2-migrator/Tests/Editor/Fixtures/synthetic_i2_languages.asset" `
    -NoScanScenes -NoScanScripts `
    -ReportDir "$env:TEMP\locsuite-dry-run"

# Execute a migration against your own Unity project and write reports first
powershell -ExecutionPolicy Bypass -File scripts/run-i2-migration.ps1 `
    -ProjectPath "D:\Projects\MyGame" `
    -Sources "Assets/I2/Terms.csv,Assets/I2/MoreTerms.csv" `
    -Mode execute `
    -ReportDir "Reports/Migration" `
    -FailOnReview
```

> Pass multiple `-Sources` to `powershell -File` as a single comma-delimited string (`"first.csv,second.csv"`), because Windows PowerShell 5.1 does not bind array literals across `-File`. Notice that `--mode execute` combined with `--fail-on-review` writes the pre-run dry-run summary and reports first, and aborts before mutating project assets (exit code `2`) if any `ActionRequired` review items exist.

Useful wrapper parameters: `-UnityVersion` / `-UnityExe` (default `6000.3.11f1`), `-ProjectPath` (default `TestProject`), `-OutputDir`, `-Split`, `-DefaultTable`, `-CustomRegex`, `-LocaleMaps`, `-RemoveI2Components`, `-NoSmartStrings`, `-OverwriteExisting`, `-IncludeDisabledLanguages`, `-NoScanScenes`, `-NoScanScripts`, `-AssetRoots`, `-ExplicitAssets`, `-ExplicitScripts`, `-FailOnReview`, and `-LogPath`.

The wrapper covers migration runs only. To run the package's NUnit EditMode tests in batchmode you need `-runTests -testPlatform EditMode` plus the package listed under `"testables"` in the test project's `Packages/manifest.json` — see `TestProject/Packages/manifest.json` for an example.

## Understanding the reports

Every run — dry-run or execute — can emit two files into the report folder:

- **`migration-report.json`** — the full machine-readable plan: sources, options snapshot, summary counts, every planned locale/table/entry/component action, C# usages, and manual review items (schema version 1).
- **`migration-report.md`** — the same plan rendered as a readable Markdown report with summary tables and the complete manual review list.

Both are deterministic UTF-8 (no BOM, LF endings) so you can diff them between runs.

### Manual review items

Some I2 constructs have no clean Unity Localization equivalent. The migrator never guesses — it migrates what it can and lists the rest under **Manual review** with a category, severity (`Info`, `Warning`, `ActionRequired`), source asset, term, locale, and a suggested action. Common categories:

- **PluralRule / GenderRule** — I2 custom plural and gender forms need manual Smart String plural/gender setup.
- **SecondaryTermFontOverride** (`mTermSecondary`) — per-language font overrides on secondary terms.
- **CustomCallback** — I2 `LocalizeCallBack` UnityEvents have no direct equivalent.
- **CSharpUsage** — `LocalizationManager.GetTranslation(...)` and similar callsites that need a code swap to Unity Localization APIs.
- **ComplexParameter / NestedParameter** — parameter expressions Smart Strings can't express directly.
- **UnsupportedTermType** — Sprite/Font terms and other types that aren't plain strings.
- **MissingComponentTarget / UnmappedLanguageCode / DuplicateTerm** — binding or mapping problems to resolve before or after migration.
- **YamlParseFallback** — a source had to be parsed through the YAML fallback path; worth a sanity check.
- **Collision warnings** — generated table/key names that collide with existing Unity entries; the planner picks a safe resolution and flags it for review.
- **InvalidConfiguration** — a setting (for example a bad custom table regex) was ignored in favor of a safe default.

`ActionRequired` items are the ones that can change your game's behavior if ignored — resolve them before shipping. With `--fail-on-review`, any `ActionRequired` item turns a successful run into exit code 2 so CI can catch it.

## Next steps

- Technical design: [`docs/architecture.md`](architecture.md)
- Package details: [`Packages/dev.janbures.locsuite.i2-migrator/README.md`](../Packages/dev.janbures.locsuite.i2-migrator/README.md)
- License: [MIT](../LICENSE)
