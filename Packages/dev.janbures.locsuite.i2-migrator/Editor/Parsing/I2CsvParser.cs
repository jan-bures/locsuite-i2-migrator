using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using LocSuite.I2Migrator.Editor.Model;

namespace LocSuite.I2Migrator.Editor.Parsing
{
    /// <summary>
    /// Clean-room RFC-4180 CSV and TSV parser for I2 Localization exports
    /// (including Google Sheets style exports).
    /// </summary>
    public static class I2CsvParser
    {
        private static readonly Regex LanguageHeaderPattern = new Regex(
            "^(?<name>.*?)\\s*\\[(?<code>[^\\]]+)\\]\\s*$",
            RegexOptions.CultureInvariant);

        /// <summary>Parses comma-separated content with a required <c>Key</c> header column.</summary>
        public static I2SourceModel ParseCsv(string content, string sourcePath = null)
        {
            return Parse(content, ',', I2SourceKind.Csv, sourcePath);
        }

        /// <summary>Parses tab-separated content with a required <c>Key</c> header column.</summary>
        public static I2SourceModel ParseTsv(string content, string sourcePath = null)
        {
            return Parse(content, '\t', I2SourceKind.Tsv, sourcePath);
        }

        /// <summary>
        /// Reads a .csv, .tsv, or .txt export and chooses its delimiter from the extension.
        /// Plain .txt exports produced by spreadsheet tools are tab-separated.
        /// </summary>
        public static I2SourceModel ParseFromFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("A CSV/TSV source file path is required.", nameof(filePath));
            }

