# LocSuite I2 Migrator

Free, open-source (MIT) Unity 6 Editor tool for migrating **I2 Localization** projects to Unity's official Localization package (`com.unity.localization`).

Part of **LocSuite** by [Jan Bureš](https://janbures.dev).

## Why This Exists

I2 Localization has not received updates since September 2024, and its Google Sheets sync is broken. Migrating an existing Unity project to `com.unity.localization` manually is slow and error-prone: terms, language codes, parameter syntax, and hundreds of scene/prefab `Localize` components all have to be converted cleanly.

LocSuite I2 Migrator handles the migration without requiring a compile-time dependency on I2 Localization's scripts:

- Parses I2 `LanguageSource` assets (`I2Languages.asset` / prefabs) via Unity YAML, plus I2 CSV/TSV exports.
- Maps I2 languages to Unity `Locale` assets and creates `StringTableCollection` assets (single table or split by key prefix).
- Converts I2 `{[PARAM]}` parameters to Unity Smart Strings `{PARAM}` and flags I2-specific plural/gender/callback patterns for manual review.
- Scans scenes and prefabs for `I2.Loc.Localize` components (`TMP_Text`, legacy `Text`, `Image`, `SpriteRenderer`) and converts them to `LocalizeStringEvent` / `LocalizeSpriteEvent` with a dry-run diff preview first.
- Exposes a headless batchmode API and NUnit test suite verified on Unity 6 (`6000.3` and `6000.6`).

## Requirements

- Unity **6000.0** or later (verified on `6000.3.11f1` and `6000.6.8f1`)
- `com.unity.localization` **1.5.14** or later

## Status

In active development. See [`docs/architecture.md`](docs/architecture.md) for the technical design.

## License

MIT — see [`LICENSE`](LICENSE).
