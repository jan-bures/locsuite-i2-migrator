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

        /// <summary>
        /// Converts one I2 translation. Null or empty input returns an empty result.
        /// Already-converted Smart Strings are returned unchanged and reported as smart.
        /// </summary>
        public static ParameterConversionResult Convert(
            string input,
            string termKey = null,
            string localeCode = null,
            string sourcePath = null)
        {
            ParameterConversionResult result = new ParameterConversionResult();
            if (string.IsNullOrEmpty(input))
            {
                result.ConvertedText = input ?? string.Empty;
                return result;
            }

            CollectTagReviews(input, termKey, localeCode, sourcePath, result.ReviewItems);

            List<OutputPart> parts = new List<OutputPart>();
            List<string> parameterNames = new List<string>();
            bool isSmart = false;
            int index = 0;

            while (index < input.Length)
            {
                char c = input[index];

                if (c == '{')
                {
                    if (index + 1 < input.Length && input[index + 1] == '{')
                    {
                        parts.Add(OutputPart.Literal("{{"));
                        index += 2;
                        continue;
                    }

                    if (index + 1 < input.Length && input[index + 1] == '[')
                    {
                        int parameterEnd = FindParameterEnd(input, index);
                        if (parameterEnd < 0)
                        {
                            parts.Add(OutputPart.Stray("{"));
                            index++;
                            continue;
                        }

                        string inner = input.Substring(index + 2, parameterEnd - (index + 2));
                        string original = input.Substring(index, parameterEnd + 2 - index);

                        if (inner.IndexOf("{[", StringComparison.Ordinal) >= 0)
                        {
                            result.ReviewItems.Add(CreateReview(
                                ManualReviewCategory.NestedParameter,
                                ManualReviewSeverity.ActionRequired,
                                sourcePath,
                                termKey,
                                localeCode,
                                original,
                                "Rewrite the nested parameter as a single Smart String field or precompute it in code.",
                                "I2 nested parameter syntax cannot be expressed as one Unity Smart String field."));
                            parts.Add(OutputPart.Literal(original));
                        }
                        else if (IsValidIdentifier(inner))
                        {
                            parts.Add(OutputPart.Literal("{" + inner + "}"));
                            AddParameterName(parameterNames, inner);
                            isSmart = true;
                        }
                        else
                        {
                            result.ReviewItems.Add(CreateReview(
                                ManualReviewCategory.ComplexParameter,
                                ManualReviewSeverity.ActionRequired,
                                sourcePath,
                                termKey,
                                localeCode,
                                original,
                                "Replace the complex I2 parameter with a plain Smart String field name (letters, digits, underscore).",
                                "I2 parameter syntax is not compatible with Unity Smart Strings."));
                            parts.Add(OutputPart.Literal(original));
                        }

                        index = parameterEnd + 2;
                        continue;
                    }

                    int smartEnd = FindSmartFieldEnd(input, index);
                    if (smartEnd >= 0)
                    {
                        string field = input.Substring(index, smartEnd + 1 - index);
                        parts.Add(OutputPart.Literal(field));
                        string baseName = GetSmartFieldBaseName(field);
                        AddParameterName(parameterNames, baseName);
                        isSmart = true;
                        index = smartEnd + 1;
                        continue;
                    }

                    parts.Add(OutputPart.Stray("{"));
                    index++;
                    continue;
                }

                if (c == '}')
                {
                    if (index + 1 < input.Length && input[index + 1] == '}')
                    {
                        parts.Add(OutputPart.Literal("}}"));
                        index += 2;
                        continue;
                    }

                    parts.Add(OutputPart.Stray("}"));
                    index++;
                    continue;
                }

                int runStart = index;
                while (index < input.Length && input[index] != '{' && input[index] != '}')
                {
                    index++;
                }

                parts.Add(OutputPart.Literal(input.Substring(runStart, index - runStart)));
            }

            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < parts.Count; i++)
            {
                OutputPart part = parts[i];
                if (!part.IsStray)
                {
                    builder.Append(part.Text);
                    continue;
                }

                if (!isSmart)
                {
                    builder.Append(part.Text);
                    continue;
                }

                builder.Append(part.Text == "{" ? "{{" : "}}");
                result.ReviewItems.Add(CreateReview(
                    ManualReviewCategory.ComplexParameter,
                    ManualReviewSeverity.Warning,
                    sourcePath,
                    termKey,
                    localeCode,
                    part.Text,
                    "The literal brace was escaped automatically so SmartFormat does not throw at runtime.",
                    "Unescaped single braces are invalid in Unity Smart Strings; they were escaped to '{{' or '}}'."));
            }

            result.ConvertedText = builder.ToString();
            result.IsSmart = isSmart;
            result.ParameterNames = parameterNames;
            return result;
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

        private static int FindSmartFieldEnd(string text, int start)
        {
            int index = start + 1;
            while (index < text.Length && text[index] != '}' && text[index] != '{')
            {
                index++;
            }

            if (index >= text.Length || text[index] != '}')
            {
                return -1;
            }

            string content = text.Substring(start + 1, index - start - 1);
            return IsSmartFieldContent(content) ? index : -1;
        }

        private static bool IsSmartFieldContent(string content)
        {
            if (content.Length == 0)
            {
                return false;
            }

            int colon = content.IndexOf(':');
            string name = colon >= 0 ? content.Substring(0, colon) : content;
            if (!IsValidIdentifier(name) && !IsAllDigits(name))
            {
                return false;
            }

            if (colon >= 0)
            {
                string format = content.Substring(colon + 1);
                if (format.Length == 0 || format.IndexOf('{') >= 0 || format.IndexOf('}') >= 0)
                {
                    return false;
                }
            }

            return true;
        }

        private static string GetSmartFieldBaseName(string field)
        {
            if (field.Length < 2)
            {
                return string.Empty;
            }

            string content = field.Substring(1, field.Length - 2);
            int colon = content.IndexOf(':');
            return colon >= 0 ? content.Substring(0, colon) : content;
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

        private static bool IsAllDigits(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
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

        private struct OutputPart
        {
            public string Text;
            public bool IsStray;

            public static OutputPart Literal(string text)
            {
                OutputPart part;
                part.Text = text;
                part.IsStray = false;
                return part;
            }

            public static OutputPart Stray(string text)
            {
                OutputPart part;
                part.Text = text;
                part.IsStray = true;
                return part;
            }
        }
    }
}
