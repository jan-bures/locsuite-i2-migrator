using System;
using System.IO;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.Parsing;
using NUnit.Framework;

namespace LocSuite.I2Migrator.Editor.Tests
{
    [TestFixture]
    public sealed class I2YamlSourceParserTests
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

        private static string BuildYaml(string languagesBlock, string termsBlock)
        {
            return "--- !u!114 &11400000\n" +
                   "MonoBehaviour:\n" +
                   "  m_Name: TestSource\n" +
                   "  mSource:\n" +
                   "    mVersion: 0\n" +
                   "    mLanguages:\n" +
                   languagesBlock +
                   "    mTerms:\n" +
                   termsBlock;
        }

        private static string BuildYamlRaw(string sourceBody)
        {
            return "--- !u!114 &1\n" +
                   "MonoBehaviour:\n" +
                   "  m_Name: RawSource\n" +
                   "  mSource:\n" +
                   sourceBody;
        }

        private static string EnglishAndJapaneseLanguages()
        {
            return "    - Name: English\n" +
                   "      Code: en\n" +
                   "      Flags: 0\n" +
                   "    - Name: Japanese\n" +
                   "      Code: ja\n" +
                   "      Flags: 0\n";
        }

        private static string EnglishOnlyLanguages()
        {
            return "    - Name: English\n" +
                   "      Code: en\n" +
                   "      Flags: 0\n";
        }

        private static string SimpleTerm(string termKey, string termType, params string[] translations)
        {
            var builder = new System.Text.StringBuilder();
            builder.Append("    - Term: ").Append(termKey).Append('\n');
            builder.Append("      TermType: ").Append(termType).Append('\n');
            builder.Append("      Languages:\n");
            for (int i = 0; i < translations.Length; i++)
            {
                builder.Append("      - ").Append(translations[i]).Append('\n');
            }

            return builder.ToString();
        }

        [Test]
        public void ParseFile_Asset_ParsesLanguagesAndDisabledFlags()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_languages.asset"));

            Assert.That(model.Languages.Count, Is.EqualTo(4));
            Assert.That(model.Languages[0].Name, Is.EqualTo("English"));
            Assert.That(model.Languages[0].Code, Is.EqualTo("en"));
            Assert.That(model.Languages[0].Flags, Is.EqualTo(0));
            Assert.That(model.Languages[0].IsDisabled, Is.False);

            Assert.That(model.Languages[1].Name, Is.EqualTo("Japanese"));
            Assert.That(model.Languages[1].Code, Is.EqualTo("ja"));

            Assert.That(model.Languages[2].Name, Is.EqualTo("Chinese (Simplified)"));
            Assert.That(model.Languages[2].Code, Is.EqualTo("zh-CN"));
            Assert.That(model.Languages[2].Flags, Is.EqualTo(1));
            Assert.That(model.Languages[2].IsDisabled, Is.True);

