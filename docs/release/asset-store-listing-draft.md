# Unity Asset Store Listing — Draft (v1.0.0)

**Status:** Reviewable draft for `JAN-10` / `JAN-13`. Nothing here has been submitted. All portal actions, asset uploads, and approvals are manual gates owned by Jan — see [`publisher-onboarding-checklist.md`](publisher-onboarding-checklist.md).

**Date:** 09.12.2026

---

## Package identity

| Field | Value |
|---|---|
| **Title** | LocSuite I2 Migrator |
| **Short tagline** | Migrate I2 Localization projects to Unity Localization — safely, reviewably, for free. |
| **Publisher** | Jan Bureš (LocSuite) |
| **Category suggestion** | Tools / Localization |
| **Price** | Free |
| **License** | MIT |
| **Unity versions** | 6000.0 and later (verified on 6000.3.11f1 and 6000.6.8f1) |

## Description (portal-ready draft)

I2 Localization has not been updated since September 2024, and its Google Sheets sync is broken. Moving an existing project to Unity's official Localization package by hand means converting hundreds of terms, language codes, parameter syntax, and every `Localize` component in your scenes and prefabs — slow and easy to get wrong.

**LocSuite I2 Migrator does the migration for you.** It reads your I2 sources, shows you a complete preview of what will change, and only writes assets after you approve the exact plan.

**How it works**

- Add your I2 `LanguageSource` assets, scenes, prefabs, or CSV/TSV exports.
- Run the dry-run preview: a read-only, deterministic diff of every locale, string table, entry, and component rewrite — plus a manual review list for anything that needs a human decision.
- Click **Apply Reviewed Plan**. The migrator executes the plan you just reviewed — never a fresh, unreviewed one.
- Export `migration-report.json` / `migration-report.md` for your records or CI.

**Two ways to run**

- **Editor window** — a guided four-step workflow (Source → Preview → Migrate → Report) built with UI Toolkit.
- **Headless CLI** — run migrations in batchmode or CI with `-executeMethod`, full flag control, and exit codes for automation.

**What gets migrated**

- I2 terms and translations → Unity `StringTableCollection`s and `Locale` assets (single table, prefix split, or custom regex split).
- I2 `{[PARAM]}` parameters → Unity Smart Strings `{PARAM}`.
- `I2.Loc.Localize` components on `TMP_Text`, legacy `Text`, `Image`, and `SpriteRenderer` → `LocalizeStringEvent` / `LocalizeSpriteEvent`.
- I2 language codes → Unity locale codes, with overrides for cases like `zh-CN` → `zh-Hans`.

**Safe by design**

- **Zero dependency on I2 Localization** — the tool parses I2 YAML/CSV directly and never needs I2 scripts to compile.
- **Non-destructive by default** — dry-run first, reviewed apply, and I2 component removal is off until you choose it.
- **Editor-only** — no runtime code, no player-build cost, no idle Editor polling.
- **Honest about limits** — plurals, gender forms, sprite/font terms, callbacks, and C# callsites are flagged for manual review rather than guessed at.

## Technical details (for the portal's technical questionnaire)

- **Package type:** Unity Package Manager package, installed via Git URL (`?path=/Packages/dev.janbures.locsuite.i2-migrator`).
- **Footprint:** Editor-only — all code lives under an `Editor`-platform `asmdef`. Zero runtime assemblies, zero runtime overhead.
- **Unity versions:** `6000.0+` support floor; verified in batchmode on `6000.3.11f1` and `6000.6.8f1`.
- **Dependencies:** `com.unity.localization` 1.5.14, `com.unity.ugui` 2.0.0.
- **I2 Localization dependency:** none at compile time or runtime. I2 assets are parsed via Unity YAML and CSV/TSV; live components are inspected via `SerializedObject`/reflection.
- **Asset Store Guideline 1.1.m compliance:** no `EditorApplication.update` or any other idle Editor polling; all work is event-driven or user/CLI initiated.
- **Testing:** 304 NUnit EditMode tests, 0 warnings, using clean-room synthetic fixtures — no third-party I2 Localization source code is included.
- **License:** MIT.

## Media asset inventory

### Already captured — real Unity 6 Editor captures (in repo)

| Asset | Path | Notes |
|---|---|---|
| Editor window — Source step | `docs/media/editor-window-source.png` | Live capture, Unity 6 |
| Editor window — Preview step | `docs/media/editor-window-preview.png` | Live capture, Unity 6 |
| Editor window — Migrate step | `docs/media/editor-window-migrate.png` | Live capture, Unity 6 |
| Editor window — Report step | `docs/media/editor-window-report.png` | Live capture, Unity 6 |
| Workflow demo | `docs/media/workflow-demo.gif` | Animated walkthrough of the four-step workflow |

### Jan must supply / approve for the Asset Store portal

The store requires marketing artwork that is **not** in the repo and cannot be auto-generated. Jan must create or commission and approve:

- **Package icon** — Asset Store icon (per current portal specs).
- **Card image / key art** — main listing card artwork.
- **Social / key image** — promotional banner for the store page and marketing.
- **Optional:** additional screenshots or a short trailer if desired.

> The five repo media assets above are suitable as listing screenshots/demo material once Jan approves their use on the store page.
