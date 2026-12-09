# Publisher Onboarding Checklist — v1.0.0

**Date:** 09.12.2026
**Scope:** Technical release preparation for LocSuite I2 Migrator v1.0.0 (`JAN-10` / `JAN-13`).

This document separates what is **technically verified** (Section A) from what **only Jan can do** (Section B). Agents must never perform Section B actions — no publishing, no form submissions, no external messages, no visibility changes.

> **Phase scope:** Paid LocSuite (Phase 2) is **out of scope** for this release. v1.0.0 is the free, MIT-licensed I2 migrator only.

---

## Section A — Technical RC Readiness Checklist

All items below are verifiable locally by `scripts/verify-release-rc.ps1` and the three-version Unity 6 test/CLI runs (`6000.0.85f2`, `6000.3.11f1`, `6000.6.8f1`). As of 09.12.2026 all checks pass.

### Package metadata

- [x] `package.json` is valid UTF-8 JSON at version `1.0.0`
- [x] `"unity": "6000.0"` support floor declared (distinct from verified versions)
- [x] `"license": "MIT"`, `"com.unity.localization": "1.5.14"`, `"com.unity.ugui": "2.0.0"` dependencies intact
- [x] `changelogUrl` syntax verified locally (points at `Packages/dev.janbures.locsuite.i2-migrator/CHANGELOG.md` on `main`; returns 404 until Section B3 merges to `main` and switches repo public)

### Documentation & changelog

- [x] Root `CHANGELOG.md` and `Packages/dev.janbures.locsuite.i2-migrator/CHANGELOG.md` document v1.0.0 (09.12.2026)
- [x] Package `CHANGELOG.md.meta` exists in Unity `TextScriptImporter` format, LF endings, unique GUID
- [x] Root `README.md` Status reflects v1.0.0 Release Candidate with verification summary
- [x] `docs/release/v1.0.0-release-notes.md` written
- [x] `docs/release/asset-store-listing-draft.md` written (review draft only)
- [x] `docs/getting-started.md` and `docs/architecture.md` current

### License

- [x] Root `LICENSE` and `Packages/dev.janbures.locsuite.i2-migrator/LICENSE.md` are MIT-identical

### Architecture gates

- [x] Both asmdefs (`Editor/LocSuite.I2Migrator.Editor.asmdef`, `Tests/Editor/LocSuite.I2Migrator.Editor.Tests.asmdef`) are `includePlatforms: ["Editor"]` only
- [x] Zero `I2.Loc` compile dependency — no `using I2` directives, no `I2` assembly references
- [x] Zero idle Editor polling — zero `EditorApplication.update` subscriptions in shipping `Editor/` code (`AssemblyGuardTests` uses a temporary probe cleaned up in `finally`)
- [x] No `AppDomain.CurrentDomain.GetAssemblies` / `GetInstanceID(` reflection workarounds in Editor or test sources

### Unity asset hygiene

- [x] Every file and directory under `Packages/dev.janbures.locsuite.i2-migrator/` has a `.meta` file; zero orphans
- [x] All `.meta` files use LF endings and unique lowercase 32-hex GUIDs

### Verification runs

- [x] `scripts/verify-release-rc.ps1` passes all static gates
- [x] `scripts/run-pure-csharp-tests.ps1` — **294 pure-C# NUnit tests, 0 failures, 0 warnings**
- [x] `scripts/run-unity-tests.ps1 -UnityVersions "6000.0.85f2,6000.3.11f1,6000.6.8f1"` — **387 EditMode tests, 0 failures, 0 compiler warnings, 0 package warnings** (`6000.0.85f2` and `6000.6.8f1` run in disposable projects without mutating root `TestProject`; fresh-project runs emit upstream `com.unity.localization` 1.5.14 Addressables `OnlyHash` log warnings)
- [x] Headless CLI dry-run and execute smoke runs pass on all three verified Editor versions (`6000.0.85f2`, `6000.3.11f1`, `6000.6.8f1`)

### Media assets on hand

- [x] `docs/media/editor-window-source.png`, `editor-window-preview.png`, `editor-window-migrate.png`, `editor-window-report.png`
- [x] `docs/media/workflow-demo.gif`

---

## Section B — Jan's Manual Action & Approval Gates

**These items require Jan's explicit action and approval. They are NEVER automated.** Technical readiness (Section A) does not imply any of these are done or approved.

### B1. Unity Asset Store Publisher account

- [ ] Create/confirm the Unity Asset Store **Publisher account**
- [ ] Complete **tax profile** and **payout configuration**
- [ ] Review and accept the **Publisher EULA**
- [ ] (Read-only prep done: `docs/release/asset-store-listing-draft.md` is ready for review)

### B2. Asset Store listing assets

- [ ] Create or commission **Unity-specific promotional key art**: package icon, card image, social/key image (see the Media Asset Inventory in `asset-store-listing-draft.md`)
- [ ] Review and approve `docs/release/asset-store-listing-draft.md` content for the portal
- [ ] Approve use of the five repo media assets as listing screenshots/demo material

### B3. Repository publication gates

- [ ] Approve merge of `locsuite/phase-1-migrator` to `main`
- [ ] Push commits and tag **`v1.0.0`** to `jan-bures/locsuite-i2-migrator`
- [ ] Publish the **GitHub Release** for v1.0.0
- [ ] Switch repo visibility from **private to public** if ready (required for the public UPM Git URL install path)
- [ ] Re-verify `package.json` `changelogUrl` returns HTTP 200 after merging to `main` and switching visibility to public

### B4. Submission & announcements

- [ ] Submit the package on the **Unity Asset Store** portal (free listing)
- [ ] Any external announcements (social, newsletter, community posts) — only with Jan's explicit approval

---

## Notes

- The UPM Git URL install path (`https://github.com/jan-bures/locsuite-i2-migrator.git?path=/Packages/dev.janbures.locsuite.i2-migrator`) requires the repo to be public — hence B3 ordering matters.
- Paid LocSuite tiers (Phase 2) are explicitly out of scope for v1.0.0.
