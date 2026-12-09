using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using LocSuite.I2Migrator.Editor.Model;

namespace LocSuite.I2Migrator.Editor.Parsing
{
    /// <summary>
    /// Clean-room parser for the subset of Unity YAML that I2 Localization writes for
    /// <c>LanguageSourceAsset</c> (.asset), <c>LanguageSource</c> prefab (.prefab) and scene
    /// (.unity) files. The parser never references I2 assemblies; it only reads serialized text.
    /// </summary>
    public static class I2YamlSourceParser
    {
        private const string SourceOriginValue = "yaml";

        /// <summary>
        /// Parses Unity YAML content that contains exactly one <c>mSource</c> block with
        /// <c>mLanguages</c> and <c>mTerms</c>. Throws <see cref="FormatException"/> when no such
        /// block exists or when the file contains more than one source component.
        /// </summary>
        public static I2SourceModel Parse(
            string yamlContent,
            string sourcePath = null,
            I2SourceKind kindHint = I2SourceKind.Unknown)
        {
            List<I2SourceModel> models = ParseAll(yamlContent, sourcePath, kindHint);
            if (models.Count == 0)
            {
                throw new FormatException(
                    "No I2 Localization source block was found. Expected a MonoBehaviour document with an " +
                    "'mSource' mapping that contains 'mLanguages' and 'mTerms' sequences.");
            }

            if (models.Count > 1)
            {
                throw new FormatException(
                    "Multiple I2 Localization 'mSource' components (" + models.Count +
                    ") were found in '" + (sourcePath ?? "the provided YAML") +
                    "'. Callers should use ParseAll to process every source component separately.");
            }

            return models[0];
        }

        /// <summary>
        /// Parses every valid <c>mSource</c> component in <paramref name="yamlContent"/> in
        /// document order. Only a top-level <c>MonoBehaviour</c> document's direct <c>mSource</c>
        /// mapping is considered, and only when both <c>mLanguages</c> and <c>mTerms</c> are YAML
        /// sequences. When more than one source is present, <see cref="I2SourceModel.SourceName"/>
        /// is disambiguated as <c>&lt;name&gt;#&lt;fileId&gt;</c>.
        /// </summary>
        public static List<I2SourceModel> ParseAll(
            string yamlContent,
            string sourcePath = null,
            I2SourceKind kindHint = I2SourceKind.Unknown)
        {
            if (yamlContent == null)
            {
                throw new ArgumentNullException(nameof(yamlContent));
            }

            I2SourceKind kind = kindHint;
            if (kind == I2SourceKind.Unknown)
            {
                kind = DetectKind(sourcePath);
            }

            string baseName = DeriveSourceName(sourcePath);
            List<YamlDocument> documents = YamlDocumentReader.ReadDocuments(yamlContent);

            List<YamlDocument> sources = new List<YamlDocument>();
            List<YamlNode> sourceNodes = new List<YamlNode>();
            for (int i = 0; i < documents.Count; i++)
            {
                YamlNode sourceNode = FindDirectSourceNode(documents[i].Root);
                if (sourceNode == null || !IsValidSourceMapping(sourceNode))
                {
                    continue;
                }

                sources.Add(documents[i]);
                sourceNodes.Add(sourceNode);
            }

            List<I2SourceModel> models = new List<I2SourceModel>();
            for (int i = 0; i < sourceNodes.Count; i++)
            {
                I2SourceModel model = new I2SourceModel
                {
                    SourceName = sourceNodes.Count > 1
                        ? baseName + "#" + sources[i].FileId.ToString(CultureInfo.InvariantCulture)
                        : baseName,
                    SourcePath = sourcePath ?? string.Empty,
                    SourceKind = kind,
                    ComponentFileId = sources[i].FileId
                };

                int[] sourceToTargetIndex = ParseLanguages(sourceNodes[i], model);
                ParseTerms(sourceNodes[i], model, sourceToTargetIndex);
                models.Add(model);
            }

            return models;
        }

        /// <summary>
        /// Reads and parses a Unity YAML source file. The source kind is derived from the
        /// file extension (.prefab maps to <see cref="I2SourceKind.YamlPrefab"/>, .unity maps to
        /// <see cref="I2SourceKind.YamlScene"/>).
        /// </summary>
        public static I2SourceModel ParseFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("A source file path is required.", nameof(filePath));
            }

