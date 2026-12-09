using System;
using System.Collections.Generic;
using System.IO;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.Parsing;
using NUnit.Framework;

namespace LocSuite.I2Migrator.Editor.Tests
{
    [TestFixture]
    public sealed class I2CsvParserTests
    {
        private static string FixturePath(string fileName)
        {
            string relative = Path.Combine(
                "Packages",
                "dev.janbures.locsuite.i2-migrator",
                "Tests",
                "Editor",
                "Fixtures",
                fileName);

            string resolved = Path.GetFullPath(relative);
            if (File.Exists(resolved))
            {
                return resolved;
            }

            string directory = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(directory))
            {
                string candidate = Path.Combine(directory, relative);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                DirectoryInfo parent = Directory.GetParent(directory);
                if (parent == null)
                {
                    break;
                }

                directory = parent.FullName;
            }

            return resolved;
        }

        private static I2SourceModel CsvModel()
        {
            return I2CsvParser.ParseFile(FixturePath("synthetic_i2_export.csv"));
        }

        private static I2SourceModel TsvModel()
        {
            return I2CsvParser.ParseFile(FixturePath("synthetic_i2_export.tsv"));
        }

        private static I2SourceModel NewModel(string name)
        {
            return new I2SourceModel { SourceName = name, SourceKind = I2SourceKind.Csv };
        }

        private static I2LanguageEntry Language(string name, string code)
        {
            return new I2LanguageEntry { Name = name, Code = code };
        }

        [Test]
        public void ParseFile_Csv_ParsesLanguages()
        {
            I2SourceModel model = CsvModel();

            Assert.That(model.Languages.Count, Is.EqualTo(3));
            Assert.That(model.Languages[0].Name, Is.EqualTo("English"));
            Assert.That(model.Languages[0].Code, Is.EqualTo("en"));
            Assert.That(model.Languages[1].Name, Is.EqualTo("Chinese (Simplified)"));
            Assert.That(model.Languages[1].Code, Is.EqualTo("zh-CN"));
            Assert.That(model.Languages[2].Name, Is.EqualTo("Japanese"));
            Assert.That(model.Languages[2].Code, Is.EqualTo("ja"));
        }

        [Test]
        public void ParseFile_Csv_ParsesTermsInOrder()
        {
            I2SourceModel model = CsvModel();

            Assert.That(model.Terms.Count, Is.EqualTo(7));
            Assert.That(model.Terms[0].Term, Is.EqualTo("UI/Menu/Play"));
            Assert.That(model.Terms[1].Term, Is.EqualTo("UI/Menu/Quit"));
            Assert.That(model.Terms[2].Term, Is.EqualTo("Dialogue/Intro"));
            Assert.That(model.Terms[3].Term, Is.EqualTo("UI/Score"));
            Assert.That(model.Terms[4].Term, Is.EqualTo("Sprites/Player"));
            Assert.That(model.Terms[5].Term, Is.EqualTo("Fonts/Heading"));
            Assert.That(model.Terms[6].Term, Is.EqualTo("BareLanguage"));
        }

        [Test]
        public void ParseFile_Csv_HandlesQuotedCommasAndEscapedQuotes()
        {
            I2SourceModel model = CsvModel();
            model.TryGetTerm("UI/Menu/Play", out I2TermEntry play);
            model.TryGetTerm("Dialogue/Intro", out I2TermEntry intro);

            Assert.That(play.Description, Is.EqualTo("Primary action, opens the level"));
            Assert.That(
                intro.Description.Replace("\r\n", "\n"),
                Is.EqualTo("Multiline greeting:\n\nSecond paragraph with a comma, and \"quoted\" words."));
        }

