using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using LocSuite.I2Migrator.Editor.Model;

namespace LocSuite.I2Migrator.Editor.Parsing
{
    /// <summary>
    /// Outcome of converting one I2 translation into Unity Smart String syntax.
    /// </summary>
    public sealed class ParameterConversionResult
    {
        /// <summary>The translated text, with valid I2 parameters converted to Smart String fields.</summary>
        public string ConvertedText { get; set; } = string.Empty;

        /// <summary>True when the text uses Unity Smart String fields.</summary>
        public bool IsSmart { get; set; }

        /// <summary>Distinct field names in order of first appearance.</summary>
        public List<string> ParameterNames { get; set; } = new List<string>();

        /// <summary>Constructs that need a human decision before or after migration.</summary>
        public List<ManualReviewItem> ReviewItems { get; set; } = new List<ManualReviewItem>();
    }

    /// <summary>
    /// Converts I2 Localization parameter syntax (<c>{[PARAM]}</c>) into Unity Smart String
    /// fields (<c>{PARAM}</c>) and flags constructs that cannot be converted automatically.
    /// </summary>
    /// <remarks>
    /// Only <c>{[PARAM]}</c> is an I2 parameter; a bare <c>{name}</c> in raw I2 text is literal
    /// text and is never promoted. When any <c>{[...]}</c> construct in a term cannot be
    /// converted, the whole term is left un-promoted so a partially converted Smart String can
    /// never reach <c>SmartFormatter</c>.
    /// </remarks>
    public static class I2ParameterConverter
    {
        private static readonly Regex PluralTagPattern = new Regex(
            "\\[i2p_[^\\]]*\\]",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex GenderTagPattern = new Regex(
            "\\[i2g_[^\\]]*\\]",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex SpecializationTagPattern = new Regex(
            "\\[i2s_[^\\]]*\\]",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly char[] SmartSelectorDelimiters = new[] { ':', '(' };

        /// <summary>
        /// Converts one translation. Null or empty input returns an empty result.
        /// </summary>
        /// <param name="input">The translation text to convert.</param>
        /// <param name="termKey">Optional term key used to populate review items.</param>
        /// <param name="localeCode">Optional locale code used to populate review items.</param>
        /// <param name="sourcePath">Optional source path used to populate review items.</param>
        /// <param name="inputIsSmart">
        /// True when <paramref name="input"/> is already a Unity Smart String (for example the
        /// output of an earlier conversion pass). Existing SmartFormat syntax is preserved.
        /// </param>
        public static ParameterConversionResult Convert(
            string input,
            string termKey = null,
            string localeCode = null,
            string sourcePath = null,
            bool inputIsSmart = false)
        {
            ParameterConversionResult result = new ParameterConversionResult();
            if (string.IsNullOrEmpty(input))
            {
                result.ConvertedText = input ?? string.Empty;
                result.IsSmart = inputIsSmart;
                return result;
            }

            CollectTagReviews(input, termKey, localeCode, sourcePath, result.ReviewItems);
            return inputIsSmart
                ? ConvertSmartInput(input, termKey, localeCode, sourcePath, result)
                : ConvertRawInput(input, termKey, localeCode, sourcePath, result);
        }

        private static ParameterConversionResult ConvertRawInput(
            string input,
            string termKey,
            string localeCode,
            string sourcePath,
            ParameterConversionResult result)
        {
            List<Token> tokens = Tokenize(input, false);

            List<Token> unresolved = new List<Token>();
            List<Token> parameters = new List<Token>();
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Kind == PartKind.UnresolvedI2)
                {
                    unresolved.Add(tokens[i]);
                }
                else if (tokens[i].Kind == PartKind.I2Parameter)
                {
                    parameters.Add(tokens[i]);
                }
            }

            if (unresolved.Count > 0)
            {
                for (int i = 0; i < unresolved.Count; i++)
                {
                    Token token = unresolved[i];
                    result.ReviewItems.Add(CreateReview(
                        token.Category,
                        ManualReviewSeverity.ActionRequired,
                        sourcePath,
                        termKey,
                        localeCode,
                        token.Text,
                        token.Category == ManualReviewCategory.NestedParameter
                            ? "Rewrite the nested parameter as a single Smart String field or precompute it in code."
                            : "Replace the complex I2 parameter with a plain Smart String field name (letters, digits, underscore).",
                        token.Category == ManualReviewCategory.NestedParameter
                            ? "I2 nested parameter syntax cannot be expressed as one Unity Smart String field."
                            : "I2 parameter syntax is not compatible with Unity Smart Strings."));
                }

                if (parameters.Count > 0)
                {
                    result.ReviewItems.Add(CreateReview(
                        ManualReviewCategory.ComplexParameter,
                        ManualReviewSeverity.Warning,
                        sourcePath,
                        termKey,
                        localeCode,
                        parameters[0].Text,
                        "Resolve the flagged parameters first, then run the conversion again.",
                        "The valid parameters in this term were held back because another parameter in the same term cannot be converted; promoting this term would produce a broken Smart String."));
                }

                result.ConvertedText = input;
                result.IsSmart = false;
                return result;
            }

            if (parameters.Count == 0)
            {
                result.ConvertedText = input;
                result.IsSmart = false;
                return result;
            }

            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < tokens.Count; i++)
            {
                Token token = tokens[i];
                switch (token.Kind)
                {
                    case PartKind.I2Parameter:
                        builder.Append(token.Replacement);
                        AddParameterName(result.ParameterNames, token.Name);
                        break;

                    case PartKind.EscapedLiteral:
                        builder.Append(token.Text);
                        break;

                    case PartKind.Literal:
                        AppendEscapedRawText(builder, token.Text, termKey, localeCode, sourcePath, result);
                        break;

                    case PartKind.StrayBrace:
                        builder.Append(token.Text == "{" ? "{{" : "}}");
                        result.ReviewItems.Add(CreateReview(
                            ManualReviewCategory.ComplexParameter,
                            ManualReviewSeverity.Warning,
                            sourcePath,
                            termKey,
                            localeCode,
                            token.Text,
                            "The literal brace was escaped automatically so SmartFormat does not throw at runtime.",
                            "Unescaped single braces are invalid in Unity Smart Strings; they were escaped to '{{' or '}}'."));
                        break;

                    default:
                        builder.Append(token.Text);
                        break;
                }
            }

            result.ConvertedText = builder.ToString();
            result.IsSmart = true;
            return result;
        }

