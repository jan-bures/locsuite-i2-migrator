# CI Compatibility Workflows

How LocSuite I2 Migrator is verified on GitHub Actions, what runs where,
and what is verified locally vs. still pending first hosted runs.

Last updated: 09.12.2026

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

### `.github/workflows/unity-compatibility.yml` — trusted matrix (currently manual `workflow_dispatch`)

- Triggers: `workflow_dispatch` only with `mode` choice (default `smoke-6.0`, plus `main-core`, `full-6.0-to-6.6`, `full-with-previews`) and `include_screenshots` boolean (default **false**). Remains `workflow_dispatch`-only until a container-matched `UNITY_LICENSE` `.ulf` (generated from `.github/workflows/request-unity-alf.yml`) or Pro/Plus credentials are configured and `smoke-6.0` + `main-core` pass, at which point `push` (`main-core`) and weekly `schedule` (`full-6.0-to-6.6`) can be re-enabled.
- `permissions: contents: read`, `ubuntu-latest` only, `timeout-minutes: 90`,
  `fail-fast: false`, `max-parallel: 1` (serializes matrix lanes so concurrent jobs do not exhaust Personal seats), preview lanes `continue-on-error: true`.
- **Trust boundary:** no `pull_request`/`pull_request_target` — fork code
  never sees `UNITY_*` secrets. Secrets are only referenced inside this
  workflow on standard hosted runners.

#### Version policy

| Lane | Versions | Status |
| --- | --- | --- |
| `smoke-6.0` | `6000.0.85f2` | Historical LTS (standard support ended Oct 2026). Retained as the `6000.0+` compatibility/support **floor** — not "current". |
| `main-core` (push to main) | `6000.0.85f2`, `6000.3.11f1`, `6000.6.8f1` | `6000.3` = current LTS (supported to Dec 2027); `6000.6.8f1` = current incremental Update; `6000.0.85f2` = floor. |
| `full-6.0-to-6.6` (weekly) | main-core + `vars.UNITY_6000_{1,2,3,4,5}_VERSION` | Intermediate lines only run when Jan configures a real published patch version per var; unset vars are skipped, never guessed. |
| `full-with-previews` (opt-in) | full + `vars.UNITY_6000_7_VERSION`, `vars.UNITY_7000_0_VERSION` | Strictly non-blocking (`continue-on-error`), gated on non-empty vars, **never labeled supported**. |

`package.json` declares `"unity": "6000.0"` — the package support floor.
The matrix above is the *verification* policy, deliberately wider than the
floor and narrower than "everything".

#### Runner, disk, and image assumptions

- `ubuntu-latest` ships ~14 GB free. Each lane runs a cleanup step
  (`df -h` before/after) removing unused SDKs (`android`, `ghc`/`ghcup`,
  `dotnet`, `CodeQL`, `boost`) and pruning docker images before pulling
  `unityci/editor` (~3–5 GB compressed per tag). `pwsh`/PowerShell is
  deliberately **kept** — the evaluator step needs it.
- Docker image: `game-ci/unity-test-runner@v4` with explicit
  `customImage: unityci/editor:ubuntu-<version>-base-4.0.0`.
  **Verified on Docker Hub (09.12.2026)** for all three core versions
  (`ubuntu-6000.0.85f2-base-4.0.0`, `ubuntu-6000.3.11f1-base-4.0.0`,
  `ubuntu-6000.6.8f1-base-4.0.0`). The `-base` tag is assumed sufficient for
  EditMode tests; if GameCI requires a target-platform suffix, override the
  rolling suffix with repo var `UNITY_EDITOR_IMAGE_ROLLING` (default `4.0.0`).
  `UNITY_EDITOR_IMAGE` (full image ref) is honored **only** for the
  `smoke-6.0` single-lane debug override — every matrix lane always resolves
  its own `unityci/editor:ubuntu-<version>-base-<rolling>` tag, so one var
  can never silently relabel all lanes. For var-configured
  6000.1–6000.5 versions the same tag pattern is assumed — verify the tag
  exists on Docker Hub before setting the version var.
- `githubToken` is intentionally **not** passed: with `contents: read` the
  action cannot create check runs; results are consumed via uploaded
  artifacts instead.
- License secrets (matching `game-ci/cli` `v0.1.77`):
  1. `UNITY_LICENSE` (`.ulf` file generated from the Linux container's `.alf` via `.github/workflows/request-unity-alf.yml`, matching `unityci/editor`'s fixed `/etc/machine-id` without storing any Unity account password or disabling 2FA in GitHub Secrets; a local Windows `Unity_lic.ulf` fails in Linux containers with `Code 400: Machine bindings don't match`)
  2. `UNITY_SERIAL` + `UNITY_EMAIL` + `UNITY_PASSWORD` (Pro/Plus serial)
  3. `UNITY_EMAIL` + `UNITY_PASSWORD` (Personal free seat via `Unity.Licensing.Client --activate-all --include-personal` + `--return-ulf` EXIT trap; requires 2FA disabled on that account).
  A guard step fails fast with a sanitized message when none of the three is complete; values are never echoed.