        [Test]
        public void ParseFile_Csv_ReadsUtf8Translations()
        {
            I2SourceModel model = CsvModel();
            model.TryGetTerm("UI/Menu/Play", out I2TermEntry play);
            model.TryGetTerm("UI/Menu/Quit", out I2TermEntry quit);
            model.TryGetTerm("Dialogue/Intro", out I2TermEntry intro);

            Assert.That(play.GetTranslation(0), Is.EqualTo("Play"));
            Assert.That(play.GetTranslation(1), Is.EqualTo("开始"));
            Assert.That(play.GetTranslation(2), Is.EqualTo("開始"));
            Assert.That(quit.GetTranslation(1), Is.EqualTo("退出"));
            Assert.That(quit.GetTranslation(2), Is.EqualTo("終了"));
            Assert.That(intro.GetTranslation(0), Is.EqualTo("Hello"));
            Assert.That(intro.GetTranslation(1), Is.EqualTo(string.Empty));
            Assert.That(intro.GetTranslation(2), Is.EqualTo("こんにちは"));
        }

        [Test]
        public void ParseFile_Csv_MapsNumericAndNamedTermTypes()
        {
            I2SourceModel model = CsvModel();
            model.TryGetTerm("Sprites/Player", out I2TermEntry sprite);
            model.TryGetTerm("Fonts/Heading", out I2TermEntry font);
            model.TryGetTerm("BareLanguage", out I2TermEntry text);

            Assert.That(sprite.TermType, Is.EqualTo(I2TermType.Sprite));
            Assert.That(font.TermType, Is.EqualTo(I2TermType.Font));
            Assert.That(text.TermType, Is.EqualTo(I2TermType.Text));
            Assert.That(model.ParseWarnings, Is.Empty);
        }

        [Test]
        public void ParseFile_Csv_SetsSourceMetadata()
        {
            string path = FixturePath("synthetic_i2_export.csv");
            I2SourceModel model = I2CsvParser.ParseFile(path);

            Assert.That(model.SourceKind, Is.EqualTo(I2SourceKind.Csv));
            Assert.That(model.SourceName, Is.EqualTo("synthetic_i2_export"));
            Assert.That(model.SourcePath, Is.EqualTo(path));

            model.TryGetTerm("UI/Menu/Play", out I2TermEntry play);
            Assert.That(play.SourceOrigin, Is.EqualTo("csv"));
            CollectionAssert.AreEqual(new byte[] { 0, 0, 0 }, play.Flags);
        }

        [Test]
        public void ParseFile_Tsv_ParsesLanguagesAndTerms()
        {
            I2SourceModel model = TsvModel();

            Assert.That(model.SourceKind, Is.EqualTo(I2SourceKind.Tsv));
            Assert.That(model.SourceName, Is.EqualTo("synthetic_i2_export"));
            Assert.That(model.Languages.Count, Is.EqualTo(3));
            Assert.That(model.Languages[1].Name, Is.EqualTo("French"));
            Assert.That(model.Languages[1].Code, Is.EqualTo("fr"));
            Assert.That(model.Languages[2].Code, Is.EqualTo("de"));
            Assert.That(model.Terms.Count, Is.EqualTo(3));

            model.TryGetTerm("UI/Tabbed", out I2TermEntry tabbed);
            Assert.That(tabbed.GetTranslation(0), Is.EqualTo("Value"));
            Assert.That(tabbed.GetTranslation(1), Is.EqualTo("Valeur"));
            Assert.That(tabbed.GetTranslation(2), Is.EqualTo("Wert"));
        }

        [Test]
        public void ParseFile_Tsv_HandlesQuotedTabsAndNewlines()
        {
            I2SourceModel model = TsvModel();
            model.TryGetTerm("Dialogue/Quoted", out I2TermEntry quoted);

            Assert.That(quoted.Description.Replace("\r\n", "\n"), Is.EqualTo("Field with a\ttool tip and\na newline"));
            Assert.That(quoted.GetTranslation(0).Replace("\r\n", "\n"), Is.EqualTo("Tabs\tand\nnewlines"));
            Assert.That(quoted.GetTranslation(1), Is.EqualTo("Guillemets « »"));
            Assert.That(quoted.GetTranslation(2), Is.EqualTo("Anführungszeichen „“"));
            Assert.That(model.ParseWarnings, Is.Empty);
        }