            Assert.That(model.Languages[3].Name, Is.EqualTo("French"));
            Assert.That(model.Languages[3].Code, Is.EqualTo("fr"));
        }

        [Test]
        public void ParseFile_Asset_ParsesTermsInOrder()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_languages.asset"));

            Assert.That(model.Terms.Count, Is.EqualTo(7));
            Assert.That(model.Terms[0].Term, Is.EqualTo("UI/Menu/Play"));
            Assert.That(model.Terms[1].Term, Is.EqualTo("UI/Menu/Quit"));
            Assert.That(model.Terms[2].Term, Is.EqualTo("Dialogue/Greeting"));
            Assert.That(model.Terms[3].Term, Is.EqualTo("UI/HUD/Score"));
            Assert.That(model.Terms[4].Term, Is.EqualTo("Characters/Player/Sprite"));
            Assert.That(model.Terms[5].Term, Is.EqualTo("UI/Fonts/Heading"));
            Assert.That(model.Terms[6].Term, Is.EqualTo("Dialogue/AppleCount"));

            Assert.That(model.TryGetTerm("UI/HUD/Score", out I2TermEntry score), Is.True);
            Assert.That(score.Term, Is.EqualTo("UI/HUD/Score"));
            Assert.That(model.TryGetTerm("Missing/Term", out I2TermEntry missing), Is.False);
            Assert.That(missing, Is.Null);
        }

        [Test]
        public void ParseFile_Asset_DecodesUtf8ByteEscapeSequences()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_languages.asset"));
            model.TryGetTerm("UI/Menu/Play", out I2TermEntry play);
            model.TryGetTerm("Dialogue/Greeting", out I2TermEntry greeting);

            Assert.That(play.GetTranslation(0), Is.EqualTo("Play"));
            Assert.That(play.GetTranslation(1), Is.EqualTo("開始"));
            Assert.That(play.GetTranslation(2), Is.EqualTo("开始"));
            Assert.That(play.GetTranslation(3), Is.EqualTo("Jouer"));

            Assert.That(greeting.GetTranslation(1), Is.EqualTo("こんにちは"));
            Assert.That(greeting.GetTranslation(2), Is.EqualTo("你好"));
        }

        [Test]
        public void ParseFile_Asset_DecodesAccentedByteEscapes()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_languages.asset"));
            model.TryGetTerm("Dialogue/Greeting", out I2TermEntry greeting);
            model.TryGetTerm("UI/HUD/Score", out I2TermEntry score);

            Assert.That(greeting.GetTranslation(3), Is.EqualTo("Bonjour, voyageur. Bienvenue dans la vallée des anciens."));
            Assert.That(score.GetTranslation(3), Is.EqualTo("{[PLAYER_NAME]} a marqué {[SCORE]} points"));
        }

        [Test]
        public void ParseFile_Asset_FoldsMultilineScalarValues()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_languages.asset"));
            model.TryGetTerm("Dialogue/Greeting", out I2TermEntry greeting);

            Assert.That(
                greeting.GetTranslation(0),
                Is.EqualTo("Hello, traveler. Welcome to the valley of the ancients."));
        }

        [Test]
        public void ParseFile_Asset_MapsTermTypes()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_languages.asset"));
            model.TryGetTerm("Characters/Player/Sprite", out I2TermEntry sprite);
            model.TryGetTerm("UI/Fonts/Heading", out I2TermEntry heading);
            model.TryGetTerm("Dialogue/AppleCount", out I2TermEntry apple);

            Assert.That(sprite.TermType, Is.EqualTo(I2TermType.Sprite));
            Assert.That(heading.TermType, Is.EqualTo(I2TermType.Font));
            Assert.That(apple.TermType, Is.EqualTo(I2TermType.Text));
        }

        [Test]
        public void ParseFile_Asset_ParsesHexTermFlags()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_languages.asset"));
            model.TryGetTerm("Dialogue/Greeting", out I2TermEntry greeting);
            model.TryGetTerm("UI/Menu/Play", out I2TermEntry play);

            CollectionAssert.AreEqual(new byte[] { 0, 1, 0, 0 }, greeting.Flags);
            CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 0 }, play.Flags);
        }

        [Test]
        public void ParseFile_Asset_ParsesLanguagesTouch()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_languages.asset"));
            model.TryGetTerm("Dialogue/Greeting", out I2TermEntry greeting);

            Assert.That(greeting.TranslationsTouch.Count, Is.EqualTo(4));
            Assert.That(greeting.TranslationsTouch[0], Is.EqualTo("Touch to continue"));
            Assert.That(greeting.TranslationsTouch[1], Is.EqualTo(string.Empty));
            Assert.That(greeting.TranslationsTouch[3], Is.EqualTo("Touchez pour continuer"));
        }

        [Test]
        public void ParseFile_Asset_ParsesEmptyFlowArrays()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_languages.asset"));
            model.TryGetTerm("UI/Menu/Play", out I2TermEntry play);

            Assert.That(play.TranslationsTouch, Is.Empty);
        }

        [Test]
        public void ParseFile_Asset_SetsSourceMetadataAndNoWarnings()
        {
            string path = FixturePath("synthetic_i2_languages.asset");
            I2SourceModel model = I2YamlSourceParser.ParseFile(path);

            Assert.That(model.SourceKind, Is.EqualTo(I2SourceKind.YamlAsset));
            Assert.That(model.SourceName, Is.EqualTo("synthetic_i2_languages"));
            Assert.That(model.SourcePath, Is.EqualTo(path));
            Assert.That(model.ParseWarnings, Is.Empty);

            model.TryGetTerm("UI/Menu/Play", out I2TermEntry play);
            Assert.That(play.SourceOrigin, Is.EqualTo("yaml"));
            Assert.That(play.Description, Is.EqualTo("Play button label"));
        }

        [Test]
        public void ParseFile_Prefab_FindsSourceInMultiDocumentYaml()
        {
            string path = FixturePath("synthetic_i2_source.prefab");
            I2SourceModel model = I2YamlSourceParser.ParseFile(path);

            Assert.That(model.SourceKind, Is.EqualTo(I2SourceKind.YamlPrefab));
            Assert.That(model.SourceName, Is.EqualTo("synthetic_i2_source"));
            Assert.That(model.Languages.Count, Is.EqualTo(2));
            Assert.That(model.Languages[1].Name, Is.EqualTo("German"));
            Assert.That(model.Languages[1].Code, Is.EqualTo("de"));
            Assert.That(model.Terms.Count, Is.EqualTo(2));
            Assert.That(model.Terms[0].Term, Is.EqualTo("Scenes/Main/Title"));
            Assert.That(model.Terms[1].Term, Is.EqualTo("Scenes/Main/Start"));
            Assert.That(model.ParseWarnings, Is.Empty);
        }

        [Test]
        public void ParseFile_Prefab_PreservesParameterSyntax()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_source.prefab"));
            model.TryGetTerm("Scenes/Main/Title", out I2TermEntry title);

            Assert.That(title.GetTranslation(0), Is.EqualTo("Welcome to {[GAME_NAME]}"));
            Assert.That(title.GetTranslation(1), Is.EqualTo("Willkommen bei {[GAME_NAME]}"));
        }

        [Test]
        public void Parse_ThrowsFormatException_WhenNoSourceBlockIsPresent()
        {
            const string content = "--- !u!114 &1\nMonoBehaviour:\n  m_Name: NothingHere\n  m_SomeField: 1\n";

            Assert.Throws<FormatException>(() => { I2YamlSourceParser.Parse(content); });
        }

        [Test]
        public void Parse_ThrowsFormatException_WhenSourceHasNoLanguagesOrTerms()
        {
            const string content = "--- !u!114 &1\nMonoBehaviour:\n  mSource:\n    mVersion: 0\n";

            Assert.Throws<FormatException>(() => { I2YamlSourceParser.Parse(content); });
        }

        [Test]
        public void Parse_ThrowsArgumentNullException_WhenContentIsNull()
        {
            Assert.Throws<ArgumentNullException>(() => { I2YamlSourceParser.Parse(null); });
        }

        [Test]
        public void Parse_DuplicateTerms_MergesAndWarnsDeterministically()
        {
            string yaml = BuildYaml(
                EnglishOnlyLanguages(),
                "    - Term: Duplicated\n" +
                "      TermType: 0\n" +
                "      Description: First wins\n" +
                "      Languages:\n" +
                "      - First\n" +
                "    - Term: Duplicated\n" +
                "      TermType: 0\n" +
                "      Languages:\n" +
                "      - Second\n");

            I2SourceModel model = I2YamlSourceParser.Parse(yaml);

            Assert.That(model.Terms.Count, Is.EqualTo(1));
            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("First"));
            Assert.That(model.Terms[0].Description, Is.EqualTo("First wins"));
            Assert.That(model.ParseWarnings.Count, Is.EqualTo(2));
            StringAssert.Contains("Duplicate term 'Duplicated'", model.ParseWarnings[0]);
            StringAssert.Contains("conflicting translations", model.ParseWarnings[1]);
        }

        [Test]
        public void Parse_HandlesBomAndCrlfLineEndings()
        {
            string yaml = BuildYaml(EnglishOnlyLanguages(), SimpleTerm("Line/Endings", "0", "Value"));
            string content = "\uFEFF" + yaml.Replace("\n", "\r\n");

            I2SourceModel model = I2YamlSourceParser.Parse(content);

            Assert.That(model.Languages.Count, Is.EqualTo(1));
            Assert.That(model.Terms.Count, Is.EqualTo(1));
            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("Value"));
        }

        [Test]
        public void Parse_MapsTermTypeNamesAndFallsBackForUnknownValues()
        {
            string terms =
                "    - Term: NumericSprite\n" +
                "      TermType: 5\n" +
                "      Languages:\n" +
                "      - A\n" +
                "    - Term: NamedAudio\n" +
                "      TermType: AudioClip\n" +
                "      Languages:\n" +
                "      - A\n" +
                "    - Term: UnknownType\n" +
                "      TermType: 99\n" +
                "      Languages:\n" +
                "      - A\n";

            I2SourceModel model = I2YamlSourceParser.Parse(BuildYaml(EnglishOnlyLanguages(), terms));

            model.TryGetTerm("NumericSprite", out I2TermEntry sprite);
            model.TryGetTerm("NamedAudio", out I2TermEntry audio);
            model.TryGetTerm("UnknownType", out I2TermEntry unknown);

            Assert.That(sprite.TermType, Is.EqualTo(I2TermType.Sprite));
            Assert.That(audio.TermType, Is.EqualTo(I2TermType.AudioClip));
            Assert.That(unknown.TermType, Is.EqualTo(I2TermType.Text));
            Assert.That(model.ParseWarnings.Count, Is.EqualTo(1));
            StringAssert.Contains("TermType", model.ParseWarnings[0]);
        }

        [Test]
        public void Parse_ParsesSequenceBasedTermFlags()
        {
            string terms =
                "    - Term: Flagged\n" +
                "      TermType: 0\n" +
                "      Languages:\n" +
                "      - A\n" +
                "      - B\n" +
                "      Flags:\n" +
                "      - 0\n" +
                "      - 1\n";

            I2SourceModel model = I2YamlSourceParser.Parse(BuildYaml(EnglishAndJapaneseLanguages(), terms));

            CollectionAssert.AreEqual(new byte[] { 0, 1 }, model.Terms[0].Flags);
        }

        [Test]
        public void Parse_PadsTermFlagsToLanguageCount()
        {
            string terms =
                "    - Term: ShortFlags\n" +
                "      TermType: 0\n" +
                "      Languages:\n" +
                "      - A\n" +
                "      - B\n" +
                "      Flags: 00\n";

            I2SourceModel model = I2YamlSourceParser.Parse(BuildYaml(EnglishAndJapaneseLanguages(), terms));

            CollectionAssert.AreEqual(new byte[] { 0, 0 }, model.Terms[0].Flags);
        }

        [Test]
        public void Parse_DecodesSingleQuotedScalars()
        {
            string terms =
                "    - Term: Quoted\n" +
                "      TermType: 0\n" +
                "      Languages:\n" +
                "      - 'It''s fine, isn''t it?'\n";

            I2SourceModel model = I2YamlSourceParser.Parse(BuildYaml(EnglishOnlyLanguages(), terms));

            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("It's fine, isn't it?"));
        }

        [Test]
        public void Parse_DecodesDoubleQuotedEscapes()
        {
            string terms =
                "    - Term: Escapes\n" +
                "      TermType: 0\n" +
                "      Languages:\n" +
                "      - \"Line1\\nLine2\\tTabbed \\\"quoted\\\" \\\\ backslash\\/slash\"\n";

            I2SourceModel model = I2YamlSourceParser.Parse(BuildYaml(EnglishOnlyLanguages(), terms));

            Assert.That(
                model.Terms[0].GetTranslation(0),
                Is.EqualTo("Line1\nLine2\tTabbed \"quoted\" \\ backslash/slash"));
        }

        [Test]
        public void Parse_DecodesUnicodeEscapes()
        {
            string terms =
                "    - Term: Unicode\n" +
                "      TermType: 0\n" +
                "      Languages:\n" +
                "      - \"Caf\\u00e9 \\u65e5\\u672c\\u8a9e\"\n";

            I2SourceModel model = I2YamlSourceParser.Parse(BuildYaml(EnglishOnlyLanguages(), terms));

            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("Café 日本語"));
        }

        [Test]
        public void Parse_DecodesMixedUtf8ByteRuns()
        {
            string terms =
                "    - Term: Bytes\n" +
                "      TermType: 0\n" +
                "      Languages:\n" +
                "      - \"\\xC3\\xA9t\\xC3\\xA9 \\xE3\\x81\\x82\"\n";

            I2SourceModel model = I2YamlSourceParser.Parse(BuildYaml(EnglishOnlyLanguages(), terms));

            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("été あ"));
        }

        [Test]
        public void Parse_FoldsUnquotedScalarsWithBlankLines()
        {
            string terms =
                "    - Term: Folded\n" +
                "      TermType: 0\n" +
                "      Languages:\n" +
                "      - First line\n" +
                "        second line\n" +
                "\n" +
                "        third paragraph\n";

            I2SourceModel model = I2YamlSourceParser.Parse(BuildYaml(EnglishOnlyLanguages(), terms));

            Assert.That(
                model.Terms[0].GetTranslation(0),
                Is.EqualTo("First line second line\nthird paragraph"));
        }

        [Test]
        public void Parse_PadsMissingTranslations()
        {
            string terms = SimpleTerm("Pad/Me", "0", "OnlyEnglish");

            I2SourceModel model = I2YamlSourceParser.Parse(BuildYaml(EnglishAndJapaneseLanguages(), terms));

            Assert.That(model.Terms[0].Translations.Count, Is.EqualTo(2));
            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("OnlyEnglish"));
            Assert.That(model.Terms[0].GetTranslation(1), Is.EqualTo(string.Empty));
        }

        [Test]
        public void Parse_WarnsAndTrimsExtraTranslations()
        {
            string terms = SimpleTerm("Too/Many", "0", "One", "Two", "Three");

            I2SourceModel model = I2YamlSourceParser.Parse(BuildYaml(EnglishOnlyLanguages(), terms));

            Assert.That(model.Terms[0].Translations.Count, Is.EqualTo(1));
            Assert.That(model.Terms[0].GetTranslation(0), Is.EqualTo("One"));
            Assert.That(model.ParseWarnings.Count, Is.EqualTo(1));
            StringAssert.Contains("translations", model.ParseWarnings[0]);
        }

        [Test]
        public void Parse_UsesKindHintWhenPathIsMissing()
        {
            string yaml = BuildYaml(EnglishOnlyLanguages(), SimpleTerm("Hinted", "0", "Value"));

            I2SourceModel model = I2YamlSourceParser.Parse(yaml, null, I2SourceKind.YamlPrefab);

            Assert.That(model.SourceKind, Is.EqualTo(I2SourceKind.YamlPrefab));
            Assert.That(model.SourceName, Is.EqualTo("I2Source"));
            Assert.That(model.SourcePath, Is.EqualTo(string.Empty));
        }

        [Test]
        public void Parse_HandlesEmptyFlowLanguageAndTermLists()
        {
            I2SourceModel model = I2YamlSourceParser.Parse(BuildYamlRaw("    mLanguages: []\n    mTerms: []\n"));

            Assert.That(model.Languages, Is.Empty);
            Assert.That(model.Terms, Is.Empty);
        }

        [Test]
        public void GetTranslation_ReturnsNullForOutOfRangeIndexes()
        {
            I2SourceModel model = I2YamlSourceParser.ParseFile(FixturePath("synthetic_i2_languages.asset"));
            model.TryGetTerm("UI/Menu/Play", out I2TermEntry play);

            Assert.That(play.GetTranslation(-1), Is.Null);
            Assert.That(play.GetTranslation(4), Is.Null);
            Assert.That(play.GetTranslation(1000), Is.Null);
        }

        [Test]
        public void ParseFile_ThrowsFileNotFound_ForMissingFile()
        {
            string missing = Path.Combine(Path.GetTempPath(), "locsuite_missing_" + Guid.NewGuid().ToString("N") + ".asset");

            Assert.Throws<FileNotFoundException>(() => { I2YamlSourceParser.ParseFile(missing); });
        }
    }
}
