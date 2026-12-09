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
        /// Parses delimited content. Quoted fields may contain the delimiter, CRLF/LF,
        /// and doubled quotes (<c>""</c>).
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

            List<List<string>> records = Tokenize(content, delimiter);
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
                Match match = LanguageHeaderPattern.Match(headerText);
                if (match.Success)
                {
                    name = match.Groups["name"].Value.Trim();
                    code = match.Groups["code"].Value.Trim();
                    if (name.Length == 0)
                    {
                        name = code;
                    }
                }
                else
                {
                    name = headerText;
                    code = headerText;
                    model.ParseWarnings.Add(
                        "Language column '" + headerText +
                        "' has no bracketed code; the header text was used as both name and code.");
                }

                if (HasLanguageCode(model.Languages, code))
                {
                    model.ParseWarnings.Add(
                        "Language column '" + headerText + "' repeats the code '" + code +
                        "' and was ignored.");
                    continue;
                }

                model.Languages.Add(new I2LanguageEntry
                {
                    Name = name,
                    Code = code
                });
                languageColumns.Add(i);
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

                I2TermType termType = ParseTermType(Cell(row, typeIndex), key, model);
                string description = Cell(row, descriptionIndex);

                I2TermEntry entry;
                if (termByKey.TryGetValue(key, out entry))
                {
                    model.ParseWarnings.Add(
                        "Duplicate term '" + key + "' at row " + rowNumber +
                        " was merged into the first occurrence.");
                    if (entry.TermType == I2TermType.Text && termType != I2TermType.Text)
                    {
                        entry.TermType = termType;
                    }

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
                        Description = description,
                        SourceOrigin = kind == I2SourceKind.Tsv ? "tsv" : "csv"
                    };
                    termByKey[key] = entry;
                    model.Terms.Add(entry);
                }

                for (int i = 0; i < languageColumns.Count; i++)
                {
                    string value = Cell(row, languageColumns[i]);
                    if (i >= entry.Translations.Count)
                    {
                        entry.Translations.Add(value);
                        entry.Flags.Add(0);
                        continue;
                    }

                    string current = entry.Translations[i];
                    if (string.IsNullOrEmpty(current))
                    {
                        entry.Translations[i] = value;
                    }
                    else if (!string.IsNullOrEmpty(value) &&
                             !string.Equals(current, value, StringComparison.Ordinal))
                    {
                        model.ParseWarnings.Add(
                            "Duplicate term '" + key + "' has conflicting translations for language '" +
                            model.Languages[i].Code + "'; the first value was kept.");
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

        private static List<List<string>> Tokenize(string content, char delimiter)
        {
            List<List<string>> records = new List<List<string>>();
            StringBuilder field = new StringBuilder();
            List<string> record = new List<string>();
            bool inQuotes = false;
            bool fieldWasQuoted = false;
            bool recordHasContent = false;
            int index = 0;

            if (content.Length > 0 && content[0] == '\uFEFF')
            {
                index = 1;
            }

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
                        index++;
                        continue;
                    }

                    field.Append(c);
                    index++;
                    continue;
                }

                if (c == '"' && field.Length == 0 && !fieldWasQuoted)
                {
                    inQuotes = true;
                    fieldWasQuoted = true;
                    recordHasContent = true;
                    index++;
                    continue;
                }

                if (c == delimiter)
                {
                    record.Add(field.ToString());
                    field.Length = 0;
                    fieldWasQuoted = false;
                    recordHasContent = true;
                    index++;
                    continue;
                }

                if (c == '\r' || c == '\n')
                {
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
                    recordHasContent = false;
                    continue;
                }

                field.Append(c);
                recordHasContent = true;
                index++;
            }

            if (field.Length > 0 || record.Count > 0 || fieldWasQuoted)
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

        private static bool HasLanguageCode(List<I2LanguageEntry> languages, string code)
        {
            for (int i = 0; i < languages.Count; i++)
            {
                I2LanguageEntry language = languages[i];
                if (language != null && string.Equals(language.Code, code, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static I2TermType ParseTermType(string rawValue, string termKey, I2SourceModel model)
        {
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
                if (Enum.IsDefined(typeof(I2TermType), numeric))
                {
                    return (I2TermType)numeric;
                }

                model.ParseWarnings.Add(
                    "Term '" + termKey + "' has an unknown Type value '" + trimmed +
                    "'; the type defaulted to Text.");
                return I2TermType.Text;
            }

            I2TermType namedType;
            if (Enum.TryParse(trimmed, true, out namedType))
            {
                return namedType;
            }

            model.ParseWarnings.Add(
                "Term '" + termKey + "' has an unrecognized Type value '" + trimmed +
                "'; the type defaulted to Text.");
            return I2TermType.Text;
        }
    }
}
