using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using LocSuite.I2Migrator.Editor.Model;

namespace LocSuite.I2Migrator.Editor.Scanning
{
    /// <summary>
    /// Result of scanning one C# script for I2 API usage.
    /// </summary>
    public sealed class CSharpUsageScanResult
    {
        /// <summary>Detected call sites, sorted by line number then symbol.</summary>
        public List<PlannedCSharpUsage> Usages { get; set; } = new List<PlannedCSharpUsage>();

        /// <summary>One review item per detected call site.</summary>
        public List<ManualReviewItem> ManualReviewItems { get; set; } = new List<ManualReviewItem>();

        /// <summary>Deterministic, human-readable scanner warnings.</summary>
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// Finds I2 API usage in C# source text. Comments, string literals, and character literals
    /// are blanked out first (newlines are preserved) so text that only mentions I2 in a comment
    /// or a menu label never produces a false positive.
    /// </summary>
    public static class CSharpUsageScanner
    {
        private const int MaxSnippetLength = 200;

        private static readonly Regex UsingI2LocPattern = new Regex(
            "\\busing\\s+(?:static\\s+)?I2\\.Loc\\b",
            RegexOptions.CultureInvariant);

        private static readonly Regex LocalizationManagerPattern = new Regex(
            "\\bLocalizationManager\\s*\\.\\s*([A-Za-z_][A-Za-z0-9_]*)",
            RegexOptions.CultureInvariant);

        private static readonly Regex I2LocalizePattern = new Regex(
            "\\bI2\\.Loc\\.Localize\\b",
            RegexOptions.CultureInvariant);

        private static readonly Regex ScriptLocalizationPattern = new Regex(
            "\\bScriptLocalization\\s*\\.\\s*([A-Za-z_][A-Za-z0-9_]*)",
            RegexOptions.CultureInvariant);

        private static readonly Regex SetTermPattern = new Regex(
            "\\bSetTerm\\s*\\(",
            RegexOptions.CultureInvariant);

