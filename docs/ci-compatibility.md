# CI Compatibility Workflows

How LocSuite I2 Migrator is verified on GitHub Actions, what runs where,
and what is verified locally and on hosted runners.

Last updated: 10.12.2026

## 1. Harness audit summary

| Script | Purpose | Runner requirements |
| --- | --- | --- |
| `scripts/verify-release-rc.ps1` | Static v1.0.0 RC gate: package metadata, changelog/license parity, docs/media presence, Editor-only asmdefs, banned-pattern scans (`using I2`, `EditorApplication.update`, `AppDomain.GetAssemblies`, `GetInstanceID`), `.meta` coverage/LF/GUID checks, clean git status. `-AllowDirty` skips only the git-status check. `-RunUnityMatrix` shells out to `run-unity-tests.ps1`. | **Windows PowerShell / Windows paths.** Uses `Join-Path` with `\` segments and `Split('\')`; on Linux `pwsh` the backslash paths do not resolve, so checks would falsely fail. Runs on `windows-latest` in `pr-gate.yml`. |
| `scripts/run-unity-tests.ps1` | Unity batchmode EditMode runner + the single pass/fail evaluator (`Invoke-TestRunEvaluation`). Resolves `Unity.exe` from Hub/`UNITY_EDITORS_DIR`/`D:\Unity\Editors` — **only on the non-`-EvaluateOnly` path**. `-EvaluateOnly -XmlPath -LogPath -UnityExitCode` pushes a saved NUnit XML + Editor log pair through the same gate and is **pure PowerShell, cross-platform** (pwsh on `ubuntu-latest` works). Uses disposable project copies for Unity versions whose major.minor differs from `TestProject/ProjectSettings/ProjectVersion.txt` (`6000.3.11f1`), never mutating the repo file. | EditMode runs: Windows + local Unity installs. `-EvaluateOnly`: any OS with pwsh. |
| `scripts/run-i2-migration.ps1` | Batchmode wrapper for `I2MigratorCli.RunFromCommandLine` (dry-run default, `-Mode execute` to apply). Windows `Unity.exe` resolution only. | Local Windows Unity only; not used in CI (the CI CLI smoke calls the same `-executeMethod` inside the GameCI container instead). |
| `scripts/run-pure-csharp-tests.ps1` *(new)* | Compiles the pure-C# subset of the package + pure-C# NUnit tests into an isolated temp `net8.0` project (`LangVersion 9.0`, `TreatWarningsAsErrors`, NUnit `3.14.0`, `NUnit3TestAdapter` `4.5.0`, `Microsoft.NET.Test.Sdk` `17.11.1`) and runs `dotnet test`. Fails on build warnings, test failures, or zero executed tests. Copies `Tests/Editor/Fixtures/*` into the mirrored `Packages/dev.janbures.locsuite.i2-migrator/Tests/Editor/Fixtures` layout so fixture walk-up lookups succeed; temp dir removed in `finally` (`-KeepTempOnFailure` to preserve). Works on Windows PowerShell 5.1 and pwsh 7+ on Windows/Linux. | Any runner with .NET 8 SDK. |

### Pure-C# coverage boundary

**Included (zero `UnityEngine`/`UnityEditor`/`TMPro`/`Unity.Localization` references):**

- Production: `Editor/AssemblyInfo.cs`, `Editor/Batch/CliArguments.cs`,
  `Editor/Execution/MigrationPlanner.cs`, `Editor/Execution/ReportExporter.cs`,
  `Editor/Model/*.cs` (4 files), `Editor/Parsing/*.cs` (3 files),
  `Editor/Scanning/CSharpUsageScanner.cs`, `Editor/Scanning/YamlScenePrefabScanner.cs`.
- Tests: `CSharpUsageScannerTests`, `I2CsvParserTests`, `I2ParameterConverterTests`,
  `I2YamlSourceParserTests`, `MigrationPlannerTests`, `ReportExporterTests`,
  `YamlScenePrefabScannerTests` — **294 tests** locally.

**Excluded (Unity EditMode only, via `run-unity-tests.ps1` / the GameCI lane):**

- `AssemblyGuardTests` (reflection over Unity assemblies),
  `I2MigratorCliTests` and `I2MigratorWindowTests` (drive `I2MigratorCli` /
  `I2MigratorWindow` which are Unity-dependent), `MigrationEngineIntegrationTests`
  (real `MigrationEngine` + Unity Localization writes),
  `I2ParameterConverterSmartFormatTests` (`UnityEngine.Localization.SmartFormat`),
  `TestDoubles/SyntheticLocalizeStubAsset.cs` (ScriptableObject stub).

The script re-verifies the boundary at runtime: every listed file is scanned
and the run aborts if a Unity `using` directive appears.

## 2. Workflows

### `.github/workflows/pr-gate.yml` — fast, secret-free fork PR gate

- Triggers: `pull_request` + `workflow_dispatch`. **Never** `pull_request_target`.
- `permissions: contents: read`, `ubuntu-latest` + `windows-latest` only,
  `timeout-minutes` set, concurrency cancels superseded runs.
- Job `secret-free-checks` (`ubuntu-latest`, pwsh):
  1. PyYAML parse of all `.github/workflows/*.yml`.
  2. Matrix-plan preflight: extracts the real `plan` step script from
     `unity-compatibility.yml` and runs it locally for all four
     `workflow_dispatch` modes × empty/populated optional version vars,
     asserting each emitted `matrix=` line is single-line JSON containing
     an `include` array.
  3. PowerShell AST parse of every `scripts/*.ps1`.
  4. `run-pure-csharp-tests.ps1 -Configuration Release` (.NET 8 SDK).
     The TRX gate now reads `executed`/`total`/`failed`/`error` counters
     and fails when `executed <= 0`, `executed != total`, or any
     failed/error — discovered-but-never-run tests cannot pass.
  5. Evaluator smoke test: synthetic pass XML+log is accepted;
     failed-test XML and compiler-warning log fixtures are rejected
     (`run-unity-tests.ps1 -EvaluateOnly`).
- Job `release-rc-gate` (`windows-latest`): `verify-release-rc.ps1 -AllowDirty`.
  `-AllowDirty` skips only the clean-git-status check (autocrlf makes it
  unreliable on hosted checkouts); all content/clean-room checks still run.
  The script is Windows-path-bound by design and is not modified for Linux.

### `.github/workflows/unity-compatibility.yml` — trusted matrix (push to main, weekly schedule, and manual `workflow_dispatch`)

- Triggers:
  - `push` to `main` (`main-core`).
  - Weekly `schedule` (`0 6 * * 1`, `full-6.0-to-6.7`).
  - Manual `workflow_dispatch` with `mode` choice (default `smoke-6.0`, plus `main-core`, `full-6.0-to-6.7`, `full-with-previews`) and `include_screenshots` boolean (default **false**).
- `permissions: contents: read` and `checks: write` (for per-version GameCI Check Runs `EditMode Tests (<version>)`), `ubuntu-latest` only, `timeout-minutes: 90`, `fail-fast: false`, `max-parallel: 1` (serializes matrix lanes so concurrent jobs do not compete for the same Personal license seat), preview lanes `continue-on-error: true`, Node 24-native Actions (`actions/checkout@v7`, `actions/upload-artifact@v7`, `actions/setup-dotnet@v6`).
- **Trust boundary:** no `pull_request`/`pull_request_target` — fork code
  never sees `UNITY_*` secrets. Secrets are only referenced inside this
  workflow on standard hosted runners.

#### Version policy

| Lane | Versions | Status |
| --- | --- | --- |
| `smoke-6.0` | `6000.0.85f2` | 6.0 LTS compatibility/support **floor** — not "current". |
| `main-core` (push to main) | `6000.0.85f2`, `6000.3.11f1`, `6000.7.0f1` | `6000.0.85f2` = floor; `6000.3.11f1` = 6.3 LTS; `6000.7.0f1` = 6.7 LTS. |
| `full-6.0-to-6.7` (weekly) | `main-core` + `vars.UNITY_6000_{1..6}_VERSION` | Intermediate lines (including `6000.6`) only run when configured with a real published patch version per var; unset vars are skipped, never guessed. |
| `full-with-previews` (opt-in) | `full-6.0-to-6.7` + `vars.UNITY_6000_8_VERSION`, `vars.UNITY_7000_0_VERSION` | Strictly non-blocking (`continue-on-error`), gated on non-empty vars, **never labeled supported**. |

`package.json` declares `"unity": "6000.0"` — the package support floor.
The matrix above is the *verification* policy, deliberately wider than the
floor and narrower than "everything".

**Unity 6.7 LTS + `com.unity.localization@2.0.0` note:** Unity 6.7 LTS resolves
`com.unity.localization@2.0.0` alongside Unity's built-in `Unity.SmartStrings`
module and marks `UnityEngine.Localization.SmartFormat` `[Obsolete]`. Because
LocSuite I2 Migrator writes `com.unity.localization` `StringTableCollection`
assets, package string formatting still uses
`UnityEngine.Localization.SmartFormat` (`I2ParameterConverterSmartFormatTests`
scopes `#pragma warning disable CS0618` so all 388 tests validate the real
package formatter with zero warnings). Users on 6.7 LTS can optionally run
Unity's Built-in Localization Upgrade Wizard afterward.

#### Runner, disk, and image assumptions

- `ubuntu-latest` ships ~14 GB free. Each lane runs a cleanup step
  (`df -h` before/after) removing unused SDKs (`android`, `ghc`/`ghcup`,
  `dotnet`, `CodeQL`, `boost`) and pruning docker images before pulling
  `unityci/editor` (~3–5 GB compressed per tag). `pwsh`/PowerShell is
  deliberately **kept** — the evaluator step needs it.
- Docker image: `game-ci/unity-test-runner@v4` with explicit
  `customImage: unityci/editor:ubuntu-<version>-base-4.0.0`.
  **Verified in live hosted runs (10.12.2026)** for all three core versions
  (`ubuntu-6000.0.85f2-base-4.0.0`, `ubuntu-6000.3.11f1-base-4.0.0`,
  `ubuntu-6000.7.0f1-base-4.0.0`). Override the rolling suffix with repo var
  `UNITY_EDITOR_IMAGE_ROLLING` (default `4.0.0`). `UNITY_EDITOR_IMAGE`
  (full image ref) is honored **only** for the `smoke-6.0` single-lane debug
  override — every matrix lane otherwise resolves its own
  `unityci/editor:ubuntu-<version>-base-<rolling>` tag, so one var can never
  silently relabel all lanes. For var-configured `6000.1`–`6000.6` versions
  the same tag pattern is assumed — verify the tag exists on Docker Hub
  before setting the version var.
- **`GITHUB_TOKEN` + pinned `cliVersion`:** `GITHUB_TOKEN: ${{ github.token }}`
  and `cliVersion: ${{ vars.GAMECI_CLI_VERSION || 'v0.1.77' }}` avoid
  unauthenticated GitHub API `403` rate-limit failures on `/releases/latest`
  from shared runner IPs. With `permissions: checks: write` and per-version
  `checkName: EditMode Tests (<version>)`, each matrix lane publishes its own
  Check Run cleanly without overwriting sibling lanes.
- **`--shm-size=1025m` on raw `docker run`:** Both raw `docker run`
  invocations (`Headless CLI smoke` and `Capture UI screenshots under xvfb`)
  pass `--shm-size=1025m`. Unity 6.6+/6.7 Linux UDS IPC requires >1 GiB
  shared memory and aborts with exit `134` under Docker's default 64 MB
  `/dev/shm`.
- License secrets (matching `game-ci/cli` `v0.1.77`):
  1. **Personal (free) credentials (active & verified):** `UNITY_EMAIL` +
     `UNITY_PASSWORD` for a dedicated zero-privilege CI Unity account
     (`unity-ci@janbures.dev`, 2FA disabled) via
     `Unity.Licensing.Client --activate-all --include-personal` + `--return-ulf`
     / editor `-returnlicense` EXIT trap, serialized with `max-parallel: 1`.
  2. **Pro/Plus serial:** `UNITY_SERIAL` + `UNITY_EMAIL` + `UNITY_PASSWORD`.
  3. **Offline `.ulf` (`UNITY_LICENSE`):** Enterprise/Industry seats only
     (Unity permanently discontinued manual `.alf -> .ulf` generation for
     Personal seats; a local Windows `Unity_lic.ulf` fails in Linux containers
     with `Code 400: Machine bindings don't match`).
  A guard step fails fast with a sanitized message when none of the three is complete; values are never echoed.

#### Per-lane flow (headless job)

1. Build disposable project at `$GITHUB_WORKSPACE/ci-project` and pre-create
   `$GITHUB_WORKSPACE/artifacts` (both **visible**, non-dot directories —
   `actions/upload-artifact@v7` silently excludes dot-prefixed paths, and
   pre-creating `artifacts/` on the host avoids `root`-only ownership issues):
   copies `TestProject/Assets`, **vendors the package into
   `ci-project/Packages/dev.janbures.locsuite.i2-migrator`** and rewrites
   `Packages/manifest.json` to `"file:dev.janbures.locsuite.i2-migrator"`
   (`file:` paths resolve relative to the project's `Packages/` folder, so
   this is container-portable — no host `$GITHUB_WORKSPACE` paths inside
   the GameCI/docker bind mount), writes its own `ProjectVersion.txt` with
   the matrix version — the repo's `TestProject/ProjectSettings/ProjectVersion.txt`
   is never modified.
2. `game-ci/unity-test-runner@v4`, `testMode: editmode`, relative
   `projectPath: ci-project` / `artifactsPath: artifacts`, per-version
   `checkName: EditMode Tests (${{ matrix.version }})`, pinned
   `cliVersion: ${{ vars.GAMECI_CLI_VERSION || 'v0.1.77' }}`
   (`coverageEnabled` is left unset because `game-ci` CLI `v0.1.77` rejects
   `coverageEnabled: false` as `--no-coverageEnabled`).
3. CLI smoke: raw `docker run --rm --shm-size=1025m -v "$CI_PROJECT_DIR:/project"`
   of the same image executing `I2MigratorCli.RunFromCommandLine`
   (`--mode dry-run --report-dir smoke/Reports/CiSmoke`) against the synthetic
   clean-room CSV fixture. Logs live under `ci-project/smoke/` so they can
   never be confused with EditMode results. The step then asserts **both**
   `migration-report.json` and `migration-report.md` exist and are
   non-empty (`test -s`) — a missing/empty report fails the lane.
4. `run-unity-tests.ps1 -EvaluateOnly` over the produced NUnit XML + editor
   log (same gate as local runs). GameCI v4 writes deterministic outputs
   into `artifactsPath` — `artifacts/editmode-results.xml` (NUnit XML) and
   `artifacts/editmode.log` (the `-logFile` Unity editor log; no
   `customParameters: -logFile` override is needed or wanted, since GameCI
   sets `-logFile` itself). The evaluator binds **strictly** to those two
   files — there is no fallback to `ci-project` logs, so the CLI smoke log
   (`ci-cli-smoke.log`, `license-activate.log`, `license-return.log` under
   `ci-project/smoke/`) can never be evaluated as the EditMode log.
5. `Record Unity version provenance` (`sudo chown` on `$CI_ARTIFACTS_DIR`
   before writing `actual-unity-version.txt`) followed by
   `actions/upload-artifact@v7` (`retention-days: 7`, `if: always()`).

#### License activation inside raw `docker run` (CLI smoke + screenshots)

`unity-editor` does not auto-activate from `UNITY_*` env vars alone. Both
raw-docker lanes therefore mirror `game-ci/cli` `v0.1.77`:

- **Pro/Plus (`UNITY_SERIAL` + `UNITY_EMAIL` + `UNITY_PASSWORD`):** install an
  `EXIT` trap running `-returnlicense -username/-password -quit` **before**
  the `-serial/-username/-password -quit` activation pass, so even a
  mid-activation failure attempts a seat return.
- **Personal (`UNITY_EMAIL` + `UNITY_PASSWORD`, no `UNITY_SERIAL`):** install an
  `EXIT` trap running `/opt/unity/Editor/Data/Resources/Licensing/Client/Unity.Licensing.Client --return-ulf`
  (falling back to `unity-editor -returnlicense` if `Ulf license file not found`),
  then acquire the seat with `--activate-all --include-personal` and fail fast on
  `No seat available` or `No license activation found for this computer`.
- **Offline `.ulf` (`UNITY_LICENSE`):** write the secret verbatim (never echoed)
  to `/root/.local/share/unity3d/Unity/Unity_lic.ulf` inside the container.

Honest caveat: the `EXIT` return trap is **best-effort** (`|| true` inside the
trap) — if a container dies hard (OOM kill or `docker run --rm` teardown race),
the return may not complete until Unity's seat timeout reclaims it. The
`headless` matrix sets `max-parallel: 1` and `unity-ui-screenshots` depends
on `headless` so concurrent jobs do not compete for the same seat.

The CLI smoke raw `docker run` path, Personal seat activation/return, and
the opt-in `unity-ui-screenshots` `xvfb` + `llvmpipe` capture on `6000.7.0f1`
(run `48480214806`) are all **verified on hosted runners**.

#### `unity-ui-screenshots` job — experimental, opt-in only (`6000.7.0f1`)

- Runs **only** on `workflow_dispatch` with `include_screenshots: true`,
  pinned to `6000.7.0f1` (`unityci/editor:ubuntu-6000.7.0f1-base-4.0.0`),
  `ubuntu-latest`, `timeout 600 xvfb-run -a -s "-screen 0 1440x960x24 +extension GLX +render -noreset"`,
  software OpenGL (`LIBGL_ALWAYS_SOFTWARE=1`, `GALLIUM_DRIVER=llvmpipe`,
  `-force-glcore`), with `continue-on-error: true` — opting in can never fail
  the headless matrix even if capture hits an issue.
- Installs `fonts-noto-cjk` + `fontconfig` (`fc-cache -f`) inside the
  ephemeral Docker container before license activation so OS CJK fallback
  glyphs render cleanly in the Linux Editor UI with zero repo or UPM package
  bloat.
- Builds a second disposable project at the **visible** `ci-project-shots/`
  dir (same vendored-package approach; dot-prefixed dirs are silently
  excluded by `actions/upload-artifact@v7`) and drops a temporary
  `Assets/Editor/LocSuiteCiScreenshot.cs` **only inside the disposable
  project** (never committed). `Capture()` opens `I2MigratorWindow` as a
  utility window (`1280×840`, `minSize 1180×760`), loads
  `Assets/I2LocSuite/synthetic_i2_export.csv`, and drives a 4-stage
  `EditorApplication.update` state machine (`>= 15` frames and `>= 1.5s` per
  stage, `Repaint()` each tick — **no `Thread.Sleep`**) capturing
  `InternalEditorUtility.ReadScreenPixel` PNGs across all four wizard steps
  (`01-source.png`, `02-preview.png`, `03-migrate.png`, `04-report.png`, plus
  optional X11 `scrot`/`import` fallback on step 0), logging non-black pixel
  counts and unique quantized colors before exiting cleanly.
- Uploads PNGs + Unity log (`unity-6000.7.0f1-ui-screenshots`,
  `retention-days: 7`). **No pixel diffing, no gating** — screenshots are for
  human review.

**Known caveats:**

- Hosted Linux capture exercises the dark Editor theme on `6000.7.0f1`;
  light-theme and Windows `-force-d3d12` captures remain local checks.
- The lane stays **disabled by default** (`include_screenshots` defaults to
  `false`) and non-blocking (`continue-on-error: true`).

## 3. Hosted validation status & remaining optional checks

Completed on standard GitHub-hosted runners (`ubuntu-latest`/`windows-latest` + GameCI):
- `pr-gate.yml` (secret-free fork PR gate, Node 24 actions).
- `unity-compatibility.yml` `smoke-6.0` (`6000.0.85f2`) and `main-core` (`6000.0.85f2`, `6000.3.11f1`, `6000.7.0f1`) with Personal CI seat activation, EditMode tests, CLI smoke dry-run + reports, provenance, and zero Node 20 deprecation warnings.
- Automatic triggers re-enabled: `push` to `main` (`main-core`, verified live in run `48475288401`) and weekly Monday `06:00 UTC` `schedule` (`full-6.0-to-6.7`).
- `unity-ui-screenshots` (`6000.7.0f1` opt-in 4-step screenshot capture via `xvfb` + `llvmpipe` + `-force-glcore` + `ReadScreenPixel`).

Remaining optional checks:
1. Optionally configure `UNITY_6000_{1..6}_VERSION` before or around the weekly `full-6.0-to-6.7` schedule.
2. Optionally dispatch `full-with-previews` after setting `UNITY_6000_8_VERSION` / `UNITY_7000_0_VERSION` to real published versions with existing `unityci/editor` tags.
3. Decide whether to require `PR Gate` status checks in branch protection on `main`.

## 4. Verification ledger

### Locally verified (Windows workstation, 09.12.2026–10.12.2026)

- `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-pure-csharp-tests.ps1`
  → `dotnet test exit: 0 | TRX executed: 294 | TRX total: 294 | TRX failed+error: 0` — **294 tests, 0 failures, 0 warnings** (Windows PowerShell 5.1; also verified on `pwsh` 7.7.0).
- `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-release-rc.ps1 -AllowDirty` → `RESULT: PASSED` (static RC + clean-room checks; git-status check skipped via `-AllowDirty`).
- `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-unity-tests.ps1 -UnityVersions "6000.3.11f1"` → **388 passed, 0 failed, 0 skipped, 0 compiler/package warnings, 0 errors**.

### Hosted GitHub Actions verification (10.12.2026)

- **`pr-gate.yml` (`PR Gate`) — PASSED** on PR #9 (run `48471608217`, `99a2c34`, Node 24 actions):
  - `Secret-free checks (ubuntu-latest)`: PyYAML syntax validation, 8-case matrix-plan preflight, PowerShell AST parse, **294/294** pure-C# NUnit tests on .NET 8, and synthetic evaluator smoke test.
  - `Static release-candidate gate (windows-latest)`: `verify-release-rc.ps1 -AllowDirty` **PASSED**.
- **`unity-compatibility.yml` (`smoke-6.0`, run `48460000960`, `b3a25e9`) — PASSED:**
  - `6000.0.85f2 (b028303d8e7d)`: **388 passed, 0 failed, 0 skipped**, `0` compiler/package/Unity-log warnings, `0` errors (`GATE: PASS`), CLI smoke green (`migration-report.json` + `migration-report.md` emitted).
- **`unity-compatibility.yml` (`main-core`, run `48471765530`, `94804f0`) — PASSED across all 3 LTS versions** on standard `ubuntu-latest` + `game-ci/unity-test-runner@v4`, with **0 Actions annotations** (zero Node 20 deprecation warnings):
  - `6000.0.85f2 (b028303d8e7d)` (`unityci/editor:ubuntu-6000.0.85f2-base-4.0.0`): **388 passed, 0 failed, 0 skipped**, `0` compiler/package/Unity-log warnings, `0` errors, `GATE: PASS`, CLI smoke green.
  - `6000.3.11f1 (3000ef702840)` (`unityci/editor:ubuntu-6000.3.11f1-base-4.0.0`): **388 passed, 0 failed, 0 skipped**, `0` compiler/package/Unity-log warnings, `0` errors, `GATE: PASS`, CLI smoke green.
  - `6000.7.0f1 (ea2b73bb28cf)` (`unityci/editor:ubuntu-6000.7.0f1-base-4.0.0`): **388 passed, 0 failed, 0 skipped**, `0` compiler/package/Unity-log warnings, `0` errors, `GATE: PASS`, CLI smoke green.
- **`unity-compatibility.yml` (automatic `push` to `main`, `main-core`, run `48475288401`, `a52d5ed`) — PASSED across all 3 LTS versions** (`Resolve matrix`, `6000.0.85f2`, `6000.3.11f1`, `6000.7.0f1`).
- **`unity-compatibility.yml` (`unity-ui-screenshots` on `6000.7.0f1`, run `48480214806`, `bb4de53`, updated with CJK fallback fonts in run `48485857070`, `94909fc`) — PASSED:**
  - Rendered `I2MigratorWindow` (`1280×840`) under `xvfb-run` (`1440x960x24`) + software OpenGL (`Renderer: llvmpipe (LLVM 20.1.2, 256 bits)`, `4.5 (Core Profile) Mesa 25.2.8-0ubuntu0.24.04.5`, `-force-glcore`) with `fonts-noto-cjk` + `fontconfig` (`fc-cache -f`) installed in the container.
  - Captured all four wizard steps via `InternalEditorUtility.ReadScreenPixel` (`1075200/1075200` non-black pixels each, visually confirmed crisp across Latin and Japanese `こんにちは` text): `01-source.png` (`127,451` bytes, `187` colors), `02-preview.png` (`134,760` bytes, `146` colors in run `48485857070`), `03-migrate.png` (`81,260` bytes, `190` colors), `04-report.png` (`146,046` bytes, `196` colors).

### Earlier hosted troubleshooting (09.12.2026)

- Initial `smoke-6.0` attempts hit Windows `Unity_lic.ulf` Linux machine-binding mismatch (`run 48420988255`, `Code 400: Machine bindings don't match`) and `coverageEnabled: false` argument rejection in `game-ci` CLI `v0.1.77` (`run 48429248848`). Both were resolved, and the temporary `.github/workflows/request-unity-alf.yml` helper was removed once Unity confirmed manual `.alf -> .ulf` activation is restricted to Enterprise/Industry seats and Personal CI activation succeeded via `unity-ci@janbures.dev`.

### NOT yet verified on hosted runners

- Optional var-configured `6000.1`–`6000.6` intermediate lanes and non-blocking `6000.8` / `7000.0` preview lanes.

### Optional configuration

- Optional repository variables: `UNITY_6000_{1..6}_VERSION`,
  `UNITY_6000_8_VERSION`, `UNITY_7000_0_VERSION`,
  `UNITY_EDITOR_IMAGE`, `UNITY_EDITOR_IMAGE_ROLLING`,
  `GAMECI_CLI_VERSION`.
- Optional branch protection: require `PR Gate` checks (`Secret-free checks (ubuntu-latest)` and `Static release-candidate gate (windows-latest)`) on `main`.