        [Test]
        public void ParseCsv_HandlesUtf8Bom()
        {
            string content = "\uFEFFKey,English [en]\nGreeting,Hi\n";

            I2SourceModel model = I2CsvParser.ParseCsv(content);

            Assert.That(model.Terms.Count, Is.EqualTo(1));
            Assert.That(model.Terms[0].Term, Is.EqualTo("Greeting"));
            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("Hi"));
        }

        [Test]
        public void ParseCsv_MatchesKeyHeaderCaseInsensitively()
        {
            I2SourceModel model = I2CsvParser.ParseCsv("key,English [en]\nGreeting,Hi\n");

            Assert.That(model.Terms.Count, Is.EqualTo(1));
            Assert.That(model.Terms[0].Term, Is.EqualTo("Greeting"));
        }

        [Test]
        public void ParseCsv_ThrowsFormatException_WhenKeyHeaderIsMissing()
        {
            Assert.Throws<FormatException>(() => { I2CsvParser.ParseCsv("Term,English [en]\nGreeting,Hi\n"); });
        }

        [Test]
        public void ParseCsv_ThrowsFormatException_WhenContentIsEmpty()
        {
            Assert.Throws<FormatException>(() => { I2CsvParser.ParseCsv(string.Empty); });
        }

        [Test]
        public void ParseCsv_SupportsDescriptionHeader()
        {
            I2SourceModel model = I2CsvParser.ParseCsv("Key,Description,English [en]\nGreeting,Boom,Hi\n");

            Assert.That(model.Terms[0].Description, Is.EqualTo("Boom"));
        }

        [Test]
        public void ParseCsv_PadsRaggedRowsAndWarns()
        {
            I2SourceModel model = I2CsvParser.ParseCsv("Key,English [en],Japanese [ja]\nGreeting,Hi\n");

            Assert.That(model.Terms.Count, Is.EqualTo(1));
            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("Hi"));
            Assert.That(model.Terms[0].GetTranslation(1), Is.EqualTo(string.Empty));
            Assert.That(model.ParseWarnings.Count, Is.EqualTo(1));
            StringAssert.Contains("column", model.ParseWarnings[0]);
        }

        [Test]
        public void ParseCsv_WarnsOnExtraColumns()
        {
            I2SourceModel model = I2CsvParser.ParseCsv("Key,English [en]\nGreeting,Hi,Extra\n");

            Assert.That(model.Terms.Count, Is.EqualTo(1));
            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("Hi"));
            Assert.That(model.ParseWarnings.Count, Is.EqualTo(1));
            StringAssert.Contains("extra", model.ParseWarnings[0]);
        }

        [Test]
        public void ParseCsv_SkipsEmptyLines()
        {
            I2SourceModel model = I2CsvParser.ParseCsv("Key,English [en]\n\nGreeting,Hi\n\n\nFarewell,Bye\n");

            Assert.That(model.Terms.Count, Is.EqualTo(2));
            Assert.That(model.ParseWarnings, Is.Empty);
        }

        [Test]
        public void ParseCsv_WarnsOnBareLanguageHeader()
        {
            I2SourceModel model = I2CsvParser.ParseCsv("Key,French\nGreeting,Salut\n");

            Assert.That(model.Languages.Count, Is.EqualTo(1));
            Assert.That(model.Languages[0].Name, Is.EqualTo("French"));
            Assert.That(model.Languages[0].Code, Is.EqualTo("French"));
            Assert.That(model.ParseWarnings.Count, Is.EqualTo(1));
            StringAssert.Contains("bracketed", model.ParseWarnings[0]);
        }

        [Test]
        public void ParseCsv_SupportsBracketedCodeOnlyHeader()
        {
            I2SourceModel model = I2CsvParser.ParseCsv("Key,[ja]\nGreeting,こんにちは\n");

            Assert.That(model.Languages.Count, Is.EqualTo(1));
            Assert.That(model.Languages[0].Name, Is.EqualTo("ja"));
            Assert.That(model.Languages[0].Code, Is.EqualTo("ja"));
            Assert.That(model.ParseWarnings, Is.Empty);
        }

        [Test]
        public void ParseCsv_WarnsOnUnknownTermType()
        {
            I2SourceModel model = I2CsvParser.ParseCsv("Key,Type,English [en]\nGreeting,Widget,Hi\n");

            Assert.That(model.Terms[0].TermType, Is.EqualTo(I2TermType.Text));
            Assert.That(model.ParseWarnings.Count, Is.EqualTo(1));
            StringAssert.Contains("Widget", model.ParseWarnings[0]);
        }

        [Test]
        public void ParseCsv_SkipsRowsWithEmptyKey()
        {
            I2SourceModel model = I2CsvParser.ParseCsv("Key,English [en]\n,Orphan\nGreeting,Hi\n");

            Assert.That(model.Terms.Count, Is.EqualTo(1));
            Assert.That(model.Terms[0].Term, Is.EqualTo("Greeting"));
            Assert.That(model.ParseWarnings.Count, Is.EqualTo(1));
            StringAssert.Contains("Key", model.ParseWarnings[0]);
        }

        [Test]
        public void Parse_HandlesExplicitDelimiterAndKind()
        {
            I2SourceModel model = I2CsvParser.Parse("Key\tEnglish [en]\nGreeting\tHi\n", '\t', I2SourceKind.Tsv);

            Assert.That(model.SourceKind, Is.EqualTo(I2SourceKind.Tsv));
            Assert.That(model.Terms.Count, Is.EqualTo(1));
            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("Hi"));
        }

        [Test]
        public void ParseCsv_HandlesQuotedCrLfInsideField()
        {
            I2SourceModel model = I2CsvParser.ParseCsv("Key,English [en]\nGreeting,\"Line one\r\nLine two\"\n");

            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("Line one\r\nLine two"));
        }

        [Test]
        public void ParseFile_TxtAutoDetectsTabSeparatedContent()
        {
            string path = Path.Combine(
                Path.GetTempPath(),
                "locsuite_autodetect_" + Guid.NewGuid().ToString("N") + ".txt");

            try
            {
                File.WriteAllText(path, "Key\tEnglish [en]\nGreeting\tHi\n");

                I2SourceModel model = I2CsvParser.ParseFile(path);

                Assert.That(model.SourceKind, Is.EqualTo(I2SourceKind.Tsv));
                Assert.That(model.Terms.Count, Is.EqualTo(1));
                Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("Hi"));
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        [Test]
        public void MergeFrom_AlignsLanguagesByCodeAndMergesTerms()
        {
            I2SourceModel first = NewModel("first");
            first.Languages.Add(Language("English", "en"));
            first.Languages.Add(Language("Chinese (Simplified)", "zh-CN"));
            first.Terms.Add(new I2TermEntry
            {
                Term = "Hello",
                Translations = new List<string> { "Hi", "你好" }
            });

            I2SourceModel second = NewModel("second");
            second.Languages.Add(Language("Chinese (Simplified)", "zh-cn"));
            second.Languages.Add(Language("Japanese", "ja"));
            second.Terms.Add(new I2TermEntry
            {
                Term = "Hello",
                Translations = new List<string> { string.Empty, "こんにちは" }
            });
            second.Terms.Add(new I2TermEntry
            {
                Term = "Farewell",
                Translations = new List<string> { "再见", "さようなら" }
            });

            first.MergeFrom(second);

            Assert.That(first.Languages.Count, Is.EqualTo(3));
            Assert.That(first.Languages[2].Code, Is.EqualTo("ja"));
            Assert.That(first.Terms.Count, Is.EqualTo(2));

            first.TryGetTerm("Hello", out I2TermEntry hello);
            Assert.That(hello.GetTranslation(0), Is.EqualTo("Hi"));
            Assert.That(hello.GetTranslation(1), Is.EqualTo("你好"));
            Assert.That(hello.GetTranslation(2), Is.EqualTo("こんにちは"));

            first.TryGetTerm("Farewell", out I2TermEntry farewell);
            Assert.That(farewell.GetTranslation(0), Is.EqualTo(string.Empty));
            Assert.That(farewell.GetTranslation(1), Is.EqualTo("再见"));
            Assert.That(farewell.GetTranslation(2), Is.EqualTo("さようなら"));
            Assert.That(first.ParseWarnings, Is.Empty);
        }

        [Test]
        public void MergeFrom_RecordsConflictWarningAndKeepsExistingValue()
        {
            I2SourceModel first = NewModel("first");
            first.Languages.Add(Language("English", "en"));
            first.Terms.Add(new I2TermEntry
            {
                Term = "Hello",
                Translations = new List<string> { "Hi" }
            });

            I2SourceModel second = NewModel("second");
            second.Languages.Add(Language("English", "en"));
            second.Terms.Add(new I2TermEntry
            {
                Term = "Hello",
                Translations = new List<string> { "Hey" }
            });

            first.MergeFrom(second);

            first.TryGetTerm("Hello", out I2TermEntry hello);
            Assert.That(hello.GetTranslation(0), Is.EqualTo("Hi"));
            Assert.That(first.ParseWarnings.Count, Is.EqualTo(1));
            StringAssert.Contains("conflict", first.ParseWarnings[0]);
        }

        [Test]
        public void MergeFrom_AppendsNewTermsAndKeepsSourceKind()
        {
            I2SourceModel first = NewModel("first");
            first.Languages.Add(Language("English", "en"));
            first.Terms.Add(new I2TermEntry { Term = "Hello", Translations = new List<string> { "Hi" } });

            I2SourceModel second = NewModel("second");
            second.Languages.Add(Language("English", "en"));
            second.Terms.Add(new I2TermEntry { Term = "Bye", Translations = new List<string> { "Bye" } });

            first.MergeFrom(second);

            Assert.That(first.SourceName, Is.EqualTo("first"));
            Assert.That(first.SourceKind, Is.EqualTo(I2SourceKind.Csv));
            Assert.That(first.TryGetTerm("Bye", out I2TermEntry bye), Is.True);
            Assert.That(bye.GetTranslation(0), Is.EqualTo("Bye"));
        }

        [Test]
        public void MergeFrom_ThrowsOnNullOther()
        {
            I2SourceModel model = NewModel("first");

            Assert.Throws<ArgumentNullException>(() => { model.MergeFrom(null); });
        }

        [Test]
        public void MergeFrom_PreservesTranslations_WhenNeitherSourceDeclaresLanguages()
        {
            I2SourceModel first = NewModel("first");
            first.Terms.Add(new I2TermEntry
            {
                Term = "Hello",
                Translations = new List<string> { "Hi" },
                Flags = new List<byte> { 1 }
            });

            I2SourceModel second = NewModel("second");
            second.Terms.Add(new I2TermEntry
            {
                Term = "Unmapped",
                Translations = new List<string> { "Salut" },
                Flags = new List<byte> { 0 }
            });

            first.MergeFrom(second);

            Assert.That(first.Terms.Count, Is.EqualTo(2));
            first.TryGetTerm("Unmapped", out I2TermEntry unmapped);
            Assert.That(unmapped.GetTranslation(0), Is.EqualTo("Salut"));
            CollectionAssert.AreEqual(new byte[] { 0 }, unmapped.Flags);
        }
    }

    [TestFixture]
    public sealed class MigrationOptionsTests
    {
        [Test]
        public void Defaults_MatchDocumentedMigrationPlan()
        {
            MigrationOptions options = new MigrationOptions();

            Assert.That(options.DefaultTableName, Is.EqualTo("Localization"));
            Assert.That(options.SplitStrategy, Is.EqualTo(TableSplitStrategy.TopLevelPrefix));
            Assert.That(options.CustomTableRegex, Is.EqualTo("^([^/]+)/(.+)$"));
            Assert.That(options.OutputDirectory, Is.EqualTo("Assets/Localization"));
            Assert.That(options.ConvertParametersToSmartStrings, Is.True);
            Assert.That(options.PreserveExistingEntriesOnRerun, Is.True);
            Assert.That(options.RemoveI2ComponentsAfterMigration, Is.False);
        }

        [Test]
        public void LocaleCodeOverrides_AreCaseInsensitive_AndPreseeded()
        {
            MigrationOptions options = new MigrationOptions();

            Assert.That(options.LocaleCodeOverrides.Count, Is.EqualTo(3));
            Assert.That(options.LocaleCodeOverrides["zh-cn"], Is.EqualTo("zh-Hans"));
            Assert.That(options.LocaleCodeOverrides["ZH-tw"], Is.EqualTo("zh-Hant"));
            Assert.That(options.LocaleCodeOverrides["zh-HK"], Is.EqualTo("zh-Hant-HK"));
        }
    }
}