### `.github/workflows/request-unity-alf.yml` — secret-free Linux container `.alf` generator

- Triggers: manual `workflow_dispatch` with `unity_version` (default `6000.0.85f2`). Zero secrets required (`permissions: contents: read`).
- Runs `unity-editor -batchmode -nographics -quit -createManualActivationFile` inside the exact `unityci/editor:ubuntu-<version>-base-4.0.0` container so the exported `Unity_v*.alf` captures the container's `/etc/machine-id` / `Machine Id`.
- Uploads `Unity_v*.alf` and `create-alf.log` (`retention-days: 1`) so Jan can convert it to a container-bound `Unity_lic.ulf` and save it as `UNITY_LICENSE` without storing any Unity password in CI.

#### Per-lane flow (headless job)

1. Build disposable project at `$GITHUB_WORKSPACE/ci-project` (a **visible**,
   non-dot directory — `actions/upload-artifact@v4` silently excludes
   dot-prefixed paths): copies
   `TestProject/Assets`, **vendors the package into
   `ci-project/Packages/dev.janbures.locsuite.i2-migrator`** and rewrites
   `Packages/manifest.json` to `"file:dev.janbures.locsuite.i2-migrator"`
   (`file:` paths resolve relative to the project's `Packages/` folder, so
   this is container-portable — no host `$GITHUB_WORKSPACE` paths inside
   the GameCI/docker bind mount), writes its own `ProjectVersion.txt` with
   the matrix version — the repo's `TestProject/ProjectSettings/ProjectVersion.txt`
   is never modified.
2. `game-ci/unity-test-runner@v4`, `testMode: editmode`, relative
   `projectPath: ci-project` / `artifactsPath: artifacts` (`coverageEnabled`
   is left unset because `game-ci` CLI `v0.1.77` rejects `coverageEnabled: false`
   as `--no-coverageEnabled`).
3. CLI smoke: raw `docker run -v $CI_PROJECT_DIR:/project` of the same
   image executing `I2MigratorCli.RunFromCommandLine` (`--mode dry-run
   --report-dir smoke/Reports/CiSmoke`) against the synthetic clean-room
   CSV fixture. Logs live under `ci-project/smoke/` so they can never be
   confused with EditMode results. The step then asserts **both**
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
5. `actions/upload-artifact@v4` (`retention-days: 7`, `if: always()`).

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
`headless` matrix sets `max-parallel: 1` and `unity-6-0-ui-screenshots` depends
on `headless` so concurrent jobs do not compete for the same seat.

The raw `docker run` paths are **unverified on hosted runners** (next `smoke-6.0`
dispatch will confirm).

#### `unity-6-0-ui-screenshots` job — experimental, opt-in only

- Runs **only** on `workflow_dispatch` with `include_screenshots: true`,
  pinned to `6000.0.85f2`, `ubuntu-latest`, `xvfb-run -a -s "-screen 0
  1280x800x24"`, with `continue-on-error: true` — opting in can never fail
  the workflow even if xvfb/license/capture breaks.
- Builds a second disposable project at the **visible** `ci-project-shots/`
  dir (same vendored-package approach; dot-prefixed dirs are silently
  excluded by `actions/upload-artifact@v4`) and
  drops a temporary `Assets/Editor/LocSuiteCiScreenshot.cs` **only inside
  the disposable project** (never committed). `Capture()` opens
  `I2MigratorWindow` via `EditorWindow.GetWindow`, forces a 1280×800
  layout, then registers an `EditorApplication.update` callback that counts
  ~20 repaint frames (`window.Repaint()` each tick — **no
  `Thread.Sleep`**, which would block Unity's main thread before any
  UI Toolkit frame draws), fires `ScreenCapture.CaptureScreenshot` + an
  X11 root grab (`scrot`/`import`) if the image ships them, unsubscribes
  itself, and exits after ~30 frames.
- Uploads PNGs + Unity log (`retention-days: 7`). **No pixel diffing, no
  gating** — screenshots are for human review.

**Known limitations (honest status):**

- Graphical capture on Linux `xvfb` + Mesa inside `unityci/editor` is
  **unverified on hosted runners**. The verified local route is Windows
  Unity with `-force-d3d12` (per project docs); the hosted Linux route may
  produce black/empty captures, lack `scrot`/`import`, or fail license
  activation inside a raw `docker run` (the GameCI entrypoint's activation
  behavior for `UNITY_*` env vars is assumed, not confirmed).
- `ScreenCapture.CaptureScreenshot` in batchmode may capture a blank
  buffer; the X11 fallback depends on tools present in the image.
- The window is captured in its default Source step state only; driving
  Preview/Report states would need additional editor scripting.
- Because of all this, the lane is **disabled by default**
  (`include_screenshots` defaults to `false`) and never blocks anything.

## 3. Hosted validation rollout plan

1. Jan enables Actions on the repo and sets license secrets
   (`UNITY_LICENSE` or `UNITY_SERIAL`+`UNITY_EMAIL`+`UNITY_PASSWORD`).
