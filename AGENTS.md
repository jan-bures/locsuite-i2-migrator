# AGENTS.md

Working guide for coding agents on `locsuite-i2-migrator` (Phase 1 of **LocSuite**, part of [`jan-bures/dev`](https://github.com/jan-bures/dev)).

## Source of Truth

- **Notion:** product strategy, pricing, competitors, launches, decisions (see `jan-bures/dev/docs/ops/workspace-map.md`).
- **Linear (`JAN`):** issues, milestones, bugs.
- **Git (`jan-bures/locsuite-i2-migrator`):** code, Unity UPM package, tests, technical architecture.

## Technical Guardrails

- **Target engine:** Unity 6 (`6000.0+`), verified in batchmode against local `6000.3.11f1` and `6000.6.8f1`.
- **Zero I2 compile dependency:** Never import or require `I2.Loc` assemblies to compile. Parse I2 assets/prefabs via Unity YAML + CSV/TSV, and inspect live I2 components via `SerializedObject` / reflection when present.
- **Editor-only footprint:** All package code lives under an Editor-only `asmdef` (`includePlatforms: ["Editor"]`). Zero runtime overhead, zero release-build bloat, zero idle Editor `Update` polling (respects Unity Asset Store Guideline `1.1.m`).
- **Safe by default:** Always run dry-run analysis and display a clear diff + manual-review report before mutating assets, scenes, or prefabs.
- **UI Toolkit for Editor UI:** Author Editor windows cleanly with UXML/USS (dark + light Unity Editor themes), plain-spoken copy, zero clutter.

## Style & Hard Gates

- Direct, plain-spoken American English; `dd.mm.YYYY` dates in ops/docs notes.
- Never publish releases, switch repo visibility to public, send external emails, or post publicly without Jan's explicit approval.
- Never commit secrets, tokens, or proprietary third-party code (including any I2 Localization source code — use clean-room synthetic test fixtures only).
