# CI Compatibility & Verification

How `locsuite-i2-migrator` is tested locally and on GitHub Actions.

## 1. Local & CI Test Scripts

| Script | Purpose | Runner Requirements |
|---|---|---|
| `scripts/run-pure-csharp-tests.ps1` | Compiles the pure-C# subset of the package and tests into an isolated `net8.0` project (`LangVersion 9.0`, `TreatWarningsAsErrors`) and runs `dotnet test`. | Any runner with .NET 8 SDK (Windows/Linux). |
| `scripts/run-unity-tests.ps1` | Runs Unity batchmode EditMode tests across installed Unity 6 editors (using disposable project copies when major.minor differs from `TestProject`) and evaluates NUnit XML + Editor logs (`-EvaluateOnly` works cross-platform). | EditMode execution: Windows + Unity installs. `-EvaluateOnly`: any OS with `pwsh`. |
| `scripts/run-i2-migration.ps1` | Batchmode PowerShell wrapper for `I2MigratorCli.RunFromCommandLine` (`dry-run` default, `-Mode execute` to apply). | Windows + local Unity install. |
| `scripts/verify-release-rc.ps1` | Static release gate: `package.json` validation, `CHANGELOG.md` / `LICENSE` parity, required docs/media, Editor-only asmdef hygiene, banned-pattern scans (`using I2`, `EditorApplication.update`, `AppDomain.GetAssemblies`, `GetInstanceID`), and `.meta` coverage/LF/GUID checks. | Windows PowerShell (`windows-latest` in CI). |

### Pure-C# Coverage Boundary

- **Pure-C# subset (294 NUnit tests):** `Model/*`, `Parsing/*`, `Scanning/CSharpUsageScanner.cs`, `Scanning/YamlScenePrefabScanner.cs`, `Execution/MigrationPlanner.cs`, `Execution/ReportExporter.cs`, `Batch/CliArguments.cs`, and their corresponding tests. Zero `UnityEngine`/`UnityEditor`/`TMPro`/`Unity.Localization` references.
- **Unity EditMode suite (392 NUnit tests):** Full package tests including `AssemblyGuardTests`, `I2MigratorCliTests`, `I2MigratorWindowTests`, `MigrationEngineIntegrationTests`, and `I2ParameterConverterSmartFormatTests`.

## 2. GitHub Actions Workflows

### `.github/workflows/pr-gate.yml` — Secret-Free PR Gate

Runs on `pull_request` (including fork PRs) and `workflow_dispatch` with `permissions: contents: read` and zero Unity credentials:

1. YAML syntax validation for `.github/workflows/*.yml`.
2. Matrix-plan JSON preflight against `unity-compatibility.yml`.
3. PowerShell AST syntax checks across `scripts/*.ps1`.
4. `scripts/run-pure-csharp-tests.ps1 -Configuration Release` (`294` tests).
5. Synthetic pass/fail/warning smoke tests for `scripts/run-unity-tests.ps1 -EvaluateOnly`.
6. `scripts/verify-release-rc.ps1 -AllowDirty` on `windows-latest`.

### `.github/workflows/unity-compatibility.yml` — Unity 6 Matrix

Runs on `push` to `main`, weekly schedule (`Monday 06:00 UTC`), and manual `workflow_dispatch` on standard `ubuntu-latest` runners via `game-ci/unity-test-runner@v4` (`unityci/editor:ubuntu-<version>-base-4.0.0`):

| Mode | Unity Versions | Notes |
|---|---|---|
| `smoke-6.0` | `6000.0.85f2` | Minimum declared support floor (`"unity": "6000.0"`). |
| `main-core` (`push: main`) | `6000.0.85f2`, `6000.3.11f1`, `6000.7.0f1` | 6.0 floor, 6.3 LTS, and 6.7 LTS. |
| `full-6.0-to-6.7` (weekly) | `main-core` + configured `UNITY_6000_{1..6}_VERSION` vars | Optional intermediate streams when repo vars are set. |
| `full-with-previews` (manual) | `full-6.0-to-6.7` + `UNITY_6000_8_VERSION`, `UNITY_7000_0_VERSION` | Non-blocking (`continue-on-error: true`) preview signal. |

Each matrix lane executes inside a disposable `ci-project/` with the package copied under `Packages/` (`file:dev.janbures.locsuite.i2-migrator`):
- Full NUnit EditMode test run (`392` tests) via GameCI (`artifacts/editmode-results.xml`, `artifacts/editmode.log`).
- Headless batchmode CLI `--mode dry-run` smoke test verifying both `migration-report.json` and `migration-report.md` output.
- Strict log and NUnit XML gating via `scripts/run-unity-tests.ps1 -EvaluateOnly`.

An optional manual-only `unity-ui-screenshots` job (`include_screenshots: true`, default `false`) captures the four-step UI Toolkit window on `6000.7.0f1` under `xvfb` + software OpenGL (`llvmpipe`).

### Unity Licensing in CI

Maintainers running `unity-compatibility.yml` in a fork configure repository secrets matching one of:
- **Personal license:** `UNITY_EMAIL` and `UNITY_PASSWORD`.
- **Pro / Plus serial:** `UNITY_SERIAL`, `UNITY_EMAIL`, and `UNITY_PASSWORD`.
- **Enterprise / Industry offline license:** `UNITY_LICENSE` (`.ulf`).

### Unity 6.7 LTS Note

Unity `6000.7.0f1` resolves `com.unity.localization@2.0.0`, which marks `UnityEngine.Localization.SmartFormat` `[Obsolete]`. Because LocSuite I2 Migrator targets `com.unity.localization` `StringTableCollection` assets cleanly across `6000.0+`, `I2ParameterConverterSmartFormatTests` scopes `#pragma warning disable CS0618` so the SmartFormat test suite compiles with zero warnings across both `1.5.14` and `2.0.0`.
