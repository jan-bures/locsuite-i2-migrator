using System;
using System.Collections.Generic;
using System.Text;

namespace LocSuite.I2Migrator.Editor.Model
{
    /// <summary>
    /// Identifies where an I2 Localization source was read from.
    /// </summary>
    public enum I2SourceKind
    {
        Unknown = 0,
        YamlAsset = 1,
        YamlPrefab = 2,
        Csv = 3,
        Tsv = 4,
        YamlScene = 5
    }

    /// <summary>
    /// Mirrors the term type values I2 Localization stores per term.
    /// </summary>
    public enum I2TermType
    {
        Text = 0,
        Font = 1,
        Texture = 2,
        AudioClip = 3,
        GameObject = 4,
        Sprite = 5,
        Material = 6,
        Child = 7,
        Mesh = 8,
        TextMeshPFont = 9,
        Object = 10
    }

    /// <summary>
    /// A single language column of an I2 source.
    /// </summary>
    public sealed class I2LanguageEntry
    {
        /// <summary>Display name of the language, for example "Chinese (Simplified)".</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>I2 language code, for example "zh-CN".</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>
        /// True when a code was supplied explicitly by the source (YAML <c>Code</c> field or a
        /// bracketed CSV header). False for bare CSV headers such as <c>English</c> and for YAML
        /// languages without a <c>Code</c> field.
        /// </summary>
        public bool HasExplicitCode { get; set; } = true;

        /// <summary>
        /// Raw I2 language flags, one byte. YAML stores this as a decimal scalar; bit 0 marks a
        /// disabled language.
        /// </summary>
        public byte Flags { get; set; }

        /// <summary>True when I2 marks this language as disabled.</summary>
        public bool IsDisabled
        {
            get { return (Flags & 1) != 0; }
        }
    }

    /// <summary>
    /// A single I2 term with one translation slot per language column.
    /// </summary>
    public sealed class I2TermEntry
    {
        /// <summary>The I2 term key, for example "UI/Menu/Play".</summary>
        public string Term { get; set; } = string.Empty;

        /// <summary>The I2 term type.</summary>
        public I2TermType TermType { get; set; }

        /// <summary>
        /// True when the source supplied a valid term type. Implicit/missing/invalid values are
        /// reported as <see cref="I2TermType.Text"/> with this flag set to <c>false</c> so merges
        /// can prefer an explicit type from another source.
        /// </summary>
        public bool HasExplicitTermType { get; set; }

        /// <summary>Optional translator/developer description.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>Translations aligned with the owning source's language list.</summary>
        public List<string> Translations { get; set; } = new List<string>();

        /// <summary>
        /// Source path that supplied each translation slot, aligned with
        /// <see cref="Translations"/>. Empty when a slot came from no identifiable source.
        /// <see cref="MergeFrom"/> preserves the originating path when a merged value fills an
        /// empty slot, so reports can point at the source that actually owned the text.
        /// </summary>
        public List<string> TranslationSourcePaths { get; set; } = new List<string>();

        /// <summary>Touch/keyboard variant translations aligned with the language list.</summary>
        public List<string> TranslationsTouch { get; set; } = new List<string>();

        /// <summary>
        /// Per-language I2 flags, one byte per language column.
        /// </summary>
        /// <remarks>
        /// I2 serializes these values inconsistently. A YAML scalar such as <c>00010000</c> is
        /// read as a hex byte string (one byte per two hex digits), while a YAML sequence such as
        /// <c>- 0</c> / <c>- 1</c> is read as one decimal byte per item. CSV/TSV exports carry no
        /// flags, so the list is zero-filled to the language count there.
        /// </remarks>
        public List<byte> Flags { get; set; } = new List<byte>();

        /// <summary>Marker for the parser that produced this entry ("yaml", "csv", "tsv").</summary>
        public string SourceOrigin { get; set; } = string.Empty;

        /// <summary>
        /// Returns the translation for the given language index, or <c>null</c> when the
        /// index is negative or beyond the available translations. This method never throws
        /// so callers can safely probe uneven sources.
        /// </summary>
        public string GetTranslation(int languageIndex)
        {
            if (Translations == null || languageIndex < 0 || languageIndex >= Translations.Count)
            {
                return null;
            }

            return Translations[languageIndex];
        }
    }

