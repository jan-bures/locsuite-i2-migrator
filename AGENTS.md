# AGENTS.md

Working guide for contributors and coding agents on `locsuite-i2-migrator`.

## Technical Guardrails

- **Target engine:** Unity 6 (`6000.0+`), verified in batchmode and CI on `6000.0.85f2`, `6000.3.11f1`, and `6000.7.0f1` (LTS).
- **Zero I2 compile dependency:** Never import or require `I2.Loc` assemblies to compile. Parse I2 assets and prefabs via Unity YAML + CSV/TSV, and inspect live I2 components via `SerializedObject` / reflection when present.
- **Editor-only footprint:** All package code lives under an Editor-only `asmdef` (`includePlatforms: ["Editor"]`). Zero runtime overhead, zero player-build cost, and zero idle `EditorApplication.update` polling.
- **Safe by default:** Always run dry-run analysis and display a clear diff + manual-review report before mutating assets, scenes, or prefabs.
- **UI Toolkit for Editor UI:** Author Editor windows cleanly with UXML/USS (dark + light Unity Editor themes) and plain-spoken copy.

## Style & Clean-Room Rules

- Direct, plain-spoken American English; `dd.mm.YYYY` dates in docs/changelog notes.
- Never commit secrets, tokens, or proprietary third-party code (including any I2 Localization source code — use clean-room synthetic test fixtures only).