        private static readonly Regex LocalizedStringPattern = new Regex(
            "\\bLocalizedString\\b",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// Scans C# source text. <paramref name="assetPath"/> is used for reporting only and may
        /// be <c>null</c>.
        /// </summary>
        public static CSharpUsageScanResult Scan(string sourceText, string assetPath = null)
        {
            if (sourceText == null)
            {
                throw new ArgumentNullException(nameof(sourceText));
            }

            string path = assetPath ?? string.Empty;
            CSharpUsageScanResult result = new CSharpUsageScanResult();
            if (sourceText.Length == 0)
            {
                return result;
            }

            string stripped = StripNonCode(sourceText);
            string[] originalLines = SplitLines(sourceText);
            int[] lineStarts = BuildLineStarts(stripped);

            bool hasI2Namespace = UsingI2LocPattern.IsMatch(stripped) ||
                                  stripped.IndexOf("I2.Loc.", StringComparison.Ordinal) >= 0;

            List<UsageCandidate> candidates = new List<UsageCandidate>();

            CollectMatches(
                candidates,
                UsingI2LocPattern,
                stripped,
                lineStarts,
                originalLines,
                "using I2.Loc",
                "Remove the I2 namespace import and use UnityEngine.Localization types.");

            CollectMemberMatches(
                candidates,
                LocalizationManagerPattern,
                stripped,
                lineStarts,
                originalLines,
                "LocalizationManager.",
                "Replace the LocalizationManager call with a LocalizedString reference or a StringTable lookup.");

            CollectMatches(
                candidates,
                I2LocalizePattern,
                stripped,
                lineStarts,
                originalLines,
                "I2.Loc.Localize",
                "Replace the I2 Loc.Localize component with LocalizeStringEvent or LocalizeSpriteEvent.");

            CollectMemberMatches(
                candidates,
                ScriptLocalizationPattern,
                stripped,
                lineStarts,
                originalLines,
                "ScriptLocalization.",
                "Replace the generated ScriptLocalization access with a LocalizedString reference to the matching table entry.");

            CollectMatches(
                candidates,
                SetTermPattern,
                stripped,
                lineStarts,
                originalLines,
                "SetTerm(",
                "Assign LocalizedString.TableReference and TableEntryReference instead of calling SetTerm.");

            if (hasI2Namespace)
            {
                CollectMatches(
                    candidates,
                    LocalizedStringPattern,
                    stripped,
                    lineStarts,
                    originalLines,
                    "LocalizedString",
                    "Replace the I2 LocalizedString field with UnityEngine.Localization.LocalizedString.");
            }

            candidates.Sort(CompareCandidates);
            for (int i = 0; i < candidates.Count; i++)
            {
                UsageCandidate candidate = candidates[i];
                PlannedCSharpUsage usage = new PlannedCSharpUsage
                {
                    AssetPath = path,
                    LineNumber = candidate.LineNumber,
                    Symbol = candidate.Symbol,
                    LineSnippet = candidate.Snippet,
                    Suggestion = candidate.Suggestion
                };

                result.Usages.Add(usage);
                result.ManualReviewItems.Add(new ManualReviewItem(
                    ManualReviewCategory.CSharpUsage,
                    ManualReviewSeverity.ActionRequired,
                    path,
                    "Line " + candidate.LineNumber.ToString(CultureInfo.InvariantCulture),
                    candidate.Symbol,
                    string.Empty,
                    candidate.Snippet,
                    candidate.Suggestion,
                    "I2 API usage in code cannot be migrated automatically because the replacement type " +
                    "and call signature differ."));
            }

            return result;
        }

        /// <summary>
        /// Reads and scans a C# source file.
        /// </summary>
        public static CSharpUsageScanResult ScanFile(string fullPath, string assetPath = null)
        {
            if (string.IsNullOrEmpty(fullPath))
            {
                throw new ArgumentException("A C# source file path is required.", nameof(fullPath));
            }

            string content = File.ReadAllText(fullPath);
            string reportedPath = string.IsNullOrEmpty(assetPath) ? fullPath : assetPath;
            return Scan(content, reportedPath);
        }

        private static void CollectMatches(
            List<UsageCandidate> candidates,
            Regex pattern,
            string text,
            int[] lineStarts,
            string[] originalLines,
            string symbol,
            string suggestion)
        {
            MatchCollection matches = pattern.Matches(text);
            for (int i = 0; i < matches.Count; i++)
            {
                candidates.Add(CreateCandidate(
                    matches[i],
                    lineStarts,
                    originalLines,
                    symbol,
                    suggestion));
            }
        }

        private static void CollectMemberMatches(
            List<UsageCandidate> candidates,
            Regex pattern,
            string text,
            int[] lineStarts,
            string[] originalLines,
            string symbolPrefix,
            string suggestion)
        {
            MatchCollection matches = pattern.Matches(text);
            for (int i = 0; i < matches.Count; i++)
            {
                candidates.Add(CreateCandidate(
                    matches[i],
                    lineStarts,
                    originalLines,
                    symbolPrefix + matches[i].Groups[1].Value,
                    suggestion));
            }
        }

        private static UsageCandidate CreateCandidate(
            Match match,
            int[] lineStarts,
            string[] originalLines,
            string symbol,
            string suggestion)
        {
            int lineIndex = FindLineIndex(lineStarts, match.Index);
            string snippet = lineIndex >= 0 && lineIndex < originalLines.Length
                ? BuildSnippet(originalLines[lineIndex])
                : string.Empty;

            return new UsageCandidate
            {
                LineNumber = lineIndex + 1,
                Symbol = symbol,
                Suggestion = suggestion,
                Snippet = snippet,
                Column = lineIndex >= 0 && lineIndex < lineStarts.Length
                    ? match.Index - lineStarts[lineIndex]
                    : 0
            };
        }

        private static int[] BuildLineStarts(string text)
        {
            List<int> starts = new List<int> { 0 };
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    starts.Add(i + 1);
                }
            }

            return starts.ToArray();
        }

        private static int FindLineIndex(int[] lineStarts, int offset)
        {
            if (lineStarts == null || lineStarts.Length == 0)
            {
                return 0;
            }

            int index = Array.BinarySearch(lineStarts, offset);
            if (index < 0)
            {
                index = ~index - 1;
            }

            return index < 0 ? 0 : index;
        }