        private static ParameterConversionResult ConvertSmartInput(
            string input,
            string termKey,
            string localeCode,
            string sourcePath,
            ParameterConversionResult result)
        {
            List<Token> tokens = Tokenize(input, true);
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < tokens.Count; i++)
            {
                Token token = tokens[i];
                switch (token.Kind)
                {
                    case PartKind.I2Parameter:
                        builder.Append(token.Replacement);
                        AddParameterName(result.ParameterNames, token.Name);
                        break;

                    case PartKind.Field:
                        builder.Append(token.Text);
                        AddParameterName(result.ParameterNames, token.Name);
                        break;

                    case PartKind.UnresolvedI2:
                        builder.Append(EscapeAllBraces(token.Text));
                        result.ReviewItems.Add(CreateReview(
                            token.Category,
                            ManualReviewSeverity.ActionRequired,
                            sourcePath,
                            termKey,
                            localeCode,
                            token.Text,
                            token.Category == ManualReviewCategory.NestedParameter
                                ? "Rewrite the nested parameter as a single Smart String field or precompute it in code."
                                : "Replace the complex I2 parameter with a plain Smart String field name (letters, digits, underscore).",
                            "The construct was escaped as literal text so it cannot break SmartFormat at runtime."));
                        break;

                    case PartKind.StrayBrace:
                        builder.Append(token.Text == "{" ? "{{" : "}}");
                        result.ReviewItems.Add(CreateReview(
                            ManualReviewCategory.ComplexParameter,
                            ManualReviewSeverity.Warning,
                            sourcePath,
                            termKey,
                            localeCode,
                            token.Text,
                            "The literal brace was escaped automatically so SmartFormat does not throw at runtime.",
                            "Unescaped single braces are invalid in Unity Smart Strings; they were escaped to '{{' or '}}'."));
                        break;

                    default:
                        builder.Append(token.Text);
                        break;
                }
            }