            string content = File.ReadAllText(filePath);
            string extension = Path.GetExtension(filePath);
            if (string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase))
            {
                return ParseCsv(content, filePath);
            }

            return ParseTsv(content, filePath);
        }

        /// <summary>
        /// Parses delimited content. Quoted fields may contain the delimiter, CRLF/LF,
        /// and doubled quotes (<c>""</c>). Unterminated quoted fields and characters that
        /// follow a closing quote are rejected instead of being silently repaired.
        /// </summary>
        public static I2SourceModel Parse(
            string content,
            char delimiter,
            I2SourceKind kind,
            string sourcePath = null)
        {
            if (content == null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            I2SourceModel model = new I2SourceModel
            {
                SourceName = DeriveSourceName(sourcePath, kind),
                SourcePath = sourcePath ?? string.Empty,
                SourceKind = kind
            };

            List<List<string>> records = Tokenize(content, delimiter, FormatName(kind));
            if (records.Count == 0)
            {
                throw new FormatException(
                    "The CSV/TSV content is empty; a header row with a 'Key' column is required.");
            }

            List<string> header = records[0];
            int keyIndex = FindColumn(header, "Key");
            if (keyIndex < 0)
            {
                throw new FormatException("The CSV/TSV header does not contain a required 'Key' column.");
            }

            int typeIndex = FindColumn(header, "Type");
            int descriptionIndex = FindColumn(header, "Desc");
            if (descriptionIndex < 0)
            {
                descriptionIndex = FindColumn(header, "Description");
            }

            List<int> languageColumns = new List<int>();
            List<int> languageIndexByColumn = new List<int>();
            for (int i = 0; i < header.Count; i++)
            {
                if (i == keyIndex || i == typeIndex || i == descriptionIndex)
                {
                    continue;
                }

                string headerText = (header[i] ?? string.Empty).Trim();
                if (headerText.Length == 0)
                {
                    model.ParseWarnings.Add("Column " + (i + 1) + " has an empty header and was ignored.");
                    continue;
                }

                string name;
                string code;
                bool hasExplicitCode;
                Match match = LanguageHeaderPattern.Match(headerText);
                if (match.Success)
                {
                    name = match.Groups["name"].Value.Trim();
                    code = match.Groups["code"].Value.Trim();
                    hasExplicitCode = code.Length > 0;
                    if (name.Length == 0)
                    {
                        name = code;
                    }

                    if (!hasExplicitCode)
                    {
                        model.ParseWarnings.Add(
                            "Language column '" + headerText + "' has an empty language code; " +
                            "the column was matched by its name only.");
                    }
                }
                else
                {
                    name = headerText;
                    code = string.Empty;
                    hasExplicitCode = false;
                    model.ParseWarnings.Add(
                        "Language column '" + headerText +
                        "' has no bracketed code; the header text was used as the language name " +
                        "and the code is empty.");
                }

                if (name.Length == 0)
                {
                    model.ParseWarnings.Add("Column " + (i + 1) + " has an empty language name and was ignored.");
                    continue;
                }

                int existingIndex = FindLanguageIndex(model.Languages, name, code);
                if (existingIndex >= 0)
                {
                    model.ParseWarnings.Add(
                        "Language column '" + headerText + "' repeats the code '" + code +
                        "' of an earlier column and was merged into that column.");
                    languageColumns.Add(i);
                    languageIndexByColumn.Add(existingIndex);
                    continue;
                }

                model.Languages.Add(new I2LanguageEntry
                {
                    Name = name,
                    Code = code,
                    HasExplicitCode = hasExplicitCode
                });
                languageColumns.Add(i);
                languageIndexByColumn.Add(model.Languages.Count - 1);
            }

            if (languageColumns.Count == 0)
            {
                model.ParseWarnings.Add("No language columns were found in the CSV/TSV header.");
            }

            Dictionary<string, I2TermEntry> termByKey = new Dictionary<string, I2TermEntry>(StringComparer.Ordinal);
            for (int r = 1; r < records.Count; r++)
            {
                List<string> row = records[r];
                int rowNumber = r + 1;
                if (row.Count < header.Count)
                {
                    model.ParseWarnings.Add(
                        "Row " + rowNumber + " has " + row.Count + " columns but the header has " +
                        header.Count + "; missing columns were padded with empty values.");
                    while (row.Count < header.Count)
                    {
                        row.Add(string.Empty);
                    }
                }
                else if (row.Count > header.Count)
                {
                    model.ParseWarnings.Add(
                        "Row " + rowNumber + " has " + row.Count + " columns but the header has " +
                        header.Count + "; the extra columns were ignored.");
                    row.RemoveRange(header.Count, row.Count - header.Count);
                }

                string key = Cell(row, keyIndex);
                if (key.Length == 0)
                {
                    if (HasAnyContent(row))
                    {
                        model.ParseWarnings.Add("Row " + rowNumber + " has an empty Key and was skipped.");
                    }

                    continue;
                }

                bool hasExplicitTermType;
                I2TermType termType = ParseTermType(
                    Cell(row, typeIndex),
                    key,
                    model,
                    out hasExplicitTermType);
                string description = Cell(row, descriptionIndex);

                I2TermEntry entry;
                if (termByKey.TryGetValue(key, out entry))
                {
                    model.ParseWarnings.Add(
                        "Duplicate term '" + key + "' at row " + rowNumber +
                        " was merged into the first occurrence.");
                    MergeTermType(entry, termType, hasExplicitTermType, model);
                    if (string.IsNullOrEmpty(entry.Description) && description.Length > 0)
                    {
                        entry.Description = description;
                    }
                }
                else
                {
                    entry = new I2TermEntry
                    {
                        Term = key,
                        TermType = termType,
                        HasExplicitTermType = hasExplicitTermType,
                        Description = description,
                        SourceOrigin = kind == I2SourceKind.Tsv ? "tsv" : "csv"
                    };
                    termByKey[key] = entry;
                    model.Terms.Add(entry);
                }

                for (int i = 0; i < languageColumns.Count; i++)
                {
                    int languageIndex = languageIndexByColumn[i];
                    while (entry.Translations.Count <= languageIndex)
                    {
                        entry.Translations.Add(string.Empty);
                        entry.Flags.Add(0);
                    }

                    string value = Cell(row, languageColumns[i]);
                    string current = entry.Translations[languageIndex];
                    if (string.IsNullOrEmpty(current))
                    {
                        entry.Translations[languageIndex] = value;
                    }
                    else if (!string.IsNullOrEmpty(value) &&
                             !string.Equals(current, value, StringComparison.Ordinal))
                    {
                        model.ParseWarnings.Add(
                            "Duplicate term '" + key + "' has conflicting translations for language '" +
                            DescribeLanguage(model.Languages[languageIndex]) +
                            "'; the first value was kept.");
                    }
                }
            }

            return model;
        }

        /// <summary>
        /// Reads a CSV or TSV export. The extension decides the format; .txt files and
        /// unknown extensions fall back to counting the first line's tabs and commas.
        /// </summary>
        public static I2SourceModel ParseFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("A source file path is required.", nameof(filePath));
            }

            string content = File.ReadAllText(filePath);
            string extension = Path.GetExtension(filePath);

            if (string.Equals(extension, ".tsv", StringComparison.OrdinalIgnoreCase))
            {
                return ParseTsv(content, filePath);
            }

            if (string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase))
            {
                return ParseCsv(content, filePath);
            }

            return LooksTabSeparated(content)
                ? ParseTsv(content, filePath)
                : ParseCsv(content, filePath);
        }

        private static string DeriveSourceName(string sourcePath, I2SourceKind kind)
        {
            if (!string.IsNullOrEmpty(sourcePath))
            {
                string name = Path.GetFileNameWithoutExtension(sourcePath);
                if (!string.IsNullOrEmpty(name))
                {
                    return name;
                }
            }

            return kind == I2SourceKind.Tsv ? "I2TsvExport" : "I2CsvExport";
        }

        private static string FormatName(I2SourceKind kind)
        {
            return kind == I2SourceKind.Tsv ? "TSV" : "CSV";
        }

        private static bool LooksTabSeparated(string content)
        {
            int start = content.Length > 0 && content[0] == '\uFEFF' ? 1 : 0;
            int end = content.IndexOf('\n', start);
            if (end < 0)
            {
                end = content.Length;
            }

            int tabs = 0;
            int commas = 0;
            for (int i = start; i < end; i++)
            {
                if (content[i] == '\t')
                {
                    tabs++;
                }
                else if (content[i] == ',')
                {
                    commas++;
                }
            }

            return tabs > commas;
        }

        private static List<List<string>> Tokenize(string content, char delimiter, string formatName)
        {
            List<List<string>> records = new List<List<string>>();
            StringBuilder field = new StringBuilder();
            List<string> record = new List<string>();
            bool inQuotes = false;
            bool afterClosingQuote = false;
            bool fieldWasQuoted = false;
            bool recordHasContent = false;
            int index = content.Length > 0 && content[0] == '\uFEFF' ? 1 : 0;
            int recordNumber = 1;
            int fieldNumber = 1;
            int lineNumber = 1;
            int quoteRecord = 1;
            int quoteField = 1;
            int quoteLine = 1;

            while (index < content.Length)
            {
                char c = content[index];

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (index + 1 < content.Length && content[index + 1] == '"')
                        {
                            field.Append('"');
                            index += 2;
                            continue;
                        }

                        inQuotes = false;
                        afterClosingQuote = true;
                        index++;
                        continue;
                    }

                    if (c == '\r')
                    {
                        lineNumber++;
                        field.Append(c);
                        index++;
                        if (index < content.Length && content[index] == '\n')
                        {
                            field.Append('\n');
                            index++;
                        }

                        continue;
                    }

                    if (c == '\n')
                    {
                        lineNumber++;
                    }

                    field.Append(c);
                    index++;
                    continue;
                }

                bool endsRecord = c == '\r' || c == '\n';

                if (afterClosingQuote)
                {
                    if (c == delimiter)
                    {
                        record.Add(field.ToString());
                        field.Length = 0;
                        fieldWasQuoted = false;
                        afterClosingQuote = false;
                        recordHasContent = true;
                        fieldNumber++;
                        index++;
                        continue;
                    }

                    if (!endsRecord)
                    {
                        throw new FormatException(
                            "Malformed " + formatName + " at record " + recordNumber + ", field " +
                            fieldNumber + ": unexpected character '" + c +
                            "' after the closing quote of a quoted field. " +
                            "Escape embedded quotes as \"\" and separate fields with the delimiter.");
                    }
                }
                else if (c == '"' && field.Length == 0 && !fieldWasQuoted)
                {
                    inQuotes = true;
                    fieldWasQuoted = true;
                    recordHasContent = true;
                    quoteRecord = recordNumber;
                    quoteField = fieldNumber;
                    quoteLine = lineNumber;
                    index++;
                    continue;
                }
                else if (c == delimiter)
                {
                    record.Add(field.ToString());
                    field.Length = 0;
                    fieldWasQuoted = false;
                    recordHasContent = true;
                    fieldNumber++;
                    index++;
                    continue;
                }
                else if (!endsRecord)
                {
                    field.Append(c);
                    recordHasContent = true;
                    index++;
                    continue;
                }

                if (c == '\r' && index + 1 < content.Length && content[index + 1] == '\n')
                {
                    index++;
                }

                index++;
                record.Add(field.ToString());
                field.Length = 0;

                if (record.Count == 1 && record[0].Length == 0 && !fieldWasQuoted && !recordHasContent)
                {
                    record.Clear();
                }
                else
                {
                    records.Add(record);
                    record = new List<string>();
                }

                fieldWasQuoted = false;
                afterClosingQuote = false;
                recordHasContent = false;
                fieldNumber = 1;
                recordNumber++;
                lineNumber++;
            }

            if (inQuotes)
            {
                throw new FormatException(
                    "Malformed " + formatName + " at record " + quoteRecord + ", field " + quoteField +
                    " (opening quote at line " + quoteLine +
                    "): the quoted field is not terminated. Add the missing closing quote.");
            }

            if (field.Length > 0 || record.Count > 0 || fieldWasQuoted || afterClosingQuote)
            {
                record.Add(field.ToString());
                if (!(record.Count == 1 && record[0].Length == 0 && !fieldWasQuoted))
                {
                    records.Add(record);
                }
            }

            return records;
        }

        private static int FindColumn(List<string> header, string name)
        {
            for (int i = 0; i < header.Count; i++)
            {
                string value = header[i];
                if (value != null && string.Equals(value.Trim(), name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }

        private static string Cell(List<string> row, int index)
        {
            if (index < 0 || index >= row.Count)
            {
                return string.Empty;
            }

            return row[index] ?? string.Empty;
        }

        private static bool HasAnyContent(List<string> row)
        {
            for (int i = 0; i < row.Count; i++)
            {
                if (!string.IsNullOrEmpty(row[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static int FindLanguageIndex(List<I2LanguageEntry> languages, string name, string code)
        {
            bool hasCode = !string.IsNullOrEmpty(code);
            if (hasCode)
            {
                for (int i = 0; i < languages.Count; i++)
                {
                    I2LanguageEntry language = languages[i];
                    if (language != null &&
                        !string.IsNullOrEmpty(language.Code) &&
                        string.Equals(language.Code, code, StringComparison.OrdinalIgnoreCase))
                    {
                        return i;
                    }
                }

                return -1;
            }

            if (string.IsNullOrEmpty(name))
            {
                return -1;
            }

            for (int i = 0; i < languages.Count; i++)
            {
                I2LanguageEntry language = languages[i];
                if (language != null &&
                    string.IsNullOrEmpty(language.Code) &&
                    !string.IsNullOrEmpty(language.Name) &&
                    string.Equals(language.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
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

        private static void MergeTermType(
            I2TermEntry existing,
            I2TermType incoming,
            bool incomingIsExplicit,
            I2SourceModel model)
        {
            if (!existing.HasExplicitTermType && incomingIsExplicit)
            {
                existing.TermType = incoming;
                existing.HasExplicitTermType = true;
                return;
            }

            if (existing.HasExplicitTermType && incomingIsExplicit && existing.TermType != incoming)
            {
                model.ParseWarnings.Add(
                    "Duplicate term '" + existing.Term +
                    "' has conflicting term types; the first value was kept.");
            }
        }

        /// <summary>
        /// Parses an I2 <c>Type</c> column. Numeric values must map to a defined
        /// <see cref="I2TermType"/>; textual values must be a single exact enum name. Values such
        /// as <c>Font,Texture</c> are rejected instead of being interpreted as an enum flag
        /// combination.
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
                    "Term '" + termKey + "' has an unknown Type value '" + trimmed +
                    "'; the type defaulted to Text.");
                return I2TermType.Text;
            }

            if (trimmed.IndexOf(',') >= 0 || ContainsWhitespace(trimmed))
            {
                model.ParseWarnings.Add(
                    "Term '" + termKey + "' has an unsupported Type value '" + trimmed +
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
                "Term '" + termKey + "' has an unrecognized Type value '" + trimmed +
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
    }
}