        private static int CompareCandidates(UsageCandidate left, UsageCandidate right)
        {
            int compare = left.LineNumber.CompareTo(right.LineNumber);
            if (compare != 0)
            {
                return compare;
            }

            compare = left.Column.CompareTo(right.Column);
            if (compare != 0)
            {
                return compare;
            }

            return string.CompareOrdinal(left.Symbol, right.Symbol);
        }

        private static string BuildSnippet(string line)
        {
            string snippet = line == null ? string.Empty : line.Trim();
            if (snippet.Length > MaxSnippetLength)
            {
                snippet = snippet.Substring(0, MaxSnippetLength) + "...";
            }

            return snippet;
        }

        private static string[] SplitLines(string text)
        {
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            return normalized.Split('\n');
        }

        private static string StripNonCode(string source)
        {
            StringBuilder builder = new StringBuilder(source.Length);
            int index = 0;
            while (index < source.Length)
            {
                char c = source[index];

                if (c == '/' && index + 1 < source.Length && source[index + 1] == '/')
                {
                    while (index < source.Length && source[index] != '\n')
                    {
                        builder.Append(' ');
                        index++;
                    }

                    continue;
                }

                if (c == '/' && index + 1 < source.Length && source[index + 1] == '*')
                {
                    builder.Append("  ");
                    index += 2;
                    while (index < source.Length)
                    {
                        if (source[index] == '*' && index + 1 < source.Length && source[index + 1] == '/')
                        {
                            builder.Append("  ");
                            index += 2;
                            break;
                        }

                        if (source[index] == '\n')
                        {
                            builder.Append('\n');
                        }
                        else
                        {
                            builder.Append(' ');
                        }

                        index++;
                    }

                    continue;
                }

                bool verbatim = false;
                if (c == '@' && index + 1 < source.Length && (source[index + 1] == '"' || source[index + 1] == '$'))
                {
                    int probe = index + 1;
                    if (source[probe] == '$')
                    {
                        probe++;
                    }

                    if (probe < source.Length && source[probe] == '"')
                    {
                        while (index <= probe)
                        {
                            builder.Append(' ');
                            index++;
                        }

                        verbatim = true;
                    }
                }
                else if (c == '$' && index + 1 < source.Length && source[index + 1] == '"')
                {
                    index++;
                    builder.Append(' ');
                    c = '"';
                }

                if (verbatim)
                {
                    index = SkipVerbatimString(source, builder, index);
                    continue;
                }

                if (c == '"')
                {
                    index = SkipQuoted(source, builder, index, '"');
                    continue;
                }

                if (c == '\'')
                {
                    index = SkipQuoted(source, builder, index, '\'');
                    continue;
                }

                builder.Append(c);
                index++;
            }

            return builder.ToString();
        }

        private static int SkipVerbatimString(string source, StringBuilder builder, int index)
        {
            builder.Append(' ');
            index++;
            while (index < source.Length)
            {
                if (source[index] == '"')
                {
                    if (index + 1 < source.Length && source[index + 1] == '"')
                    {
                        builder.Append("  ");
                        index += 2;
                        continue;
                    }

                    builder.Append(' ');
                    index++;
                    return index;
                }

                if (source[index] == '\n')
                {
                    builder.Append('\n');
                }
                else
                {
                    builder.Append(' ');
                }

                index++;
            }

            return index;
        }

        private static int SkipQuoted(string source, StringBuilder builder, int index, char delimiter)
        {
            builder.Append(' ');
            index++;
            while (index < source.Length)
            {
                char c = source[index];
                if (c == '\\' && index + 1 < source.Length)
                {
                    builder.Append("  ");
                    index += 2;
                    continue;
                }

                if (c == delimiter)
                {
                    builder.Append(' ');
                    index++;
                    return index;
                }

                if (c == '\n')
                {
                    // A normal string or character literal cannot span lines; stop here so the
                    // newline (and therefore the line numbering) survives.
                    return index;
                }

                builder.Append(' ');
                index++;
            }

            return index;
        }

        private sealed class UsageCandidate
        {
            public int LineNumber;

            public int Column;

            public string Symbol = string.Empty;

            public string Suggestion = string.Empty;

            public string Snippet;
        }
    }
}