2. Merge this branch; confirm `pr-gate.yml` passes on the PR (secret-free,
   fork-safe).
3. First hosted run: `workflow_dispatch` → `mode: smoke-6.0` on
   `unity-compatibility.yml`. Verify the `6000.0.85f2` lane end-to-end
   (EditMode XML evaluation + CLI smoke + artifacts). Fix image-tag or
   license-activation assumptions here before expanding.
4. Then `mode: main-core` (covers push-to-main behavior), then let the
   weekly `full-6.0-to-6.6` schedule run.
5. Optionally dispatch `full-with-previews` after setting
   `UNITY_6000_7_VERSION`/`UNITY_7000_0_VERSION` to real published versions
   with existing `unityci/editor` tags.
6. Try `include_screenshots: true` once; inspect artifacts before relying
   on the lane.

## 4. Verification ledger

### Locally verified (this machine, 09.12.2026)

- `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-pure-csharp-tests.ps1`
  → `dotnet test exit: 0 | TRX executed: 294 | TRX total: 294 | TRX failed+error: 0` — **294 tests, 0 failures, 0 warnings** (Windows PowerShell 5.1).
- `pwsh -NoProfile -File scripts/run-pure-csharp-tests.ps1` → same result, **294/294** (pwsh 7.7.0).
- `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-release-rc.ps1 -AllowDirty` → `RESULT: PASSED` (all 9 static checks; git-status check skipped via `-AllowDirty`).
- Docker Hub tag check via API: `ubuntu-6000.0.85f2-base-4.0.0`,
  `ubuntu-6000.3.11f1-base-4.0.0`, `ubuntu-6000.6.8f1-base-4.0.0` all exist.
- GameCI docs (`game.ci/docs/github/test-runner`): `testMode: editmode`,
  `customImage`, `artifactsPath` output, Linux-only constraint confirmed.

### Hosted GitHub Actions verification (09.12.2026)

- **`pr-gate.yml` (`PR Gate`) — PASSED** on PR #1 (`950b8ac`):
  - `Secret-free checks (ubuntu-latest)`: PyYAML syntax validation, 8-case matrix-plan preflight, PowerShell AST parse, **294/294** pure-C# NUnit tests on .NET 8, and synthetic evaluator smoke test (`clean` accepted, failed XML + compiler warning rejected).
  - `Static release-candidate gate (windows-latest)`: `verify-release-rc.ps1 -AllowDirty` **PASSED** (`10/10` checks).
- **`unity-compatibility.yml` (`smoke-6.0`, run `48420988255`) — BLOCKED on Windows `.ulf` machine bindings:**
  - Standard `ubuntu-latest` matrix resolution, checkout, secret presence check, disk cleanup, disposable project build, `unityci/editor:ubuntu-6000.0.85f2-base-4.0.0` Docker pull, provenance logging (`actual-unity-version.txt`), and artifact upload all succeeded.
  - `game-ci/unity-test-runner@v4` failed before project import with `[Licensing::Client] Error: Code 400 while processing request (status: Machine bindings don't match)` (`Machine Id: D7nTUnjNAmtsUMcnoyrqkgIbYdM=`) when loading the Windows `Unity_lic.ulf` secret.
- **`unity-compatibility.yml` (`smoke-6.0`, run `48429248848`) — FAILED in GameCI CLI argument parsing:**
  - Setting `coverageEnabled: false` on `game-ci/unity-test-runner@v4` caused `game-ci` CLI `v0.1.77` to pass `--no-coverageEnabled`, which exited `1` (`[WARN] Unknown argument: noCoverageEnabled`) before invoking Docker. Removed `coverageEnabled: false` and removed account credentials from CI in favor of `.github/workflows/request-unity-alf.yml` -> `UNITY_LICENSE`.

### NOT yet verified — requires container `.ulf` (`UNITY_LICENSE`) run

- `game-ci/unity-test-runner@v4` container `.ulf` activation + EditMode execution + `artifacts/editmode-results.xml` / `artifacts/editmode.log` evaluation inside `unityci/editor:ubuntu-*-base-4.0.0`.
- Raw `docker run` license activation and headless CLI smoke step (`I2MigratorCli.RunFromCommandLine`) inside the GameCI container.
- The opt-in `unity-6.0-ui-screenshots` lane (xvfb capture, scrot/import availability, PNG validity).

### Jan's prerequisites

- Run `.github/workflows/request-unity-alf.yml` (`workflow_dispatch`, no secrets needed), download the uploaded `Unity_v6000.0.85f2.alf` artifact, convert it to `.ulf`, and save the `.ulf` contents in repository secret `UNITY_LICENSE` (keeping Jan's Unity account 2FA enabled and password off GitHub Secrets).
- Optional repository variables: `UNITY_6000_{1..5}_VERSION`,
  `UNITY_6000_7_VERSION`, `UNITY_7000_0_VERSION`,
  `UNITY_EDITOR_IMAGE`, `UNITY_EDITOR_IMAGE_ROLLING`.
- Decide branch-protection use of the `PR Gate` checks after first green run.