            result.ConvertedText = builder.ToString();
            result.IsSmart = true;
            return result;
        }

        private static void AppendEscapedRawText(
            StringBuilder builder,
            string text,
            string termKey,
            string localeCode,
            string sourcePath,
            ParameterConversionResult result)
        {
            bool escapedBackslash = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\\')
                {
                    // SmartSettings.ConvertCharacterStringLiterals defaults to true, so a lone
                    // backslash would turn into a TAB (or eat the next character).
                    builder.Append("\\\\");
                    escapedBackslash = true;
                    continue;
                }

                builder.Append(c);
            }

            if (escapedBackslash)
            {
                result.ReviewItems.Add(CreateReview(
                    ManualReviewCategory.ComplexParameter,
                    ManualReviewSeverity.Warning,
                    sourcePath,
                    termKey,
                    localeCode,
                    text.Trim(),
                    "Keep the doubled backslash (or disable character literal conversion) so the text renders unchanged.",
                    "Literal backslashes were doubled because Unity Smart Strings convert character literals such as '\\t' by default."));
            }
        }

        private static string EscapeAllBraces(string text)
        {
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '{')
                {
                    builder.Append("{{");
                }
                else if (c == '}')
                {
                    builder.Append("}}");
                }
                else
                {
                    builder.Append(c);
                }
            }

            return builder.ToString();
        }

        private static List<Token> Tokenize(string input, bool inputIsSmart)
        {
            List<Token> tokens = new List<Token>();
            StringBuilder literal = new StringBuilder();
            int index = 0;

            while (index < input.Length)
            {
                char c = input[index];

                if (inputIsSmart && c == '{' && index + 1 < input.Length && input[index + 1] == '{')
                {
                    FlushLiteral(tokens, literal);
                    tokens.Add(Token.Create(PartKind.EscapedLiteral, "{{"));
                    index += 2;
                    continue;
                }

                if (inputIsSmart && c == '}' && index + 1 < input.Length && input[index + 1] == '}')
                {
                    FlushLiteral(tokens, literal);
                    tokens.Add(Token.Create(PartKind.EscapedLiteral, "}}"));
                    index += 2;
                    continue;
                }

                if (c == '{' && index + 1 < input.Length && input[index + 1] == '[')
                {
                    FlushLiteral(tokens, literal);
                    int parameterEnd = FindParameterEnd(input, index);
                    if (parameterEnd < 0)
                    {
                        bool hasNestedOpen = input.IndexOf("{[", index + 2, StringComparison.Ordinal) >= 0;
                        if (hasNestedOpen)
                        {
                            tokens.Add(Token.Create(
                                PartKind.UnresolvedI2,
                                input.Substring(index),
                                null,
                                null,
                                ManualReviewCategory.NestedParameter));
                            index = input.Length;
                            continue;
                        }

                        tokens.Add(Token.Create(PartKind.StrayBrace, "{"));
                        index++;
                        continue;
                    }

                    string inner = input.Substring(index + 2, parameterEnd - (index + 2));
                    string original = input.Substring(index, parameterEnd + 2 - index);
                    if (inner.IndexOf("{[", StringComparison.Ordinal) >= 0)
                    {
                        tokens.Add(Token.Create(
                            PartKind.UnresolvedI2,
                            original,
                            null,
                            null,
                            ManualReviewCategory.NestedParameter));
                    }
                    else if (IsValidIdentifier(inner))
                    {
                        tokens.Add(Token.Create(
                            PartKind.I2Parameter,
                            original,
                            inner,
                            "{" + inner + "}",
                            ManualReviewCategory.ComplexParameter));
                    }
                    else
                    {
                        tokens.Add(Token.Create(
                            PartKind.UnresolvedI2,
                            original,
                            null,
                            null,
                            ManualReviewCategory.ComplexParameter));
                    }

                    index = parameterEnd + 2;
                    continue;
                }

                if (c == '{')
                {
                    if (inputIsSmart)
                    {
                        int end = FindSmartPlaceholderEnd(input, index);
                        if (end > index)
                        {
                            string field = input.Substring(index, end + 1 - index);
                            string content = field.Substring(1, field.Length - 2);
                            if (IsSmartSelector(content))
                            {
                                FlushLiteral(tokens, literal);
                                tokens.Add(Token.Create(
                                    PartKind.Field,
                                    field,
                                    GetBaseParameterName(content),
                                    field,
                                    ManualReviewCategory.ComplexParameter));
                                index = end + 1;
                                continue;
                            }
                        }
                    }

                    FlushLiteral(tokens, literal);
                    tokens.Add(Token.Create(PartKind.StrayBrace, "{"));
                    index++;
                    continue;
                }

                if (c == '}')
                {
                    FlushLiteral(tokens, literal);
                    tokens.Add(Token.Create(PartKind.StrayBrace, "}"));
                    index++;
                    continue;
                }

                literal.Append(c);
                index++;
            }

            FlushLiteral(tokens, literal);
            return tokens;
        }

        private static void FlushLiteral(List<Token> tokens, StringBuilder literal)
        {
            if (literal.Length == 0)
            {
                return;
            }

            tokens.Add(Token.Create(PartKind.Literal, literal.ToString()));
            literal.Length = 0;
        }

        private static int FindSmartPlaceholderEnd(string text, int start)
        {
            int depth = 0;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length)
                {
                    i++;
                    continue;
                }

                if (c == '{')
                {
                    depth++;
                    continue;
                }

                if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        private static bool IsSmartSelector(string content)
        {
            if (string.IsNullOrEmpty(content))
            {
                return false;
            }

            int split = content.IndexOfAny(SmartSelectorDelimiters);
            string selector = split >= 0 ? content.Substring(0, split) : content;
            if (selector.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < selector.Length; i++)
            {
                char c = selector[i];
                bool allowed = (c >= 'a' && c <= 'z') ||
                               (c >= 'A' && c <= 'Z') ||
                               (c >= '0' && c <= '9') ||
                               c == '_' || c == '.' || c == '[' || c == ']' ||
                               c == ',' || c == '-';
                if (!allowed)
                {
                    return false;
                }
            }

            char first = selector[0];
            return (first >= 'a' && first <= 'z') ||
                   (first >= 'A' && first <= 'Z') ||
                   (first >= '0' && first <= '9') ||
                   first == '_';
        }

        private static string GetBaseParameterName(string content)
        {
            int split = content.IndexOfAny(SmartSelectorDelimiters);
            string selector = split >= 0 ? content.Substring(0, split) : content;
            int end = 0;
            while (end < selector.Length)
            {
                char c = selector[end];
                bool allowed = (c >= 'a' && c <= 'z') ||
                               (c >= 'A' && c <= 'Z') ||
                               (c >= '0' && c <= '9') ||
                               c == '_';
                if (!allowed)
                {
                    break;
                }

                end++;
            }

            return end > 0 ? selector.Substring(0, end) : string.Empty;
        }

        private static void CollectTagReviews(
            string input,
            string termKey,
            string localeCode,
            string sourcePath,
            List<ManualReviewItem> items)
        {
            AddTagReviews(
                input,
                PluralTagPattern,
                ManualReviewCategory.PluralRule,
                "Replace the I2 plural tag with separate terms or a Unity Smart Strings plural formatter.",
                "I2 plural rules cannot be translated into Unity Smart Strings automatically.",
                termKey,
                localeCode,
                sourcePath,
                items);

            AddTagReviews(
                input,
                GenderTagPattern,
                ManualReviewCategory.GenderRule,
                "Split the term per gender or select the gender variant in code.",
                "I2 gender rules cannot be translated into Unity Smart Strings automatically.",
                termKey,
                localeCode,
                sourcePath,
                items);

            AddTagReviews(
                input,
                SpecializationTagPattern,
                ManualReviewCategory.ComplexParameter,
                "Split the term per specialization form or convert it into explicit fields.",
                "I2 specialization tags are not supported by Unity Smart Strings.",
                termKey,
                localeCode,
                sourcePath,
                items);
        }

        private static void AddTagReviews(
            string input,
            Regex pattern,
            ManualReviewCategory category,
            string suggestedAction,
            string details,
            string termKey,
            string localeCode,
            string sourcePath,
            List<ManualReviewItem> items)
        {
            MatchCollection matches = pattern.Matches(input);
            for (int i = 0; i < matches.Count; i++)
            {
                items.Add(CreateReview(
                    category,
                    ManualReviewSeverity.ActionRequired,
                    sourcePath,
                    termKey,
                    localeCode,
                    matches[i].Value,
                    suggestedAction,
                    details));
            }
        }

        private static ManualReviewItem CreateReview(
            ManualReviewCategory category,
            ManualReviewSeverity severity,
            string sourcePath,
            string termKey,
            string localeCode,
            string originalValue,
            string suggestedAction,
            string details)
        {
            return new ManualReviewItem
            {
                Category = category,
                Severity = severity,
                SourcePath = sourcePath ?? string.Empty,
                ObjectPath = string.Empty,
                TermKey = termKey ?? string.Empty,
                LocaleCode = localeCode ?? string.Empty,
                OriginalValue = originalValue ?? string.Empty,
                SuggestedAction = suggestedAction ?? string.Empty,
                Details = details ?? string.Empty
            };
        }

        private static int FindParameterEnd(string text, int start)
        {
            int depth = 0;
            int index = start;
            while (index < text.Length - 1)
            {
                if (text[index] == '{' && text[index + 1] == '[')
                {
                    depth++;
                    index += 2;
                    continue;
                }

                if (text[index] == ']' && text[index + 1] == '}')
                {
                    depth--;
                    index += 2;
                    if (depth == 0)
                    {
                        return index - 2;
                    }

                    continue;
                }

                index++;
            }

            return -1;
        }

        private static bool IsValidIdentifier(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            char first = value[0];
            bool firstValid = (first >= 'a' && first <= 'z') ||
                              (first >= 'A' && first <= 'Z') ||
                              first == '_';
            if (!firstValid)
            {
                return false;
            }

            for (int i = 1; i < value.Length; i++)
            {
                char c = value[i];
                bool valid = (c >= 'a' && c <= 'z') ||
                             (c >= 'A' && c <= 'Z') ||
                             (c >= '0' && c <= '9') ||
                             c == '_';
                if (!valid)
                {
                    return false;
                }
            }

            return true;
        }

        private static void AddParameterName(List<string> names, string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], name, StringComparison.Ordinal))
                {
                    return;
                }
            }

            names.Add(name);
        }

        private enum PartKind
        {
            Literal = 0,
            EscapedLiteral = 1,
            Field = 2,
            I2Parameter = 3,
            UnresolvedI2 = 4,
            StrayBrace = 5
        }

        private sealed class Token
        {
            public PartKind Kind;

            public string Text;

            public string Name;

            public string Replacement;

            public ManualReviewCategory Category;

            public static Token Create(
                PartKind kind,
                string text,
                string name = null,
                string replacement = null,
                ManualReviewCategory category = ManualReviewCategory.ComplexParameter)
            {
                return new Token
                {
                    Kind = kind,
                    Text = text ?? string.Empty,
                    Name = name,
                    Replacement = replacement,
                    Category = category
                };
            }
        }
    }
}
