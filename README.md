# LocSuite I2 Migrator

Free, open-source (MIT) Unity 6 Editor tool for migrating **I2 Localization** projects to Unity's official Localization package (`com.unity.localization`).

Part of **LocSuite** by [Jan Bureš](https://janbures.dev).

![Editor window workflow demo](docs/media/workflow-demo.gif)

## Why This Exists

I2 Localization has not received updates since September 2024, and its Google Sheets sync is broken. Migrating an existing Unity project to `com.unity.localization` manually is slow and error-prone: terms, language codes, parameter syntax, and hundreds of scene/prefab `Localize` components all have to be converted cleanly.

LocSuite I2 Migrator handles the migration without requiring a compile-time dependency on I2 Localization's scripts:

- Parses I2 `LanguageSource` assets (`I2Languages.asset` / prefabs) via Unity YAML, plus I2 CSV/TSV exports.
- Maps I2 languages to Unity `Locale` assets and creates `StringTableCollection` assets (single table or split by key prefix).
- Converts I2 `{[PARAM]}` parameters to Unity Smart Strings `{PARAM}` and flags I2-specific plural/gender/callback/C# callsites for manual review rather than guessing.
- Scans scenes and prefabs for `I2.Loc.Localize` components (`TMP_Text`, legacy `Text`, `Image`, `SpriteRenderer`) and converts them to `LocalizeStringEvent` / `LocalizeSpriteEvent` with a dry-run diff preview first.
- Always dry-run first: every migration previews the grouped plan first and can emit `migration-report.json` / `migration-report.md` before touching assets (`--fail-on-review` blocks CLI execution when action-required items remain).

## Two ways to run it

- **Editor window** — **Window > LocSuite > I2 Migrator** walks you through four steps: `1. Source` → `2. Preview` → `3. Migrate` → `4. Report`. The dry-run preview is strictly read-only, goes stale when you change sources or options, and migration only ever applies the exact plan you reviewed. Removing I2 components after migration is off by default.
- **Headless batchmode CLI** — `I2MigratorCli.RunFromCommandLine` via `-executeMethod`, with `--*` flags for sources, modes, table splitting, locale maps, and review gating, plus exit codes `0`/`1`/`2` for CI. A PowerShell wrapper ships in [`scripts/run-i2-migration.ps1`](scripts/run-i2-migration.ps1).

Full walkthrough — install, both workflows, flags, and how to read the reports — is in **[docs/getting-started.md](docs/getting-started.md)**.

## Install

Add via UPM Git URL (or `Packages/manifest.json`):

```json
"dev.janbures.locsuite.i2-migrator": "https://github.com/jan-bures/locsuite-i2-migrator.git?path=/Packages/dev.janbures.locsuite.i2-migrator"
```

## Requirements

| | |
|---|---|
| **Unity support floor** | Unity **6000.0** or later (`"unity": "6000.0"`) |
| **Verified Editor versions** | `6000.0.85f2`, `6000.3.11f1`, and `6000.7.0f1` (LTS) |
| **Dependencies** | `com.unity.localization` **1.5.14**+, `com.unity.ugui` **2.0.0** |

The `6000.0` floor is the declared minimum; the tool is *verified* across the three Editor versions listed above. The package is Editor-only — zero runtime overhead, zero player-build cost.

## Status

**v1.1.0** (`10.12.2026`). See the [changelog](CHANGELOG.md), [GitHub Releases](https://github.com/jan-bures/locsuite-i2-migrator/releases), and the [getting-started guide](docs/getting-started.md) to install and run it.

Verification: **392** NUnit EditMode tests (plus **294** pure-C# NUnit tests via `scripts/run-pure-csharp-tests.ps1`) with **0** failures, **0** compiler warnings, and **0** package warnings, plus headless CLI smoke runs across `6000.0.85f2`, `6000.3.11f1`, and `6000.7.0f1` LTS in GitHub Actions CI. Declared support floor is Unity **6000.0**+ (`"unity": "6000.0"`).

See [`docs/architecture.md`](docs/architecture.md) and [`docs/ci-compatibility.md`](docs/ci-compatibility.md) for the technical design and CI setup.

## License

MIT — see [`LICENSE`](LICENSE).