    /// <summary>
    /// Normalized in-memory representation of one or more I2 Localization sources.
    /// </summary>
    public sealed class I2SourceModel
    {
        /// <summary>Source file name without extension, or "I2Source" for in-memory content.</summary>
        public string SourceName { get; set; } = string.Empty;

        /// <summary>Full path of the source file, or an empty string for in-memory content.</summary>
        public string SourcePath { get; set; } = string.Empty;

        /// <summary>
        /// Every source path that contributed to this model, in the exact order the caller loaded
        /// them. <see cref="SourcePath"/> stays the primary source; this list lets a multi-source
        /// load preserve the full provenance so plan reports echo the caller's order.
        /// </summary>
        public List<string> SourcePaths { get; set; } = new List<string>();

        /// <summary>Kind of source that produced this model.</summary>
        public I2SourceKind SourceKind { get; set; }

        /// <summary>
        /// Unity <c>fileID</c> of the source component inside its YAML file. Zero for
        /// CSV/TSV exports and for in-memory content without a document header.
        /// </summary>
        public long ComponentFileId { get; set; }

        /// <summary>Language columns in source order.</summary>
        public List<I2LanguageEntry> Languages { get; set; } = new List<I2LanguageEntry>();

        /// <summary>Terms in source order.</summary>
        public List<I2TermEntry> Terms { get; set; } = new List<I2TermEntry>();

        /// <summary>Deterministic, human-readable parser warnings.</summary>
        public List<string> ParseWarnings { get; set; } = new List<string>();

        /// <summary>
        /// Looks up a term by its exact key. Returns <c>false</c> and a <c>null</c> entry
        /// when the term is not present.
        /// </summary>
        public bool TryGetTerm(string termKey, out I2TermEntry entry)
        {
            if (termKey != null && Terms != null)
            {
                for (int i = 0; i < Terms.Count; i++)
                {
                    I2TermEntry candidate = Terms[i];
                    if (candidate != null && string.Equals(candidate.Term, termKey, StringComparison.Ordinal))
                    {
                        entry = candidate;
                        return true;
                    }
                }
            }

            entry = null;
            return false;
        }

        /// <summary>
        /// Merges another source into this one. Language columns are aligned by code first and
        /// by display name when a code is missing. Existing terms keep their values; incoming
        /// values only fill empty slots. Conflicts and duplicates are reported in
        /// <see cref="ParseWarnings"/> in a deterministic order.
        /// </summary>
        /// <remarks>
        /// A term only has labelled translation slots when its source declares language columns.
        /// When one side declares languages and the other does not, the unlabeled positional
        /// values of the side without languages are quarantined instead of being assigned to the
        /// first language that is added; the drop is reported as a parse warning.
        /// </remarks>
        public void MergeFrom(I2SourceModel other)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            if (ReferenceEquals(other, this))
            {
                return;
            }

            bool thisHasNoLanguages = Languages.Count == 0;

            if (thisHasNoLanguages && other.Languages.Count > 0)
            {
                QuarantinePositionalData(Terms);
            }
            else if (!thisHasNoLanguages && other.Languages.Count == 0)
            {
                WarnAboutPositionalData(other.Terms);
            }

            int[] columnMap = new int[other.Languages.Count];
            for (int i = 0; i < other.Languages.Count; i++)
            {
                I2LanguageEntry incoming = other.Languages[i];
                if (incoming == null)
                {
                    columnMap[i] = -1;
                    continue;
                }

                int targetIndex = FindLanguageIndex(incoming);
                if (targetIndex < 0)
                {
                    Languages.Add(new I2LanguageEntry
                    {
                        Name = incoming.Name ?? string.Empty,
                        Code = incoming.Code ?? string.Empty,
                        Flags = incoming.Flags,
                        HasExplicitCode = incoming.HasExplicitCode
                    });
                    targetIndex = Languages.Count - 1;
                }
                else
                {
                    I2LanguageEntry existing = Languages[targetIndex];
                    if (string.IsNullOrEmpty(existing.Code) && !string.IsNullOrEmpty(incoming.Code))
                    {
                        existing.Code = incoming.Code;
                        existing.HasExplicitCode = true;
                    }

                    if (string.IsNullOrEmpty(existing.Name) && !string.IsNullOrEmpty(incoming.Name))
                    {
                        existing.Name = incoming.Name;
                    }

                    if (existing.Flags != incoming.Flags && existing.Flags != 0 && incoming.Flags != 0)
                    {
                        ParseWarnings.Add(
                            "Language '" + DescribeLanguage(incoming) +
                            "' has conflicting flags between sources; the first value was kept.");
                    }
                    else if (existing.Flags == 0 && incoming.Flags != 0)
                    {
                        existing.Flags = incoming.Flags;
                    }
                }

                columnMap[i] = targetIndex;
            }

