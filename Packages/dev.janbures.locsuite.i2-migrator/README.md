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
- Always dry-run first: every migration produces a reviewable plan and diff before touching assets.

## Requirements

| | |
|---|---|
| **Unity support floor** | Unity **6000.0** or later (`"unity": "6000.0"`) |
| **Verified Editor versions** | `6000.3.11f1` and `6000.6.8f1` (batchmode NUnit EditMode suite, zero compiler warnings) |
| **Dependencies** | `com.unity.localization` 1.5.14, `com.unity.ugui` 2.0.0 |

> The package declares a `6000.0` floor, but it is only *verified* on the two Editor versions listed above. Older 6.x releases may work but are untested.

## Install

Add via UPM (`package.json` or Git URL):

```json
"dev.janbures.locsuite.i2-migrator": "https://github.com/jan-bures/locsuite-i2-migrator.git?path=/Packages/dev.janbures.locsuite.i2-migrator"
```

The UI Toolkit Editor window (**Window > LocSuite > I2 Migrator**) and the headless batchmode CLI entry point are upcoming (planned for M3) and are not part of this package yet. This milestone provides the Editor-only package scaffold, the clean-room I2 data model, the Unity YAML and CSV/TSV parsers, and the Smart String parameter converter.

## Footprint

- All code lives under `Editor/` in an Editor-only assembly (`includePlatforms: ["Editor"]`). Zero runtime overhead, zero player-build cost.
- No `EditorApplication.update` polling; all work is event-driven or on-demand.

## License

MIT — see [LICENSE.md](LICENSE.md).