            string content = File.ReadAllText(filePath);
            return Parse(content, filePath, DetectKind(filePath));
        }

        /// <summary>Reads and parses every valid <c>mSource</c> in a Unity YAML file.</summary>
        public static List<I2SourceModel> ParseAllFromFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("A source file path is required.", nameof(filePath));
            }

            string content = File.ReadAllText(filePath);
            return ParseAll(content, filePath, DetectKind(filePath));
        }

        private static I2SourceKind DetectKind(string sourcePath)
        {
            if (!string.IsNullOrEmpty(sourcePath) &&
                sourcePath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                return I2SourceKind.YamlPrefab;
            }

            if (!string.IsNullOrEmpty(sourcePath) &&
                sourcePath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
            {
                return I2SourceKind.YamlScene;
            }

            return I2SourceKind.YamlAsset;
        }

        private static string DeriveSourceName(string sourcePath)
        {
            if (string.IsNullOrEmpty(sourcePath))
            {
                return "I2Source";
            }

            string name = Path.GetFileNameWithoutExtension(sourcePath);
            return string.IsNullOrEmpty(name) ? "I2Source" : name;
        }

        private static YamlNode FindDirectSourceNode(YamlNode documentRoot)
        {
            if (documentRoot == null || !documentRoot.IsMapping)
            {
                return null;
            }

            YamlNode behaviour = documentRoot.Get("MonoBehaviour");
            if (behaviour == null || !behaviour.IsMapping)
            {
                return null;
            }

            YamlNode source = behaviour.Get("mSource");
            return source != null && source.IsMapping ? source : null;
        }

        private static bool IsValidSourceMapping(YamlNode source)
        {
            YamlNode languages = source.Get("mLanguages");
            YamlNode terms = source.Get("mTerms");
            return languages != null && languages.IsSequence &&
                   terms != null && terms.IsSequence;
        }

        /// <summary>
        /// Reads the language columns and returns one slot per raw <c>mLanguages</c> entry that
        /// maps it to the parsed column index, or -1 when the row was dropped.
        /// </summary>
        private static int[] ParseLanguages(YamlNode source, I2SourceModel model)
        {
            YamlNode languagesNode = source.Get("mLanguages");
            if (languagesNode == null)
            {
                return new int[0];
            }

            if (!languagesNode.IsSequence)
            {
                model.ParseWarnings.Add("'mLanguages' is not a sequence; no languages were parsed.");
                return new int[0];
            }

            List<int> sourceToTargetIndex = new List<int>(languagesNode.Sequence.Count);
            Dictionary<string, int> indexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < languagesNode.Sequence.Count; i++)
            {
                YamlNode item = languagesNode.Sequence[i];
                if (item == null || !item.IsMapping)
                {
                    model.ParseWarnings.Add(
                        "Language entry " + i + " is not a mapping and was skipped; " +
                        "its term values were dropped.");
                    sourceToTargetIndex.Add(-1);
                    continue;
                }

                string name = (item.GetScalar("Name") ?? string.Empty).Trim();
                string code = (item.GetScalar("Code") ?? string.Empty).Trim();
                if (name.Length == 0 && code.Length == 0)
                {
                    model.ParseWarnings.Add(
                        "Language entry " + i + " has neither a name nor a code and was skipped; " +
                        "its term values were dropped.");
                    sourceToTargetIndex.Add(-1);
                    continue;
                }

                bool hasExplicitCode = code.Length > 0;
                byte flags = ParseLanguageFlags(item.GetScalar("Flags"), name.Length > 0 ? name : code, model);
                if (code.Length == 0)
                {
                    code = name;
                    model.ParseWarnings.Add(
                        "Language '" + name + "' has no code; the language name was used as the code.");
                }

                if (name.Length == 0)
                {
                    name = code;
                }

                string key = (hasExplicitCode ? "code:" : "name:") + (hasExplicitCode ? code : name);
                int existingIndex;
                if (indexByKey.TryGetValue(key, out existingIndex))
                {
                    model.ParseWarnings.Add(
                        "Language entry " + i + " repeats the code '" + code +
                        "' of an earlier language and was mapped to the same column.");
                    I2LanguageEntry existing = model.Languages[existingIndex];
                    if (existing.Flags != flags && existing.Flags != 0 && flags != 0)
                    {
                        model.ParseWarnings.Add(
                            "Language '" + (existing.Name.Length > 0 ? existing.Name : existing.Code) +
                            "' has conflicting flags (" + existing.Flags + " vs " + flags +
                            ") across duplicate rows; the first value was kept.");
                    }
                    else if (existing.Flags == 0 && flags != 0)
                    {
                        existing.Flags = flags;
                    }

                    sourceToTargetIndex.Add(existingIndex);
                    continue;
                }

                model.Languages.Add(new I2LanguageEntry
                {
                    Name = name,
                    Code = code,
                    Flags = flags,
                    HasExplicitCode = hasExplicitCode
                });
                indexByKey[key] = model.Languages.Count - 1;
                sourceToTargetIndex.Add(model.Languages.Count - 1);
            }

            return sourceToTargetIndex.ToArray();
        }

        private static byte ParseLanguageFlags(string rawValue, string languageIdentifier, I2SourceModel model)
        {
            if (string.IsNullOrEmpty(rawValue))
            {
                return 0;
            }

            byte value;
            if (byte.TryParse(rawValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }

            model.ParseWarnings.Add(
                "Language '" + languageIdentifier + "' has an invalid Flags value '" + rawValue +
                "'; the flags defaulted to 0.");
            return 0;
        }

        private static void ParseTerms(YamlNode source, I2SourceModel model, int[] sourceToTargetIndex)
        {
            YamlNode termsNode = source.Get("mTerms");
            if (termsNode == null)
            {
                return;
            }

            if (!termsNode.IsSequence)
            {
                model.ParseWarnings.Add("'mTerms' is not a sequence; no terms were parsed.");
                return;
            }

            Dictionary<string, int> termIndexByKey = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < termsNode.Sequence.Count; i++)
            {
                YamlNode item = termsNode.Sequence[i];
                if (item == null || !item.IsMapping)
                {
                    model.ParseWarnings.Add("Term entry " + i + " is not a mapping and was skipped.");
                    continue;
                }

                string termKey = item.GetScalar("Term") ?? string.Empty;
                if (termKey.Length == 0)
                {
                    model.ParseWarnings.Add("Term entry " + i + " has an empty key and was skipped.");
                    continue;
                }

                bool hasExplicitTermType;
                I2TermType termType = ParseTermType(
                    item.GetScalar("TermType"),
                    termKey,
                    model,
                    out hasExplicitTermType);

                I2TermEntry entry = new I2TermEntry
                {
                    Term = termKey,
                    TermType = termType,
                    HasExplicitTermType = hasExplicitTermType,
                    Description = item.GetScalar("Description") ?? string.Empty,
                    Translations = ProjectTextValues(
                        ReadStringList(item.Get("Languages")),
                        sourceToTargetIndex,
                        model,
                        termKey,
                        "translations",
                        true),
                    TranslationsTouch = ProjectTextValues(
                        ReadStringList(item.Get("Languages_Touch")),
                        sourceToTargetIndex,
                        model,
                        termKey,
                        "touch translations",
                        false),
                    Flags = ProjectFlagValues(
                        ParseTermFlags(item.Get("Flags"), termKey, model),
                        sourceToTargetIndex,
                        model,
                        termKey),
                    SourceOrigin = SourceOriginValue
                };

                int existingIndex;
                if (termIndexByKey.TryGetValue(termKey, out existingIndex))
                {
                    model.ParseWarnings.Add(
                        "Duplicate term '" + termKey + "' at entry " + i +
                        " was merged into the first occurrence.");
                    MergeDuplicateTerm(model.Terms[existingIndex], entry, model);
                }
                else
                {
                    termIndexByKey[termKey] = model.Terms.Count;
                    model.Terms.Add(entry);
                }
            }
        }

        private static List<string> ProjectTextValues(
            List<string> rawValues,
            int[] sourceToTargetIndex,
            I2SourceModel model,
            string termKey,
            string label,
            bool padWhenEmpty)
        {
            List<string> projected = new List<string>();
            if (model.Languages.Count == 0)
            {
                if (rawValues != null)
                {
                    projected.AddRange(rawValues);
                }

                return projected;
            }

            if (rawValues == null || (rawValues.Count == 0 && !padWhenEmpty))
            {
                return projected;
            }

            for (int i = 0; i < model.Languages.Count; i++)
            {
                projected.Add(string.Empty);
            }

            bool warnedAboutExtra = false;
            for (int i = 0; i < rawValues.Count; i++)
            {
                int target = i < sourceToTargetIndex.Length ? sourceToTargetIndex[i] : -1;
                if (target < 0)
                {
                    if (i >= sourceToTargetIndex.Length && !warnedAboutExtra)
                    {
                        warnedAboutExtra = true;
                        model.ParseWarnings.Add(
                            "Term '" + termKey + "' has " + rawValues.Count + " " + label +
                            " but only " + model.Languages.Count +
                            " language columns; the extra values were dropped.");
                    }

                    continue;
                }

                string value = rawValues[i] ?? string.Empty;
                string current = projected[target];
                if (string.IsNullOrEmpty(current))
                {
                    projected[target] = value;
                }
                else if (!string.IsNullOrEmpty(value) && !string.Equals(current, value, StringComparison.Ordinal))
                {
                    model.ParseWarnings.Add(
                        "Term '" + termKey + "' has conflicting " + label + " for language '" +
                        DescribeLanguage(model.Languages[target]) + "'; the first value was kept.");
                }
            }

            return projected;
        }

        private static List<byte> ProjectFlagValues(
            List<byte> rawValues,
            int[] sourceToTargetIndex,
            I2SourceModel model,
            string termKey)
        {
            List<byte> projected = new List<byte>();
            if (model.Languages.Count == 0)
            {
                if (rawValues != null)
                {
                    projected.AddRange(rawValues);
                }

                return projected;
            }

            for (int i = 0; i < model.Languages.Count; i++)
            {
                projected.Add(0);
            }

            if (rawValues == null)
            {
                return projected;
            }

            bool warnedAboutExtra = false;
            for (int i = 0; i < rawValues.Count; i++)
            {
                int target = i < sourceToTargetIndex.Length ? sourceToTargetIndex[i] : -1;
                if (target < 0)
                {
                    if (i >= sourceToTargetIndex.Length && !warnedAboutExtra)
                    {
                        warnedAboutExtra = true;
                        model.ParseWarnings.Add(
                            "Term '" + termKey + "' has more flags than language columns; " +
                            "the extra flags were dropped.");
                    }

                    continue;
                }

                byte value = rawValues[i];
                byte current = projected[target];
                if (current == 0 && value != 0)
                {
                    projected[target] = value;
                }
                else if (current != 0 && value != 0 && current != value)
                {
                    model.ParseWarnings.Add(
                        "Term '" + termKey + "' has conflicting flags for language '" +
                        DescribeLanguage(model.Languages[target]) + "'; the first value was kept.");
                }
            }

            return projected;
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

        /// <summary>
        /// Parses an I2 <c>TermType</c>. Numeric values must map to a defined
        /// <see cref="I2TermType"/>; textual values must be a single exact enum name. Values such
        /// as <c>Font,Texture</c> are rejected instead of being interpreted as an enum flag
        /// combination (which would silently resolve to <see cref="I2TermType.AudioClip"/>).
        /// </summary>
        private static I2TermType ParseTermType(
            string rawValue,
            string termKey,
            I2SourceModel model,
            out bool isExplicit)
        {
            isExplicit = false;
            if (string.IsNullOrEmpty(rawValue))
            {
                return I2TermType.Text;
            }

            string trimmed = rawValue.Trim();
            if (trimmed.Length == 0)
            {
                return I2TermType.Text;
            }

            int numeric;
            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out numeric))
            {
                if (numeric >= 0 && Enum.IsDefined(typeof(I2TermType), numeric))
                {
                    isExplicit = true;
                    return (I2TermType)numeric;
                }

                model.ParseWarnings.Add(
                    "Term '" + termKey + "' has an unknown TermType value '" + trimmed +
                    "'; the type defaulted to Text.");
                return I2TermType.Text;
            }

            if (trimmed.IndexOf(',') >= 0 || ContainsWhitespace(trimmed))
            {
                model.ParseWarnings.Add(
                    "Term '" + termKey + "' has an unsupported TermType value '" + trimmed +
                    "'; only a single I2 term type name is accepted and the type defaulted to Text.");
                return I2TermType.Text;
            }

            string[] names = Enum.GetNames(typeof(I2TermType));
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    isExplicit = true;
                    return (I2TermType)Enum.Parse(typeof(I2TermType), names[i]);
                }
            }

            model.ParseWarnings.Add(
                "Term '" + termKey + "' has an unrecognized TermType value '" + trimmed +
                "'; the type defaulted to Text.");
            return I2TermType.Text;
        }

        private static bool ContainsWhitespace(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                if (char.IsWhiteSpace(value[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static List<string> ReadStringList(YamlNode node)
        {
            List<string> values = new List<string>();
            if (node == null)
            {
                return values;
            }

            if (node.IsSequence)
            {
                for (int i = 0; i < node.Sequence.Count; i++)
                {
                    YamlNode item = node.Sequence[i];
                    values.Add(item != null && item.IsScalar ? item.ScalarValue ?? string.Empty : string.Empty);
                }

                return values;
            }

            if (node.IsScalar && !string.IsNullOrEmpty(node.ScalarValue))
            {
                values.Add(node.ScalarValue);
            }

            return values;
        }

        private static List<byte> ParseTermFlags(YamlNode node, string termKey, I2SourceModel model)
        {
            List<byte> flags = new List<byte>();
            if (node == null)
            {
                return flags;
            }

            if (node.IsSequence)
            {
                for (int i = 0; i < node.Sequence.Count; i++)
                {
                    YamlNode item = node.Sequence[i];
                    string text = item != null && item.IsScalar ? item.ScalarValue : null;
                    byte value;
                    if (!string.IsNullOrEmpty(text) &&
                        byte.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                    {
                        flags.Add(value);
                    }
                    else
                    {
                        model.ParseWarnings.Add(
                            "Term '" + termKey + "' has an invalid Flags entry; the entry defaulted to 0.");
                        flags.Add(0);
                    }
                }

                return flags;
            }

            if (!node.IsScalar)
            {
                return flags;
            }

            string raw = node.ScalarValue ?? string.Empty;
            if (raw.Length == 0)
            {
                return flags;
            }

            string hex = raw.Trim();
            if (hex.Length % 2 == 0 && IsHexString(hex))
            {
                for (int i = 0; i < hex.Length; i += 2)
                {
                    flags.Add(byte.Parse(hex.Substring(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                }

                return flags;
            }

            byte single;
            if (byte.TryParse(hex, NumberStyles.Integer, CultureInfo.InvariantCulture, out single))
            {
                flags.Add(single);
                return flags;
            }

            model.ParseWarnings.Add(
                "Term '" + termKey + "' has an invalid Flags value '" + hex + "'; the flags were skipped.");
            return flags;
        }

        private static bool IsHexString(string text)
        {
            if (text.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!isHex)
                {
                    return false;
                }
            }

            return true;
        }

        private static void MergeDuplicateTerm(I2TermEntry existing, I2TermEntry incoming, I2SourceModel model)
        {
            if (!existing.HasExplicitTermType && incoming.HasExplicitTermType)
            {
                existing.TermType = incoming.TermType;
                existing.HasExplicitTermType = true;
            }
            else if (existing.HasExplicitTermType &&
                     incoming.HasExplicitTermType &&
                     existing.TermType != incoming.TermType)
            {
                model.ParseWarnings.Add(
                    "Duplicate term '" + existing.Term +
                    "' has conflicting term types; the first value was kept.");
            }

            if (string.IsNullOrEmpty(existing.Description) && !string.IsNullOrEmpty(incoming.Description))
            {
                existing.Description = incoming.Description;
            }

            MergeTranslationLists(
                existing.Term,
                "translations",
                existing.Translations,
                incoming.Translations,
                model);

            MergeTranslationLists(
                existing.Term,
                "touch translations",
                existing.TranslationsTouch,
                incoming.TranslationsTouch,
                model);

            for (int i = 0; i < incoming.Flags.Count; i++)
            {
                if (i >= existing.Flags.Count)
                {
                    existing.Flags.Add(incoming.Flags[i]);
                }
                else if (existing.Flags[i] == 0 && incoming.Flags[i] != 0)
                {
                    existing.Flags[i] = incoming.Flags[i];
                }
                else if (existing.Flags[i] != 0 &&
                         incoming.Flags[i] != 0 &&
                         existing.Flags[i] != incoming.Flags[i])
                {
                    model.ParseWarnings.Add(
                        "Duplicate term '" + existing.Term + "' has conflicting flags for language index " +
                        i + "; the first value was kept.");
                }
            }
        }

        private static void MergeTranslationLists(
            string termKey,
            string label,
            List<string> existing,
            List<string> incoming,
            I2SourceModel model)
        {
            for (int i = 0; i < incoming.Count; i++)
            {
                if (i >= existing.Count)
                {
                    existing.Add(incoming[i]);
                    continue;
                }

                string current = existing[i];
                string next = incoming[i];
                if (string.IsNullOrEmpty(current))
                {
                    existing[i] = next;
                }
                else if (!string.IsNullOrEmpty(next) && !string.Equals(current, next, StringComparison.Ordinal))
                {
                    model.ParseWarnings.Add(
                        "Duplicate term '" + termKey + "' has conflicting " + label +
                        " for language index " + i + "; the first value was kept.");
                }
            }
        }

        private enum YamlNodeKind
        {
            Scalar = 0,
            Mapping = 1,
            Sequence = 2
        }

        private sealed class YamlNode
        {
            private YamlNode(YamlNodeKind kind)
            {
                Kind = kind;
            }

            public YamlNodeKind Kind { get; private set; }

            public string ScalarValue { get; private set; }

            public List<KeyValuePair<string, YamlNode>> Map { get; private set; }

            public List<YamlNode> Sequence { get; private set; }

            public bool IsScalar
            {
                get { return Kind == YamlNodeKind.Scalar; }
            }

            public bool IsMapping
            {
                get { return Kind == YamlNodeKind.Mapping; }
            }

            public bool IsSequence
            {
                get { return Kind == YamlNodeKind.Sequence; }
            }

            public static YamlNode NewScalar(string value)
            {
                YamlNode node = new YamlNode(YamlNodeKind.Scalar);
                node.ScalarValue = value ?? string.Empty;
                return node;
            }

            public static YamlNode NewMapping()
            {
                YamlNode node = new YamlNode(YamlNodeKind.Mapping);
                node.Map = new List<KeyValuePair<string, YamlNode>>();
                return node;
            }

            public static YamlNode NewSequence()
            {
                YamlNode node = new YamlNode(YamlNodeKind.Sequence);
                node.Sequence = new List<YamlNode>();
                return node;
            }

            public bool HasKey(string key)
            {
                return Get(key) != null;
            }

            public YamlNode Get(string key)
            {
                if (!IsMapping || key == null)
                {
                    return null;
                }

                for (int i = 0; i < Map.Count; i++)
                {
                    if (string.Equals(Map[i].Key, key, StringComparison.Ordinal))
                    {
                        return Map[i].Value;
                    }
                }

                return null;
            }

            public string GetScalar(string key)
            {
                YamlNode value = Get(key);
                if (value == null || !value.IsScalar)
                {
                    return null;
                }

                return value.ScalarValue;
            }
        }

        private struct YamlLine
        {
            public int Indent;
            public string Text;
            public string RawText;
            public bool IsBlank;
            public bool IsComment;
            public int LineNumber;
        }

        private struct BlockScalarLine
        {
            public string Text;
            public bool IsBlank;
            public bool IsMoreIndented;
        }

        private sealed class YamlDocument
        {
            public long FileId;
            public YamlNode Root;
        }

        private sealed class YamlDocumentReader
        {
            private readonly List<YamlLine> _lines;
            private int _position;
            private int _scalarLineNumber;

            private YamlDocumentReader(List<YamlLine> lines)
            {
                _lines = lines;
                _position = 0;
                _scalarLineNumber = 0;
            }

            public static List<YamlDocument> ReadDocuments(string content)
            {
                List<DocumentChunk> chunks = SplitDocuments(content);
                List<YamlDocument> documents = new List<YamlDocument>();
                for (int i = 0; i < chunks.Count; i++)
                {
                    YamlDocumentReader reader = new YamlDocumentReader(chunks[i].Lines);
                    YamlNode root = reader.ReadRoot();
                    if (root != null)
                    {
                        documents.Add(new YamlDocument
                        {
                            FileId = chunks[i].FileId,
                            Root = root
                        });
                    }
                }

                return documents;
            }

            private sealed class DocumentChunk
            {
                public long FileId;
                public List<YamlLine> Lines = new List<YamlLine>();
            }

            private static List<DocumentChunk> SplitDocuments(string content)
            {
                List<DocumentChunk> documents = new List<DocumentChunk>();
                DocumentChunk current = new DocumentChunk();
                string normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
                string[] rawLines = normalized.Split('\n');

                // A trailing newline produces one artifact empty line; it is not a blank YAML
                // line and must not count towards a '+'-chomped block scalar.
                int lineCount = rawLines.Length;
                if (lineCount > 0 && rawLines[lineCount - 1].Length == 0)
                {
                    lineCount--;
                }

                for (int i = 0; i < lineCount; i++)
                {
                    string raw = rawLines[i];
                    if (raw.Length > 0 && raw[0] == '\uFEFF')
                    {
                        raw = raw.Substring(1);
                    }

                    if (raw.StartsWith("%", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (raw.StartsWith("---", StringComparison.Ordinal))
                    {
                        if (current.Lines.Count > 0)
                        {
                            documents.Add(current);
                            current = new DocumentChunk();
                        }

                        current.FileId = ParseFileId(raw);
                        continue;
                    }

                    int indent = 0;
                    while (indent < raw.Length && (raw[indent] == ' ' || raw[indent] == '\t'))
                    {
                        indent++;
                    }

                    string text = raw.Substring(indent).TrimEnd(' ', '\t');
                    bool isComment = text.StartsWith("#", StringComparison.Ordinal);

                    current.Lines.Add(new YamlLine
                    {
                        Indent = indent,
                        Text = text,
                        RawText = raw,
                        IsBlank = text.Length == 0,
                        IsComment = isComment,
                        LineNumber = i + 1
                    });
                }

                if (current.Lines.Count > 0)
                {
                    documents.Add(current);
                }

                return documents;
            }

            private static long ParseFileId(string headerLine)
            {
                int ampersand = headerLine.IndexOf('&');
                if (ampersand < 0)
                {
                    return 0;
                }

                int start = ampersand + 1;
                int end = start;
                if (end < headerLine.Length && (headerLine[end] == '-' || headerLine[end] == '+'))
                {
                    end++;
                }

                int digitsStart = end;
                while (end < headerLine.Length && headerLine[end] >= '0' && headerLine[end] <= '9')
                {
                    end++;
                }

                if (end == digitsStart)
                {
                    return 0;
                }

                long fileId;
                if (long.TryParse(
                        headerLine.Substring(start, end - start),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out fileId))
                {
                    return fileId;
                }

                return 0;
            }

            private YamlNode ReadRoot()
            {
                SkipBlanks();
                if (_position >= _lines.Count)
                {
                    return null;
                }

                return ReadBlock(_lines[_position].Indent);
            }

            private YamlNode ReadBlock(int indent)
            {
                SkipBlanks();
                if (_position >= _lines.Count)
                {
                    return null;
                }

                YamlLine line = _lines[_position];
                if (line.Indent < indent)
                {
                    return null;
                }

                if (IsSequenceItem(line.Text))
                {
                    return ReadSequence(line.Indent);
                }

                return ReadMapping(line.Indent);
            }

            private YamlNode ReadMapping(int indent)
            {
                YamlNode node = YamlNode.NewMapping();
                ReadMappingInto(node, indent);
                return node;
            }

            private void ReadMappingInto(YamlNode node, int indent)
            {
                while (true)
                {
                    SkipBlanks();
                    if (_position >= _lines.Count)
                    {
                        break;
                    }

                    YamlLine line = _lines[_position];
                    if (line.Indent != indent)
                    {
                        break;
                    }

                    if (IsSequenceItem(line.Text))
                    {
                        break;
                    }

                    int colon = FindKeyColon(line.Text);
                    if (colon <= 0)
                    {
                        break;
                    }

                    string key = UnquoteKey(line.Text.Substring(0, colon).Trim());
                    string rest = line.Text.Substring(colon + 1).Trim();
                    _scalarLineNumber = line.LineNumber;
                    _position++;

                    YamlNode value = ReadValue(rest, indent);
                    node.Map.Add(new KeyValuePair<string, YamlNode>(
                        key,
                        value ?? YamlNode.NewScalar(string.Empty)));
                }
            }

            private YamlNode ReadSequence(int indent)
            {
                YamlNode node = YamlNode.NewSequence();
                while (true)
                {
                    SkipBlanks();
                    if (_position >= _lines.Count)
                    {
                        break;
                    }

                    YamlLine line = _lines[_position];
                    if (line.Indent != indent || !IsSequenceItem(line.Text))
                    {
                        break;
                    }

                    string itemText = line.Text.Length > 1 ? line.Text.Substring(2).Trim() : string.Empty;
                    _scalarLineNumber = line.LineNumber;
                    _position++;

                    if (itemText.Length == 0)
                    {
                        SkipBlanks();
                        if (_position < _lines.Count && _lines[_position].Indent > indent)
                        {
                            node.Sequence.Add(ReadBlock(_lines[_position].Indent) ?? YamlNode.NewScalar(string.Empty));
                        }
                        else
                        {
                            node.Sequence.Add(YamlNode.NewScalar(string.Empty));
                        }

                        continue;
                    }

                    int itemIndent = indent + 2;
                    int colon = FindKeyColon(itemText);
                    if (colon > 0 && IsPlausibleKey(itemText.Substring(0, colon)))
                    {
                        YamlNode mapNode = YamlNode.NewMapping();
                        string key = UnquoteKey(itemText.Substring(0, colon).Trim());
                        string rest = itemText.Substring(colon + 1).Trim();
                        YamlNode value = ReadValue(rest, itemIndent);
                        mapNode.Map.Add(new KeyValuePair<string, YamlNode>(
                            key,
                            value ?? YamlNode.NewScalar(string.Empty)));
                        ReadMappingInto(mapNode, itemIndent);
                        node.Sequence.Add(mapNode);
                        continue;
                    }

                    node.Sequence.Add(ReadScalarItem(itemText, indent));
                }

                return node;
            }

            private YamlNode ReadValue(string rest, int ownerIndent)
            {
                if (rest.Length == 0)
                {
                    SkipBlanks();
                    if (_position < _lines.Count)
                    {
                        YamlLine next = _lines[_position];
                        if (next.Indent > ownerIndent)
                        {
                            return ReadBlock(next.Indent);
                        }

                        if (next.Indent == ownerIndent && IsSequenceItem(next.Text))
                        {
                            return ReadSequence(ownerIndent);
                        }
                    }

                    return YamlNode.NewScalar(string.Empty);
                }

                if (rest[0] == '|' || rest[0] == '>')
                {
                    return YamlNode.NewScalar(ReadBlockScalar(rest, ownerIndent));
                }

                return ReadScalarItem(rest, ownerIndent);
            }

            private YamlNode ReadScalarItem(string text, int ownerIndent)
            {
                if (text.Length == 0)
                {
                    return YamlNode.NewScalar(string.Empty);
                }

                char first = text[0];
                if (first == '|' || first == '>')
                {
                    return YamlNode.NewScalar(ReadBlockScalar(text, ownerIndent));
                }

                if (first == '[')
                {
                    return ReadFlowSequence(text, ownerIndent);
                }

                if (first == '{')
                {
                    return YamlNode.NewScalar(ReadBalancedFlow(text, '{', '}', ownerIndent));
                }

                if (first == '\'')
                {
                    return YamlNode.NewScalar(
                        DecodeSingleQuoted(text, () => ConsumeContinuationLine(ownerIndent), _scalarLineNumber));
                }

                if (first == '"')
                {
                    return YamlNode.NewScalar(
                        DecodeDoubleQuoted(text, () => ConsumeContinuationLine(ownerIndent), _scalarLineNumber));
                }

                return YamlNode.NewScalar(ReadFoldedScalar(text, ownerIndent));
            }

            private YamlNode ReadFlowSequence(string text, int ownerIndent)
            {
                string combined = ReadBalancedFlow(text, '[', ']', ownerIndent);
                YamlNode node = YamlNode.NewSequence();
                string trimmed = combined.Trim();
                if (trimmed.Length < 2)
                {
                    return node;
                }

                string inner = trimmed.Substring(1, trimmed.Length - 2).Trim();
                if (inner.Length == 0)
                {
                    return node;
                }

                List<string> parts = SplitFlowItems(inner);
                for (int i = 0; i < parts.Count; i++)
                {
                    string part = parts[i].Trim();
                    if (part.Length == 0)
                    {
                        continue;
                    }

                    node.Sequence.Add(YamlNode.NewScalar(DecodeInlineScalar(part)));
                }

                return node;
            }

            private string ReadFoldedScalar(string firstLine, int ownerIndent)
            {
                StringBuilder builder = new StringBuilder(firstLine);
                int pendingBreaks = 0;

                while (_position < _lines.Count)
                {
                    YamlLine line = _lines[_position];
                    if (line.IsBlank)
                    {
                        pendingBreaks++;
                        _position++;
                        continue;
                    }

                    if (line.IsComment || line.Indent <= ownerIndent)
                    {
                        break;
                    }

                    if (pendingBreaks > 0)
                    {
                        builder.Append(pendingBreaks == 1 ? "\n" : new string('\n', pendingBreaks));
                        pendingBreaks = 0;
                    }
                    else
                    {
                        builder.Append(' ');
                    }

                    builder.Append(line.Text);
                    _position++;
                }

                return builder.ToString();
            }

            private string ReadBlockScalar(string indicatorText, int ownerIndent)
            {
                char style = indicatorText[0];
                char chomping = ' ';
                int explicitIndent = 0;
                for (int i = 1; i < indicatorText.Length; i++)
                {
                    char c = indicatorText[i];
                    if (c == '-' || c == '+')
                    {
                        chomping = c;
                        continue;
                    }

                    if (c >= '1' && c <= '9')
                    {
                        explicitIndent = c - '0';
                        continue;
                    }

                    break;
                }

                int blockIndent = explicitIndent > 0 ? ownerIndent + explicitIndent : 0;
                List<YamlLine> rawCollected = new List<YamlLine>();
                while (_position < _lines.Count)
                {
                    YamlLine line = _lines[_position];
                    if (!line.IsBlank)
                    {
                        if (line.Indent <= ownerIndent)
                        {
                            break;
                        }

                        if (blockIndent == 0)
                        {
                            blockIndent = line.Indent;
                        }
                        else if (line.Indent < blockIndent)
                        {
                            break;
                        }
                    }

                    rawCollected.Add(line);
                    _position++;
                }

                List<BlockScalarLine> collected = new List<BlockScalarLine>(rawCollected.Count);
                for (int i = 0; i < rawCollected.Count; i++)
                {
                    YamlLine line = rawCollected[i];
                    if (line.IsBlank)
                    {
                        collected.Add(new BlockScalarLine
                        {
                            Text = string.Empty,
                            IsBlank = true,
                            IsMoreIndented = false
                        });
                        continue;
                    }

                    string raw = line.RawText ?? line.Text ?? string.Empty;
                    int strip = blockIndent <= raw.Length ? blockIndent : line.Indent;
                    string stripped = raw.Substring(strip);
                    collected.Add(new BlockScalarLine
                    {
                        Text = stripped,
                        IsBlank = false,
                        IsMoreIndented = stripped.Length > 0 && (stripped[0] == ' ' || stripped[0] == '\t')
                    });
                }

                int lastContent = collected.Count - 1;
                while (lastContent >= 0 && collected[lastContent].IsBlank)
                {
                    lastContent--;
                }

                int trailingBlankLines = collected.Count - 1 - lastContent;
                if (lastContent < 0)
                {
                    return chomping == '+' ? new string('\n', collected.Count) : string.Empty;
                }

                StringBuilder body = new StringBuilder();
                if (style == '|')
                {
                    for (int i = 0; i <= lastContent; i++)
                    {
                        if (i > 0)
                        {
                            body.Append('\n');
                        }

                        body.Append(collected[i].Text);
                    }
                }
                else
                {
                    int pendingBreaks = 0;
                    bool hasContent = false;
                    bool prevMoreIndented = false;
                    for (int i = 0; i <= lastContent; i++)
                    {
                        if (collected[i].IsBlank)
                        {
                            pendingBreaks++;
                            continue;
                        }

                        bool currMoreIndented = collected[i].IsMoreIndented;
                        if (hasContent)
                        {
                            if (prevMoreIndented || currMoreIndented)
                            {
                                body.Append('\n', pendingBreaks + 1);
                            }
                            else
                            {
                                body.Append(pendingBreaks == 0 ? " " : new string('\n', pendingBreaks));
                            }
                        }

                        pendingBreaks = 0;
                        hasContent = true;
                        prevMoreIndented = currMoreIndented;
                        body.Append(collected[i].Text);
                    }
                }

                if (chomping == '-')
                {
                    return body.ToString();
                }

                if (chomping == '+')
                {
                    return body.ToString() + new string('\n', 1 + trailingBlankLines);
                }

                return body.ToString() + "\n";
            }

            private string ReadBalancedFlow(string text, char open, char close, int ownerIndent)
            {
                StringBuilder builder = new StringBuilder();
                string currentLine = text;
                int index = 0;
                int depth = 0;
                bool inSingle = false;
                bool inDouble = false;

                while (true)
                {
                    while (index < currentLine.Length)
                    {
                        char c = currentLine[index];
                        if (!inSingle &&
                            !inDouble &&
                            c == '#' &&
                            (index == 0 || currentLine[index - 1] == ' ' || currentLine[index - 1] == '\t'))
                        {
                            break;
                        }

                        builder.Append(c);

                        if (inSingle)
                        {
                            if (c == '\'')
                            {
                                if (index + 1 < currentLine.Length && currentLine[index + 1] == '\'')
                                {
                                    builder.Append('\'');
                                    index += 2;
                                    continue;
                                }

                                inSingle = false;
                            }
                        }
                        else if (inDouble)
                        {
                            if (c == '\\' && index + 1 < currentLine.Length)
                            {
                                builder.Append(currentLine[index + 1]);
                                index += 2;
                                continue;
                            }

                            if (c == '"')
                            {
                                inDouble = false;
                            }
                        }
                        else if (c == '\'')
                        {
                            inSingle = true;
                        }
                        else if (c == '"')
                        {
                            inDouble = true;
                        }
                        else if (c == open)
                        {
                            depth++;
                        }
                        else if (c == close)
                        {
                            depth--;
                            if (depth == 0)
                            {
                                return builder.ToString();
                            }
                        }

                        index++;
                    }

                    string nextLine = ConsumeFlowContinuationLine(ownerIndent, inSingle || inDouble);
                    if (nextLine == null)
                    {
                        return builder.ToString();
                    }

                    builder.Append(' ');
                    currentLine = nextLine;
                    index = 0;
                }
            }

            private string ConsumeFlowContinuationLine(int ownerIndent, bool inQuotes)
            {
                while (_position < _lines.Count)
                {
                    YamlLine line = _lines[_position];
                    if (!inQuotes && (line.IsBlank || line.IsComment))
                    {
                        _position++;
                        continue;
                    }

                    if (!line.IsBlank && line.Indent < ownerIndent)
                    {
                        return null;
                    }

                    if (!line.IsBlank &&
                        line.Indent == ownerIndent &&
                        !inQuotes &&
                        !line.Text.StartsWith("]", StringComparison.Ordinal) &&
                        !line.Text.StartsWith("}", StringComparison.Ordinal))
                    {
                        return null;
                    }

                    _position++;
                    return line.IsBlank ? string.Empty : line.Text;
                }

                return null;
            }

            private static List<string> SplitFlowItems(string inner)
            {
                List<string> parts = new List<string>();
                StringBuilder current = new StringBuilder();
                int depth = 0;
                bool inSingle = false;
                bool inDouble = false;

                for (int i = 0; i < inner.Length; i++)
                {
                    char c = inner[i];
                    if (inSingle)
                    {
                        current.Append(c);
                        if (c == '\'')
                        {
                            if (i + 1 < inner.Length && inner[i + 1] == '\'')
                            {
                                current.Append('\'');
                                i++;
                            }
                            else
                            {
                                inSingle = false;
                            }
                        }

                        continue;
                    }

                    if (inDouble)
                    {
                        current.Append(c);
                        if (c == '\\' && i + 1 < inner.Length)
                        {
                            current.Append(inner[i + 1]);
                            i++;
                            continue;
                        }

                        if (c == '"')
                        {
                            inDouble = false;
                        }

                        continue;
                    }

                    if (c == '\'')
                    {
                        inSingle = true;
                        current.Append(c);
                        continue;
                    }

                    if (c == '"')
                    {
                        inDouble = true;
                        current.Append(c);
                        continue;
                    }

                    if (c == '[' || c == '{')
                    {
                        depth++;
                        current.Append(c);
                        continue;
                    }

                    if (c == ']' || c == '}')
                    {
                        depth--;
                        current.Append(c);
                        continue;
                    }

                    if (c == ',' && depth == 0)
                    {
                        parts.Add(current.ToString());
                        current.Length = 0;
                        continue;
                    }

                    current.Append(c);
                }

                parts.Add(current.ToString());
                return parts;
            }

            private static string DecodeInlineScalar(string text)
            {
                if (text.Length >= 2 && text[0] == '\'' && text[text.Length - 1] == '\'')
                {
                    return text.Substring(1, text.Length - 2).Replace("''", "'");
                }

                if (text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"')
                {
                    return DecodeDoubleQuoted(text, null, 0);
                }

                return text;
            }

            private string ConsumeContinuationLine(int ownerIndent)
            {
                if (_position >= _lines.Count)
                {
                    return null;
                }

                YamlLine line = _lines[_position];
                if (!line.IsBlank && line.Indent <= ownerIndent)
                {
                    return null;
                }

                _position++;
                return line.IsBlank ? string.Empty : line.Text;
            }

            private static string DecodeSingleQuoted(string text, Func<string> nextLineProvider, int openingLine)
            {
                StringBuilder builder = new StringBuilder();
                string current = text;
                int index = 1;

                while (true)
                {
                    while (index < current.Length)
                    {
                        char c = current[index];
                        if (c == '\'')
                        {
                            if (index + 1 < current.Length && current[index + 1] == '\'')
                            {
                                builder.Append('\'');
                                index += 2;
                                continue;
                            }

                            return builder.ToString();
                        }

                        builder.Append(c);
                        index++;
                    }

                    if (nextLineProvider == null)
                    {
                        throw CreateUnterminatedQuoteError("single", openingLine);
                    }

                    int blankLines = 0;
                    string nextLine = nextLineProvider();
                    while (nextLine != null && nextLine.Length == 0)
                    {
                        blankLines++;
                        nextLine = nextLineProvider();
                    }

                    if (nextLine == null)
                    {
                        throw CreateUnterminatedQuoteError("single", openingLine);
                    }

                    if (blankLines == 0)
                    {
                        builder.Append(' ');
                    }
                    else
                    {
                        builder.Append('\n', blankLines);
                    }

                    current = nextLine;
                    index = 0;
                }
            }

            private static string DecodeDoubleQuoted(string text, Func<string> nextLineProvider, int openingLine)
            {
                StringBuilder builder = new StringBuilder();
                List<byte> pendingBytes = new List<byte>();
                string current = text;
                int index = 1;

                while (true)
                {
                    while (index < current.Length)
                    {
                        char c = current[index];
                        if (c == '"')
                        {
                            FlushUtf8Bytes(builder, pendingBytes);
                            return builder.ToString();
                        }

                        if (c != '\\')
                        {
                            FlushUtf8Bytes(builder, pendingBytes);
                            builder.Append(c);
                            index++;
                            continue;
                        }

                        if (index + 1 >= current.Length)
                        {
                            // A backslash at the end of the line is an escaped line break: the
                            // lines are joined with no separator and the continuation line's
                            // leading whitespace is stripped. Pending UTF-8 bytes stay buffered so
                            // split \xHH sequences across a line break still decode together.
                            if (nextLineProvider == null)
                            {
                                FlushUtf8Bytes(builder, pendingBytes);
                                throw CreateUnterminatedQuoteError("double", openingLine);
                            }

                            string continued = nextLineProvider();
                            if (continued == null)
                            {
                                FlushUtf8Bytes(builder, pendingBytes);
                                throw CreateUnterminatedQuoteError("double", openingLine);
                            }

                            current = continued;
                            index = 0;
                            continue;
                        }

                        char escape = current[index + 1];
                        index += 2;

                        switch (escape)
                        {
                            case 'x':
                            {
                                long hexValue;
                                if (index + 1 < current.Length &&
                                    TryParseHex(current.Substring(index, 2), out hexValue))
                                {
                                    pendingBytes.Add((byte)hexValue);
                                    index += 2;
                                }
                                else
                                {
                                    FlushUtf8Bytes(builder, pendingBytes);
                                    builder.Append("\\x");
                                }

                                break;
                            }

                            case 'u':
                            {
                                FlushUtf8Bytes(builder, pendingBytes);
                                long codePoint;
                                if (index + 3 < current.Length &&
                                    TryParseHex(current.Substring(index, 4), out codePoint))
                                {
                                    builder.Append((char)codePoint);
                                    index += 4;
                                }
                                else
                                {
                                    builder.Append("\\u");
                                }

                                break;
                            }

                            case 'U':
                            {
                                FlushUtf8Bytes(builder, pendingBytes);
                                long codePoint;
                                if (index + 7 < current.Length &&
                                    TryParseHex(current.Substring(index, 8), out codePoint) &&
                                    IsValidCodePoint(codePoint))
                                {
                                    builder.Append(char.ConvertFromUtf32((int)codePoint));
                                    index += 8;
                                }
                                else
                                {
                                    builder.Append("\\U");
                                }

                                break;
                            }

                            case 'n':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\n');
                                break;

                            case 'r':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\r');
                                break;

                            case 't':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\t');
                                break;

                            case 'b':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\b');
                                break;

                            case 'f':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\f');
                                break;

                            case '0':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\0');
                                break;

                            case 'a':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\a');
                                break;

                            case 'v':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\v');
                                break;

                            case 'e':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\u001B');
                                break;

                            case '"':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('"');
                                break;

                            case '\'':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\'');
                                break;

                            case '\\':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('\\');
                                break;

                            case '/':
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append('/');
                                break;

                            default:
                                FlushUtf8Bytes(builder, pendingBytes);
                                builder.Append(escape);
                                break;
                        }
                    }

                    FlushUtf8Bytes(builder, pendingBytes);
                    if (nextLineProvider == null)
                    {
                        throw CreateUnterminatedQuoteError("double", openingLine);
                    }

                    int blankLines = 0;
                    string nextLine = nextLineProvider();
                    while (nextLine != null && nextLine.Length == 0)
                    {
                        blankLines++;
                        nextLine = nextLineProvider();
                    }

                    if (nextLine == null)
                    {
                        throw CreateUnterminatedQuoteError("double", openingLine);
                    }

                    if (blankLines == 0)
                    {
                        builder.Append(' ');
                    }
                    else
                    {
                        builder.Append('\n', blankLines);
                    }

                    current = nextLine;
                    index = 0;
                }
            }

            private static FormatException CreateUnterminatedQuoteError(string quoteStyle, int openingLine)
            {
                return new FormatException(
                    "Unterminated " + quoteStyle + "-quoted scalar opened at line " +
                    openingLine.ToString(CultureInfo.InvariantCulture) +
                    ". Add the missing closing quote before the next mapping key or term.");
            }

            private static bool IsValidCodePoint(long codePoint)
            {
                if (codePoint < 0 || codePoint > 0x10FFFF)
                {
                    return false;
                }

                return codePoint < 0xD800 || codePoint > 0xDFFF;
            }

            private static void FlushUtf8Bytes(StringBuilder builder, List<byte> pendingBytes)
            {
                if (pendingBytes.Count == 0)
                {
                    return;
                }

                byte[] data = pendingBytes.ToArray();
                pendingBytes.Clear();

                // Non-throwing UTF-8 decoding: invalid bytes become U+FFFD instead of turning
                // neighbouring multibyte characters into Latin-1 mojibake.
                builder.Append(RelaxedUtf8.GetString(data));
            }

            private static readonly UTF8Encoding RelaxedUtf8 = new UTF8Encoding(false, false);

            private static bool TryParseHex(string text, out long value)
            {
                value = 0;
                if (text.Length == 0)
                {
                    return false;
                }

                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    int digit;
                    if (c >= '0' && c <= '9')
                    {
                        digit = c - '0';
                    }
                    else if (c >= 'a' && c <= 'f')
                    {
                        digit = c - 'a' + 10;
                    }
                    else if (c >= 'A' && c <= 'F')
                    {
                        digit = c - 'A' + 10;
                    }
                    else
                    {
                        return false;
                    }

                    value = (value << 4) + digit;
                }

                return true;
            }

            private void SkipBlanks()
            {
                while (_position < _lines.Count &&
                       (_lines[_position].IsBlank || _lines[_position].IsComment))
                {
                    _position++;
                }
            }

            private static bool IsSequenceItem(string text)
            {
                return text == "-" || text.StartsWith("- ", StringComparison.Ordinal);
            }

            private static int FindKeyColon(string text)
            {
                bool inSingle = false;
                bool inDouble = false;
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (inSingle)
                    {
                        if (c == '\'')
                        {
                            inSingle = false;
                        }

                        continue;
                    }

                    if (inDouble)
                    {
                        if (c == '\\')
                        {
                            i++;
                            continue;
                        }

                        if (c == '"')
                        {
                            inDouble = false;
                        }

                        continue;
                    }

                    if (c == '\'')
                    {
                        inSingle = true;
                        continue;
                    }

                    if (c == '"')
                    {
                        inDouble = true;
                        continue;
                    }

                    if (c == ':' && (i + 1 == text.Length || text[i + 1] == ' ' || text[i + 1] == '\t'))
                    {
                        return i;
                    }
                }

                return -1;
            }

            private static bool IsPlausibleKey(string key)
            {
                string trimmed = key.Trim();
                if (trimmed.Length == 0 || trimmed.Length > 128)
                {
                    return false;
                }

                for (int i = 0; i < trimmed.Length; i++)
                {
                    char c = trimmed[i];
                    bool allowed = (c >= 'a' && c <= 'z') ||
                                   (c >= 'A' && c <= 'Z') ||
                                   (c >= '0' && c <= '9') ||
                                   c == '_' || c == '.' || c == '-';
                    if (!allowed)
                    {
                        return false;
                    }
                }

                return true;
            }

            private static string UnquoteKey(string key)
            {
                if (key.Length >= 2 && key[0] == '\'' && key[key.Length - 1] == '\'')
                {
                    return key.Substring(1, key.Length - 2).Replace("''", "'");
                }

                if (key.Length >= 2 && key[0] == '"' && key[key.Length - 1] == '"')
                {
                    return key.Substring(1, key.Length - 2);
                }

                return key;
            }
        }
    }
}