            for (int i = 0; i < Terms.Count; i++)
            {
                AlignTerm(Terms[i]);
            }

            for (int i = 0; i < other.Terms.Count; i++)
            {
                I2TermEntry incomingTerm = other.Terms[i];
                if (incomingTerm == null)
                {
                    continue;
                }

                I2TermEntry existingTerm;
                if (TryGetTerm(incomingTerm.Term, out existingTerm))
                {
                    MergeTerm(existingTerm, incomingTerm, columnMap);
                }
                else
                {
                    Terms.Add(CreateTerm(incomingTerm, columnMap));
                }
            }

            for (int i = 0; i < other.ParseWarnings.Count; i++)
            {
                ParseWarnings.Add(other.ParseWarnings[i]);
            }
        }

        private void QuarantinePositionalData(List<I2TermEntry> terms)
        {
            if (terms == null)
            {
                return;
            }

            for (int i = 0; i < terms.Count; i++)
            {
                I2TermEntry term = terms[i];
                if (term == null)
                {
                    continue;
                }

                string dropped = DescribePositionalData(term);
                if (dropped == null)
                {
                    continue;
                }

                term.Translations = new List<string>();
                term.TranslationSourcePaths = new List<string>();
                term.TranslationsTouch = new List<string>();
                term.Flags = new List<byte>();
                ParseWarnings.Add(
                    "Term '" + (term.Term ?? string.Empty) + "' has positional " + dropped +
                    " but the source declares no language columns; the values were dropped " +
                    "instead of being assigned to the first merged language.");
            }
        }

        private void WarnAboutPositionalData(List<I2TermEntry> terms)
        {
            if (terms == null)
            {
                return;
            }

            for (int i = 0; i < terms.Count; i++)
            {
                I2TermEntry term = terms[i];
                if (term == null)
                {
                    continue;
                }

                string dropped = DescribePositionalData(term);
                if (dropped == null)
                {
                    continue;
                }

                ParseWarnings.Add(
                    "Term '" + (term.Term ?? string.Empty) + "' has positional " + dropped +
                    " but its source declares no language columns; the values were dropped " +
                    "instead of being assigned to the first existing language.");
            }
        }

        private static string DescribePositionalData(I2TermEntry term)
        {
            List<string> parts = new List<string>();
            if (HasAnyText(term.Translations))
            {
                parts.Add("translations");
            }

            if (HasAnyText(term.TranslationsTouch))
            {
                parts.Add("touch translations");
            }

            if (term.Flags != null && term.Flags.Count > 0)
            {
                parts.Add("flags");
            }

            if (parts.Count == 0)
            {
                return null;
            }

            if (parts.Count == 1)
            {
                return parts[0];
            }

            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(i == parts.Count - 1 ? " and " : ", ");
                }

