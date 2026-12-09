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
    /// <c>LanguageSourceAsset</c> (.asset) and <c>LanguageSource</c> prefab (.prefab) files.
    /// The parser never references I2 assemblies; it only reads serialized text.
    /// </summary>
    public static class I2YamlSourceParser
    {
        private const string SourceOriginValue = "yaml";

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        /// <summary>
        /// Parses Unity YAML content that contains an <c>mSource</c> block with
        /// <c>mLanguages</c> and <c>mTerms</c>. Throws <see cref="FormatException"/>
        /// when no such block exists.
        /// </summary>
        public static I2SourceModel Parse(
            string yamlContent,
            string sourcePath = null,
            I2SourceKind kindHint = I2SourceKind.Unknown)
        {
            if (yamlContent == null)
            {
                throw new ArgumentNullException(nameof(yamlContent));
            }

            List<YamlNode> documents = YamlDocumentReader.ReadDocuments(yamlContent);
            YamlNode sourceNode = FindSourceNode(documents);
            if (sourceNode == null)
            {
                throw new FormatException(
                    "No I2 Localization source block was found. Expected a MonoBehaviour document with an " +
                    "'mSource' mapping that contains 'mLanguages' and 'mTerms'.");
            }

            I2SourceKind kind = kindHint;
            if (kind == I2SourceKind.Unknown)
            {
                kind = DetectKind(sourcePath);
            }

            I2SourceModel model = new I2SourceModel
            {
                SourceName = DeriveSourceName(sourcePath),
                SourcePath = sourcePath ?? string.Empty,
                SourceKind = kind
            };

            ParseLanguages(sourceNode, model);
            ParseTerms(sourceNode, model);
            return model;
        }

        /// <summary>
        /// Reads and parses a Unity YAML source file. The source kind is derived from the
        /// file extension (.prefab maps to <see cref="I2SourceKind.YamlPrefab"/>).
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

        private static I2SourceKind DetectKind(string sourcePath)
        {
            if (!string.IsNullOrEmpty(sourcePath) &&
                sourcePath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                return I2SourceKind.YamlPrefab;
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

        private static YamlNode FindSourceNode(List<YamlNode> documents)
        {
            List<YamlNode> candidates = new List<YamlNode>();
            for (int i = 0; i < documents.Count; i++)
            {
                CollectSourceNodes(documents[i], candidates);
            }

            YamlNode best = null;
            int bestTermCount = -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                YamlNode terms = candidates[i].Get("mTerms");
                int termCount = terms != null && terms.IsSequence ? terms.Sequence.Count : 0;
                if (termCount > bestTermCount)
                {
                    bestTermCount = termCount;
                    best = candidates[i];
                }
            }

            return best;
        }

        private static void CollectSourceNodes(YamlNode node, List<YamlNode> found)
        {
            if (node == null)
            {
                return;
            }

            if (node.IsMapping)
            {
                for (int i = 0; i < node.Map.Count; i++)
                {
                    KeyValuePair<string, YamlNode> pair = node.Map[i];
                    if (string.Equals(pair.Key, "mSource", StringComparison.Ordinal))
                    {
                        YamlNode value = pair.Value;
                        if (value != null &&
                            value.IsMapping &&
                            (value.HasKey("mLanguages") || value.HasKey("mTerms")) &&
                            !found.Contains(value))
                        {
                            found.Add(value);
                        }
                    }

                    CollectSourceNodes(pair.Value, found);
                }
            }
            else if (node.IsSequence)
            {
                for (int i = 0; i < node.Sequence.Count; i++)
                {
                    CollectSourceNodes(node.Sequence[i], found);
                }
            }
        }

        private static void ParseLanguages(YamlNode source, I2SourceModel model)
        {
            YamlNode languagesNode = source.Get("mLanguages");
            if (languagesNode == null)
            {
                return;
            }

            if (!languagesNode.IsSequence)
            {
                model.ParseWarnings.Add("'mLanguages' is not a sequence; no languages were parsed.");
                return;
            }

            for (int i = 0; i < languagesNode.Sequence.Count; i++)
            {
                YamlNode item = languagesNode.Sequence[i];
                if (item == null || !item.IsMapping)
                {
                    model.ParseWarnings.Add("Language entry " + i + " is not a mapping and was skipped.");
                    continue;
                }

                string name = item.GetScalar("Name") ?? string.Empty;
                string code = item.GetScalar("Code") ?? string.Empty;
                if (name.Length == 0 && code.Length == 0)
                {
                    model.ParseWarnings.Add("Language entry " + i + " has neither a name nor a code and was skipped.");
                    continue;
                }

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

                model.Languages.Add(new I2LanguageEntry
                {
                    Name = name,
                    Code = code,
                    Flags = flags
                });
            }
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

        private static void ParseTerms(YamlNode source, I2SourceModel model)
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

                I2TermEntry entry = new I2TermEntry
                {
                    Term = termKey,
                    TermType = ParseTermType(item.GetScalar("TermType"), termKey, model),
                    Description = item.GetScalar("Description") ?? string.Empty,
                    Translations = ReadStringList(item.Get("Languages")),
                    TranslationsTouch = ReadStringList(item.Get("Languages_Touch")),
                    Flags = ParseTermFlags(item.Get("Flags"), termKey, model),
                    SourceOrigin = SourceOriginValue
                };

                NormalizeTerm(entry, model);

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

        private static I2TermType ParseTermType(string rawValue, string termKey, I2SourceModel model)
        {
            if (string.IsNullOrEmpty(rawValue))
            {
                return I2TermType.Text;
            }

            string trimmed = rawValue.Trim();
            int numeric;
            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out numeric))
            {
                if (Enum.IsDefined(typeof(I2TermType), numeric))
                {
                    return (I2TermType)numeric;
                }

                model.ParseWarnings.Add(
                    "Term '" + termKey + "' has an unknown TermType value '" + trimmed +
                    "'; the type defaulted to Text.");
                return I2TermType.Text;
            }

            I2TermType namedType;
            if (Enum.TryParse(trimmed, true, out namedType))
            {
                return namedType;
            }

            model.ParseWarnings.Add(
                "Term '" + termKey + "' has an unrecognized TermType value '" + trimmed +
                "'; the type defaulted to Text.");
            return I2TermType.Text;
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

        private static void NormalizeTerm(I2TermEntry entry, I2SourceModel model)
        {
            if (model.Languages.Count == 0)
            {
                return;
            }

            if (entry.Translations.Count > model.Languages.Count)
            {
                model.ParseWarnings.Add(
                    "Term '" + entry.Term + "' has " + entry.Translations.Count +
                    " translations but only " + model.Languages.Count +
                    " languages; the extra translations were dropped.");
                entry.Translations.RemoveRange(
                    model.Languages.Count,
                    entry.Translations.Count - model.Languages.Count);
            }

            while (entry.Translations.Count < model.Languages.Count)
            {
                entry.Translations.Add(string.Empty);
            }

            if (entry.Flags.Count > model.Languages.Count)
            {
                model.ParseWarnings.Add(
                    "Term '" + entry.Term + "' has more flags than languages; the extra flags were dropped.");
                entry.Flags.RemoveRange(model.Languages.Count, entry.Flags.Count - model.Languages.Count);
            }

            while (entry.Flags.Count < model.Languages.Count)
            {
                entry.Flags.Add(0);
            }
        }

        private static void MergeDuplicateTerm(I2TermEntry existing, I2TermEntry incoming, I2SourceModel model)
        {
            if (existing.TermType == I2TermType.Text && incoming.TermType != I2TermType.Text)
            {
                existing.TermType = incoming.TermType;
            }
            else if (existing.TermType != incoming.TermType && incoming.TermType != I2TermType.Text)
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
            public bool IsBlank;
        }

        private sealed class YamlDocumentReader
        {
            private readonly List<YamlLine> _lines;
            private int _position;

            private YamlDocumentReader(List<YamlLine> lines)
            {
                _lines = lines;
                _position = 0;
            }

            public static List<YamlNode> ReadDocuments(string content)
            {
                List<List<YamlLine>> documentLines = SplitDocuments(content);
                List<YamlNode> documents = new List<YamlNode>();
                for (int i = 0; i < documentLines.Count; i++)
                {
                    YamlDocumentReader reader = new YamlDocumentReader(documentLines[i]);
                    YamlNode root = reader.ReadRoot();
                    if (root != null)
                    {
                        documents.Add(root);
                    }
                }

                return documents;
            }

            private static List<List<YamlLine>> SplitDocuments(string content)
            {
                List<List<YamlLine>> documents = new List<List<YamlLine>>();
                List<YamlLine> current = new List<YamlLine>();
                string normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
                string[] rawLines = normalized.Split('\n');

                for (int i = 0; i < rawLines.Length; i++)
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
                        if (current.Count > 0)
                        {
                            documents.Add(current);
                            current = new List<YamlLine>();
                        }

                        continue;
                    }

                    int indent = 0;
                    while (indent < raw.Length && (raw[indent] == ' ' || raw[indent] == '\t'))
                    {
                        indent++;
                    }

                    string text = raw.Substring(indent).TrimEnd(' ', '\t');
                    if (text.StartsWith("#", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    current.Add(new YamlLine
                    {
                        Indent = indent,
                        Text = text,
                        IsBlank = text.Length == 0
                    });
                }

                if (current.Count > 0)
                {
                    documents.Add(current);
                }

                return documents;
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
                    return YamlNode.NewScalar(ReadBlockScalar(rest[0], ownerIndent));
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
                if (first == '[')
                {
                    return ReadFlowSequence(text);
                }

                if (first == '{')
                {
                    return YamlNode.NewScalar(ReadBalancedFlow(text, '{', '}'));
                }

                if (first == '\'')
                {
                    return YamlNode.NewScalar(DecodeSingleQuoted(text, ConsumeContinuationLine));
                }

                if (first == '"')
                {
                    return YamlNode.NewScalar(DecodeDoubleQuoted(text, ConsumeContinuationLine));
                }

                return YamlNode.NewScalar(ReadFoldedScalar(text, ownerIndent));
            }

            private YamlNode ReadFlowSequence(string text)
            {
                string combined = ReadBalancedFlow(text, '[', ']');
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

                    if (line.Indent <= ownerIndent)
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

            private string ReadBlockScalar(char indicator, int ownerIndent)
            {
                List<string> collected = new List<string>();
                while (_position < _lines.Count)
                {
                    YamlLine line = _lines[_position];
                    if (!line.IsBlank && line.Indent <= ownerIndent)
                    {
                        break;
                    }

                    collected.Add(line.IsBlank ? string.Empty : line.Text);
                    _position++;
                }

                if (indicator == '|')
                {
                    return string.Join("\n", collected);
                }

                StringBuilder builder = new StringBuilder();
                int pendingBreaks = 0;
                for (int i = 0; i < collected.Count; i++)
                {
                    if (collected[i].Length == 0)
                    {
                        pendingBreaks++;
                        continue;
                    }

                    if (builder.Length > 0)
                    {
                        builder.Append(pendingBreaks == 0 ? " " : (pendingBreaks == 1 ? "\n" : new string('\n', pendingBreaks)));
                    }

                    pendingBreaks = 0;
                    builder.Append(collected[i]);
                }

                return builder.ToString();
            }

            private string ReadBalancedFlow(string text, char open, char close)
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

                    string nextLine = ConsumeContinuationLine();
                    if (nextLine == null)
                    {
                        return builder.ToString();
                    }

                    builder.Append(' ');
                    currentLine = nextLine;
                    index = 0;
                }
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
                    return DecodeDoubleQuoted(text, null);
                }

                return text;
            }

            private string ConsumeContinuationLine()
            {
                if (_position >= _lines.Count)
                {
                    return null;
                }

                YamlLine line = _lines[_position];
                _position++;
                return line.IsBlank ? string.Empty : line.Text;
            }

            private static string DecodeSingleQuoted(string text, Func<string> nextLineProvider)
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

                    string nextLine = nextLineProvider == null ? null : nextLineProvider();
                    if (nextLine == null)
                    {
                        return builder.ToString();
                    }

                    builder.Append(' ');
                    current = nextLine;
                    index = 0;
                }
            }

            private static string DecodeDoubleQuoted(string text, Func<string> nextLineProvider)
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
                            FlushUtf8Bytes(builder, pendingBytes);
                            string continued = nextLineProvider == null ? null : nextLineProvider();
                            if (continued == null)
                            {
                                return builder.ToString();
                            }

                            builder.Append(' ');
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
                                int hexValue;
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
                                int codePoint;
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
                                int codePoint;
                                if (index + 7 < current.Length &&
                                    TryParseHex(current.Substring(index, 8), out codePoint))
                                {
                                    builder.Append(char.ConvertFromUtf32(codePoint));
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
                    string nextLine = nextLineProvider == null ? null : nextLineProvider();
                    if (nextLine == null)
                    {
                        return builder.ToString();
                    }

                    builder.Append(' ');
                    current = nextLine;
                    index = 0;
                }
            }

            private static void FlushUtf8Bytes(StringBuilder builder, List<byte> pendingBytes)
            {
                if (pendingBytes.Count == 0)
                {
                    return;
                }

                byte[] data = pendingBytes.ToArray();
                pendingBytes.Clear();

                try
                {
                    builder.Append(StrictUtf8.GetString(data));
                }
                catch (DecoderFallbackException)
                {
                    for (int i = 0; i < data.Length; i++)
                    {
                        builder.Append((char)data[i]);
                    }
                }
            }

            private static bool TryParseHex(string text, out int value)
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
                while (_position < _lines.Count && _lines[_position].IsBlank)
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