                builder.Append(parts[i]);
            }

            return builder.ToString();
        }

        private static bool HasAnyText(List<string> values)
        {
            if (values == null)
            {
                return false;
            }

            for (int i = 0; i < values.Count; i++)
            {
                if (!string.IsNullOrEmpty(values[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private int FindLanguageIndex(I2LanguageEntry incoming)
        {
            for (int i = 0; i < Languages.Count; i++)
            {
                I2LanguageEntry existing = Languages[i];
                if (existing == null)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(existing.Code) &&
                    !string.IsNullOrEmpty(incoming.Code) &&
                    string.Equals(existing.Code, incoming.Code, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            for (int i = 0; i < Languages.Count; i++)
            {
                I2LanguageEntry existing = Languages[i];
                if (existing == null)
                {
                    continue;
                }

                bool codeMissing = string.IsNullOrEmpty(existing.Code) || string.IsNullOrEmpty(incoming.Code);
                if (codeMissing &&
                    !string.IsNullOrEmpty(existing.Name) &&
                    !string.IsNullOrEmpty(incoming.Name) &&
                    string.Equals(existing.Name, incoming.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }

        private I2TermEntry CreateTerm(I2TermEntry incoming, int[] columnMap)
        {
            I2TermEntry term = new I2TermEntry
            {
                Term = incoming.Term ?? string.Empty,
                TermType = incoming.TermType,
                HasExplicitTermType = incoming.HasExplicitTermType,
                Description = incoming.Description ?? string.Empty,
                SourceOrigin = incoming.SourceOrigin ?? string.Empty
            };

            if (columnMap.Length == 0 && Languages.Count == 0)
            {
                if (incoming.Translations != null)
                {
                    term.Translations.AddRange(incoming.Translations);
                }

                if (incoming.TranslationSourcePaths != null)
                {
                    term.TranslationSourcePaths.AddRange(incoming.TranslationSourcePaths);
                }

                while (term.TranslationSourcePaths.Count < term.Translations.Count)
                {
                    term.TranslationSourcePaths.Add(string.Empty);
                }

                if (incoming.TranslationsTouch != null)
                {
                    term.TranslationsTouch.AddRange(incoming.TranslationsTouch);
                }

                if (incoming.Flags != null)
                {
                    term.Flags.AddRange(incoming.Flags);
                }

                return term;
            }

            for (int target = 0; target < Languages.Count; target++)
            {
                term.Translations.Add(string.Empty);
                term.TranslationSourcePaths.Add(string.Empty);
                term.TranslationsTouch.Add(string.Empty);
                term.Flags.Add(0);
            }

            for (int i = 0; i < columnMap.Length; i++)
            {
                int target = columnMap[i];
                if (target < 0)
                {
                    continue;
                }

                string translation = GetAt(incoming.Translations, i);
                string sourcePath = GetAt(incoming.TranslationSourcePaths, i);
                if (string.IsNullOrEmpty(term.Translations[target]))
                {
                    term.Translations[target] = translation;
                    if (!string.IsNullOrEmpty(translation))
                    {
                        term.TranslationSourcePaths[target] = sourcePath;
                    }
                }
                else if (!string.IsNullOrEmpty(translation) &&
                         !string.Equals(term.Translations[target], translation, StringComparison.Ordinal))
                {
                    ParseWarnings.Add(
                        "Term '" + term.Term + "' has conflicting translations for language '" +
                        DescribeLanguage(Languages[target]) + "' between sources; the first value was kept.");
                }

                string touch = GetAt(incoming.TranslationsTouch, i);
                if (string.IsNullOrEmpty(term.TranslationsTouch[target]))
                {
                    term.TranslationsTouch[target] = touch;
                }
                else if (!string.IsNullOrEmpty(touch) &&
                         !string.Equals(term.TranslationsTouch[target], touch, StringComparison.Ordinal))
                {
                    ParseWarnings.Add(
                        "Term '" + term.Term + "' has conflicting touch translations for language '" +
                        DescribeLanguage(Languages[target]) + "' between sources; the first value was kept.");
                }

                if (incoming.Flags != null && i < incoming.Flags.Count)
                {
                    byte incomingFlag = incoming.Flags[i];
                    byte currentFlag = term.Flags[target];
                    if (currentFlag == 0 && incomingFlag != 0)
                    {
                        term.Flags[target] = incomingFlag;
                    }
                    else if (currentFlag != 0 && incomingFlag != 0 && currentFlag != incomingFlag)
                    {
                        ParseWarnings.Add(
                            "Term '" + term.Term + "' has conflicting flags for language '" +
                            DescribeLanguage(Languages[target]) + "' between sources; the first value was kept.");
                    }
                }
            }

            return term;
        }

        private void MergeTerm(I2TermEntry existing, I2TermEntry incoming, int[] columnMap)
        {
            AlignTerm(existing);

            for (int i = 0; i < columnMap.Length; i++)
            {
                int target = columnMap[i];
                if (target < 0)
                {
                    continue;
                }

                string incomingTranslation = GetAt(incoming.Translations, i);
                string currentTranslation = existing.Translations[target];
                if (string.IsNullOrEmpty(currentTranslation))
                {
                    existing.Translations[target] = incomingTranslation;
                    if (!string.IsNullOrEmpty(incomingTranslation))
                    {
                        existing.TranslationSourcePaths[target] = GetAt(incoming.TranslationSourcePaths, i);
                    }
                }
                else if (!string.IsNullOrEmpty(incomingTranslation) &&
                         !string.Equals(currentTranslation, incomingTranslation, StringComparison.Ordinal))
                {
                    ParseWarnings.Add(
                        "Term '" + existing.Term + "' has conflicting translations for language '" +
                        DescribeLanguage(Languages[target]) + "' between sources; the first value was kept.");
                }

                string incomingTouch = GetAt(incoming.TranslationsTouch, i);
                string currentTouch = existing.TranslationsTouch[target];
                if (string.IsNullOrEmpty(currentTouch))
                {
                    existing.TranslationsTouch[target] = incomingTouch;
                }
                else if (!string.IsNullOrEmpty(incomingTouch) &&
                         !string.Equals(currentTouch, incomingTouch, StringComparison.Ordinal))
                {
                    ParseWarnings.Add(
                        "Term '" + existing.Term + "' has conflicting touch translations for language '" +
                        DescribeLanguage(Languages[target]) + "' between sources; the first value was kept.");
                }

                if (incoming.Flags != null && i < incoming.Flags.Count)
                {
                    byte incomingFlag = incoming.Flags[i];
                    byte currentFlag = existing.Flags[target];
                    if (currentFlag == 0 && incomingFlag != 0)
                    {
                        existing.Flags[target] = incomingFlag;
                    }
                    else if (currentFlag != 0 && incomingFlag != 0 && currentFlag != incomingFlag)
                    {
                        ParseWarnings.Add(
                            "Term '" + existing.Term + "' has conflicting flags for language '" +
                            DescribeLanguage(Languages[target]) + "' between sources; the first value was kept.");
                    }
                }
            }

            if (!existing.HasExplicitTermType && incoming.HasExplicitTermType)
            {
                existing.TermType = incoming.TermType;
                existing.HasExplicitTermType = true;
            }
            else if (existing.HasExplicitTermType &&
                     incoming.HasExplicitTermType &&
                     existing.TermType != incoming.TermType)
            {
                ParseWarnings.Add(
                    "Term '" + existing.Term + "' has conflicting term types between sources; the first value was kept.");
            }

            if (string.IsNullOrEmpty(existing.Description) && !string.IsNullOrEmpty(incoming.Description))
            {
                existing.Description = incoming.Description;
            }

            if (string.IsNullOrEmpty(existing.SourceOrigin) && !string.IsNullOrEmpty(incoming.SourceOrigin))
            {
                existing.SourceOrigin = incoming.SourceOrigin;
            }
        }

        private void AlignTerm(I2TermEntry term)
        {
            if (term == null)
            {
                return;
            }

            if (term.Translations == null)
            {
                term.Translations = new List<string>();
            }

            if (term.TranslationsTouch == null)
            {
                term.TranslationsTouch = new List<string>();
            }

            if (term.TranslationSourcePaths == null)
            {
                term.TranslationSourcePaths = new List<string>();
            }

            if (term.Flags == null)
            {
                term.Flags = new List<byte>();
            }

            while (term.Translations.Count < Languages.Count)
            {
                term.Translations.Add(string.Empty);
            }

            while (term.TranslationSourcePaths.Count < term.Translations.Count)
            {
                term.TranslationSourcePaths.Add(string.Empty);
            }

            while (term.TranslationsTouch.Count < Languages.Count)
            {
                term.TranslationsTouch.Add(string.Empty);
            }

            while (term.Flags.Count < Languages.Count)
            {
                term.Flags.Add(0);
            }
        }

        private static string GetAt(List<string> values, int index)
        {
            if (values == null || index < 0 || index >= values.Count)
            {
                return string.Empty;
            }

            return values[index] ?? string.Empty;
        }

        private static string DescribeLanguage(I2LanguageEntry language)
        {
            if (language == null)
            {
                return "unknown";
            }

            if (!string.IsNullOrEmpty(language.Code))
            {
                return language.Code;
            }

            if (!string.IsNullOrEmpty(language.Name))
            {
                return language.Name;
            }

            return "unknown";
        }
    }
}
