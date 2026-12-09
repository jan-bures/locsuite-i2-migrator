using System.Linq;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.Parsing;
using NUnit.Framework;

namespace LocSuite.I2Migrator.Editor.Tests
{
    [TestFixture]
    public sealed class I2ParameterConverterTests
    {
        [Test]
        public void Convert_ReturnsEmptyResult_ForNullInput()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(null);

            Assert.That(result.ConvertedText, Is.EqualTo(string.Empty));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ParameterNames, Is.Empty);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_ReturnsEmptyResult_ForEmptyInput()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(string.Empty);

            Assert.That(result.ConvertedText, Is.EqualTo(string.Empty));
            Assert.That(result.IsSmart, Is.False);
        }

        [Test]
        public void Convert_LeavesPlainTextUntouched()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("Continue");

            Assert.That(result.ConvertedText, Is.EqualTo("Continue"));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_ConvertsSingleI2Parameter()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[" + "PLAYER_NAME" + "]} joined");

            Assert.That(result.ConvertedText, Is.EqualTo("{PLAYER_NAME} joined"));
            Assert.That(result.IsSmart, Is.True);
            CollectionAssert.AreEqual(new[] { "PLAYER_NAME" }, result.ParameterNames);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_ConvertsMultipleParametersInOrder()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[" + "PLAYER" + "]} scored {[" + "SCORE" + "]} points");

            Assert.That(result.ConvertedText, Is.EqualTo("{PLAYER} scored {SCORE} points"));
            Assert.That(result.IsSmart, Is.True);
            CollectionAssert.AreEqual(new[] { "PLAYER", "SCORE" }, result.ParameterNames);
            Assert.That(result.ConvertedText.Contains("{["), Is.False);
        }

        [Test]
        public void Convert_DeduplicatesParameterNames()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[" + "A" + "]} {[" + "B" + "]} {[" + "A" + "]}");

            Assert.That(result.ConvertedText, Is.EqualTo("{A} {B} {A}"));
            CollectionAssert.AreEqual(new[] { "A", "B" }, result.ParameterNames);
        }

        [Test]
        public void Convert_DoesNotPromoteRawFieldSyntax()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("Hello {PLAYER}");

            Assert.That(result.ConvertedText, Is.EqualTo("Hello {PLAYER}"));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ParameterNames, Is.Empty);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_DoesNotPromoteRawDottedFieldSyntax()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{player.name} joined");

            Assert.That(result.ConvertedText, Is.EqualTo("{player.name} joined"));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ParameterNames, Is.Empty);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_IsIdempotent_ForExistingSmartStrings()
        {
            ParameterConversionResult first = I2ParameterConverter.Convert("Hello {PLAYER}", null, null, null, true);

            Assert.That(first.ConvertedText, Is.EqualTo("Hello {PLAYER}"));
            Assert.That(first.IsSmart, Is.True);
            CollectionAssert.AreEqual(new[] { "PLAYER" }, first.ParameterNames);
            Assert.That(first.ReviewItems, Is.Empty);

            ParameterConversionResult second = I2ParameterConverter.Convert(first.ConvertedText, null, null, null, first.IsSmart);

            Assert.That(second.ConvertedText, Is.EqualTo(first.ConvertedText));
            Assert.That(second.IsSmart, Is.True);
            CollectionAssert.AreEqual(first.ParameterNames, second.ParameterNames);
            Assert.That(second.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_IsStable_WhenRunTwiceOnConvertedText()
        {
            ParameterConversionResult first = I2ParameterConverter.Convert("{[" + "PLAYER" + "]} has {[" + "COUNT" + "]} apples");
            ParameterConversionResult second = I2ParameterConverter.Convert(
                first.ConvertedText,
                null,
                null,
                null,
                first.IsSmart);

            Assert.That(second.ConvertedText, Is.EqualTo(first.ConvertedText));
            Assert.That(second.IsSmart, Is.True);
            Assert.That(second.ReviewItems, Is.Empty);
            CollectionAssert.AreEqual(first.ParameterNames, second.ParameterNames);
        }

        [Test]
        public void Convert_DetectsNumericSmartFields()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("Level {0} of {1:N0}", null, null, null, true);

            Assert.That(result.ConvertedText, Is.EqualTo("Level {0} of {1:N0}"));
            Assert.That(result.IsSmart, Is.True);
            CollectionAssert.AreEqual(new[] { "0", "1" }, result.ParameterNames);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_DetectsExistingFieldWithFormatSpecifier()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{POINTS:N0} pts", null, null, null, true);

            Assert.That(result.ConvertedText, Is.EqualTo("{POINTS:N0} pts"));
            Assert.That(result.IsSmart, Is.True);
            CollectionAssert.AreEqual(new[] { "POINTS" }, result.ParameterNames);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_FlagsPluralTags()
        {
            const string input = "{[COUNT]} [i2p_One] apple [i2p_Other] apples";

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ParameterNames, Is.Empty);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.PluralRule));
            Assert.That(result.ReviewItems[0].Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
            Assert.That(result.ReviewItems[0].OriginalValue, Is.EqualTo(input));
        }

        [Test]
        public void Convert_FlagsAllPluralKeysCaseInsensitively()
        {
            string input = "[I2P_ZERO] [i2p_one] [i2P_TWO] [i2p_Few] [i2p_MANY] [i2p_Other] [i2p_Plural]";

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.PluralRule));
        }

        [Test]
        public void Convert_FlagsGenderTags()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[GENDER]} [i2g_Male] He [i2g_Female] She");

            Assert.That(result.ConvertedText, Is.EqualTo("{GENDER} [i2g_Male] He [i2g_Female] She"));
            Assert.That(result.IsSmart, Is.True);
            Assert.That(
                result.ReviewItems.Count(item => item.Category == ManualReviewCategory.GenderRule),
                Is.EqualTo(2));
            Assert.That(
                result.ReviewItems.First(item => item.Category == ManualReviewCategory.GenderRule).Severity,
                Is.EqualTo(ManualReviewSeverity.ActionRequired));
        }

        [Test]
        public void Convert_FlagsSpecializationTagsAsComplexParameters()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[NAME]} [i2s_Formal] Dear sir");

            Assert.That(
                result.ReviewItems.Count(item => item.Category == ManualReviewCategory.ComplexParameter),
                Is.EqualTo(1));
            StringAssert.Contains("i2s_Formal", result.ReviewItems[0].OriginalValue);
            Assert.That(result.ReviewItems[0].Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
        }

        [Test]
        public void Convert_FlagsNestedParameters()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("Nested {[{[INNER]}]} value");

            Assert.That(result.ConvertedText, Is.EqualTo("Nested {[{[INNER]}]} value"));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.NestedParameter));
            Assert.That(result.ReviewItems[0].Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
            StringAssert.Contains("INNER", result.ReviewItems[0].OriginalValue);
        }

        [Test]
        public void Convert_BlocksPromotion_WhenMixedWithNestedParameter()
        {
            const string input = "{[OK]} {[{[INNER]}]}";

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ParameterNames, Is.Empty);
            Assert.That(
                result.ReviewItems.Count(item =>
                    item.Category == ManualReviewCategory.NestedParameter &&
                    item.Severity == ManualReviewSeverity.ActionRequired),
                Is.EqualTo(1));
            Assert.That(
                result.ReviewItems.Count(item =>
                    item.Category == ManualReviewCategory.ComplexParameter &&
                    item.Severity == ManualReviewSeverity.Warning),
                Is.EqualTo(1));
        }

        [Test]
        public void Convert_BlocksPromotion_WhenMixedWithComplexParameter()
        {
            const string input = "{[OK]} {[A:N0]}";

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ParameterNames, Is.Empty);
            Assert.That(
                result.ReviewItems.Count(item =>
                    item.Category == ManualReviewCategory.ComplexParameter &&
                    item.Severity == ManualReviewSeverity.ActionRequired),
                Is.EqualTo(1));
            Assert.That(
                result.ReviewItems.Count(item =>
                    item.Category == ManualReviewCategory.ComplexParameter &&
                    item.Severity == ManualReviewSeverity.Warning),
                Is.EqualTo(1));
        }

        [Test]
        public void Convert_FlagsParameterNamesWithSpaces()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("Hello {[FIRST NAME]}");

            Assert.That(result.ConvertedText, Is.EqualTo("Hello {[FIRST NAME]}"));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.ComplexParameter));
            Assert.That(result.ReviewItems[0].Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
        }

        [Test]
        public void Convert_FlagsParametersWithFormatSpecifiers()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[" + "COUNT:N0" + "]} items");

            Assert.That(result.ConvertedText, Is.EqualTo("{[COUNT:N0]} items"));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.ComplexParameter));
        }

        [Test]
        public void Convert_FlagsEmptyParameterBraces()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("Empty {[]} parameter");

            Assert.That(result.ConvertedText, Is.EqualTo("Empty {[]} parameter"));
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.ComplexParameter));
        }

        [Test]
        public void Convert_FlagsHyphenAndDotParameterNames()
        {
            ParameterConversionResult hyphen = I2ParameterConverter.Convert("{[FIRST-NAME]}");
            ParameterConversionResult dot = I2ParameterConverter.Convert("{[player.name]}");

            Assert.That(hyphen.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(hyphen.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.ComplexParameter));
            Assert.That(dot.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(dot.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.ComplexParameter));
        }

        [Test]
        public void Convert_EscapesStrayOpenBrace_WhenTextBecomesSmart()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[PLAYER]} scored 100% {");

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo("{PLAYER} scored 100% {{"));
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.ComplexParameter));
            Assert.That(result.ReviewItems[0].Severity, Is.EqualTo(ManualReviewSeverity.Warning));
        }

        [Test]
        public void Convert_EscapesStrayClosingBrace_WhenTextBecomesSmart()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[PLAYER]}}");

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo("{PLAYER}}}"));
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.ComplexParameter));
            Assert.That(result.ReviewItems[0].Severity, Is.EqualTo(ManualReviewSeverity.Warning));
        }

        [Test]
        public void Convert_EscapesLiteralBackslash_WhenTextBecomesSmart()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(@"{[PLAYER]} at C:\temp");

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo(@"{PLAYER} at C:\\temp"));
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.ComplexParameter));
            Assert.That(result.ReviewItems[0].Severity, Is.EqualTo(ManualReviewSeverity.Warning));
            StringAssert.Contains("backslash", result.ReviewItems[0].Details);
        }

        [Test]
        public void Convert_DoesNotEscapeLiteralBraces_WhenNothingIsPromoted()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("100% {literal} done");

            Assert.That(result.ConvertedText, Is.EqualTo("100% {literal} done"));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_LeavesStrayBracesAlone_WhenTextIsNotSmart()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("100% done { and also }");

            Assert.That(result.ConvertedText, Is.EqualTo("100% done { and also }"));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_PreservesEscapedSmartBraces()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("Literal {{braces}} stay");

            Assert.That(result.ConvertedText, Is.EqualTo("Literal {{braces}} stay"));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_FlagsTagsEvenWithoutParameters()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("[i2p_One] apple");

            Assert.That(result.ConvertedText, Is.EqualTo("[i2p_One] apple"));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.PluralRule));
        }

        [Test]
        public void Convert_PluralTagBlocksParameterPromotion()
        {
            const string input = "{[PLAYER]} has [i2p_One] an apple [i2p_Other] apples";

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ParameterNames, Is.Empty);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.PluralRule));
        }

        [Test]
        public void Convert_PopulatesReviewItemMetadata()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(
                "{[FIRST NAME]}",
                "UI/HUD/Score",
                "ja",
                "Assets/Localization/I2Languages.asset");

            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            ManualReviewItem item = result.ReviewItems[0];
            Assert.That(item.TermKey, Is.EqualTo("UI/HUD/Score"));
            Assert.That(item.LocaleCode, Is.EqualTo("ja"));
            Assert.That(item.SourcePath, Is.EqualTo("Assets/Localization/I2Languages.asset"));
            StringAssert.Contains("FIRST NAME", item.OriginalValue);
            Assert.That(item.SuggestedAction, Is.Not.Empty);
        }

        [Test]
        public void Convert_HandlesAdjacentParameters()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[" + "A" + "]}{[" + "B" + "]}");

            Assert.That(result.ConvertedText, Is.EqualTo("{A}{B}"));
            CollectionAssert.AreEqual(new[] { "A", "B" }, result.ParameterNames);
        }

        [Test]
        public void Convert_TreatsLoneOpeningParameterAsStrayBrace()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[" + "A" + "]} {[unterminated");

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo("{A} {{[unterminated"));
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Severity, Is.EqualTo(ManualReviewSeverity.Warning));
        }

        [Test]
        public void Convert_PluralTagReviewStaysSingleRegardlessOfTagCount()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[A]} [i2p_Other] x");

            int pluralCount = result.ReviewItems.Count(item => item.Category == ManualReviewCategory.PluralRule);
            Assert.That(pluralCount, Is.EqualTo(1));
            Assert.That(result.ConvertedText, Is.EqualTo("{[A]} [i2p_Other] x"));
            Assert.That(result.IsSmart, Is.False);
        }

        [Test]
        public void Convert_LeavesUnterminatedParameterSyntaxUntouched()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[BROKEN]");

            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ConvertedText, Is.EqualTo("{[BROKEN]"));
        }

        [Test]
        public void Convert_SmartInput_ConvertsLeftoverI2Parameters()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(
                "Hi {[NAME]} {player.name}",
                null,
                null,
                null,
                true);

            Assert.That(result.ConvertedText, Is.EqualTo("Hi {NAME} {player.name}"));
            Assert.That(result.IsSmart, Is.True);
            CollectionAssert.AreEqual(new[] { "NAME", "player" }, result.ParameterNames);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_SmartInput_EscapesStrayBraces()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("100% { done", null, null, null, true);

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo("100% {{ done"));
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Severity, Is.EqualTo(ManualReviewSeverity.Warning));
        }

        [Test]
        public void Convert_SmartInput_PreservesPluralAndEscapedBraces()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(
                "{count:plural:one|other} {{literal}}",
                null,
                null,
                null,
                true);

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo("{count:plural:one|other} {{literal}}"));
            CollectionAssert.AreEqual(new[] { "count" }, result.ParameterNames);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_SmartInput_PreservesIndexedAndNestedSelectors()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(
                "{items[0]} and {0:N0}",
                null,
                null,
                null,
                true);

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo("{items[0]} and {0:N0}"));
            CollectionAssert.AreEqual(new[] { "items", "0" }, result.ParameterNames);
            Assert.That(result.ReviewItems, Is.Empty);
        }

        [Test]
        public void Convert_RawInputWithDoubleBraces_EscapesEveryBraceWhenPromoted()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("Show {{braces}} {[Item1]}");

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo("Show {{{{braces}}}} {Item1}"));
            CollectionAssert.AreEqual(new[] { "Item1" }, result.ParameterNames);
        }

        [Test]
        public void Convert_UnclosedOuterParameterContainingValidInner_DoesNotPromoteInner()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[outer {[Item1]}");

            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ConvertedText, Is.EqualTo("{[outer {[Item1]}"));
            Assert.IsEmpty(result.ParameterNames);
            Assert.IsTrue(result.ReviewItems.Exists(r => r.Severity == ManualReviewSeverity.ActionRequired));
        }

        [Test]
        public void Convert_PluralContract_KeepsFullInputAndCitesDuplicateTags()
        {
            const string input = "{[COUNT]} items\r\n[i2p_One]one item[I2P_ONE]again";

            ParameterConversionResult result = I2ParameterConverter.Convert(
                input,
                "Dialogue/AppleCount",
                "en",
                "Assets/Localization/I2Languages.asset");

            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ParameterNames, Is.Empty);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));

            ManualReviewItem item = result.ReviewItems[0];
            Assert.That(item.Category, Is.EqualTo(ManualReviewCategory.PluralRule));
            Assert.That(item.Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
            Assert.That(item.OriginalValue, Is.EqualTo(input));
            Assert.That(item.TermKey, Is.EqualTo("Dialogue/AppleCount"));
            Assert.That(item.LocaleCode, Is.EqualTo("en"));
            Assert.That(item.SourcePath, Is.EqualTo("Assets/Localization/I2Languages.asset"));
            StringAssert.Contains("i2p_One", item.Details);
            StringAssert.Contains("I2P_ONE", item.Details);
            StringAssert.Contains("duplicated", item.Details);
            StringAssert.Contains(
                "The runtime binding and numeric type of placeholder `COUNT` cannot be verified statically.",
                item.Details);

            StringAssert.Contains("{count:plural:one item|{} items}", item.SuggestedAction);
            StringAssert.Contains("numeric `count`", item.SuggestedAction);
            Assert.That(item.SuggestedAction, Does.Not.Contain("Paid"));
            Assert.That(item.SuggestedAction, Does.Not.Contain("paid"));
            Assert.That(item.SuggestedAction, Does.Not.Contain("upgrade"));
            Assert.That(item.Details, Does.Not.Contain("Paid"));
        }

        [TestCase("[i2p_Plural] default")]
        [TestCase("[i2p_Zero] zero")]
        [TestCase("[i2p_One] one")]
        [TestCase("[i2p_Two] two")]
        [TestCase("[i2p_Few] few")]
        [TestCase("[i2p_Many] many")]
        [TestCase("[i2p_Other] other")]
        [TestCase("[i2P_Plural] mixed case")]
        [TestCase("[I2P_ONE] uppercase")]
        [TestCase("[i2p_Custom] custom")]
        [TestCase("[i2p_] empty")]
        public void Convert_LeavesEveryClosedPluralTagUnresolved(string tagText)
        {
            string input = "{[COUNT]} " + tagText;

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ParameterNames, Is.Empty);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].Category, Is.EqualTo(ManualReviewCategory.PluralRule));
            Assert.That(result.ReviewItems[0].Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
            Assert.That(result.ReviewItems[0].OriginalValue, Is.EqualTo(input));
        }

        [Test]
        public void Convert_LeavesUnterminatedPluralTagUnresolved()
        {
            const string input = "{[COUNT]} [i2p_One";

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
            Assert.That(result.ReviewItems[0].OriginalValue, Is.EqualTo(input));
            StringAssert.Contains("i2p_One", result.ReviewItems[0].Details);
            StringAssert.Contains("closing `]`", result.ReviewItems[0].Details);
        }

        [Test]
        public void Convert_PluralTagBlocksPromotionForExistingSmartInput()
        {
            const string input = "{count:plural:one|other} [i2p_One] apple";

            ParameterConversionResult result = I2ParameterConverter.Convert(input, null, null, null, true);

            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ParameterNames, Is.Empty);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));
        }

        [Test]
        public void Convert_ReportsEveryPluralBlockerInOneReviewItem()
        {
            const string input = "{[SCORE]} {[BONUS]} [i2p_Zero] zero | [i2p_Other] many {literal} C:\\temp";

            ParameterConversionResult result = I2ParameterConverter.Convert(input, "UI/Score", "cs", "Assets/Synthetic.asset");

            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(1));

            string details = result.ReviewItems[0].Details;
            StringAssert.Contains("The plural count could be `SCORE` or `BONUS`.", details);
            StringAssert.Contains("`[i2p_Other]` has no documented I2 branch meaning.", details);
            StringAssert.Contains("No `[i2p_Plural]` general default branch is present", details);
            StringAssert.Contains("`|`", details);
            StringAssert.Contains("`{`", details);
            StringAssert.Contains("`}`", details);
            StringAssert.Contains("`\\`", details);
            StringAssert.Contains("split or break", details);
        }

        [Test]
        public void Convert_ReportsZeroCountPlaceholders()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("[i2p_One] apple");

            StringAssert.Contains("No count placeholder was found", result.ReviewItems[0].Details);
        }

        [Test]
        public void Convert_ReportsUnknownPluralTagNames()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(
                "{[COUNT]} [i2p_Custom] one [i2p_] two");

            string details = result.ReviewItems[0].Details;
            StringAssert.Contains("`[i2p_Custom]` has no documented branch meaning.", details);
            StringAssert.Contains("`[i2p_]` has no documented branch meaning.", details);
            Assert.That(details, Does.Not.Contain("`[i2p_Plural]` has no documented"));
        }

        [Test]
        public void Convert_ReportsExplicitDefaultBranch()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(
                "[i2p_Plural] default [i2p_One] one");

            string details = result.ReviewItems[0].Details;
            StringAssert.Contains("The explicit `[i2p_Plural]` general default branch is present.", details);
            Assert.That(details, Does.Not.Contain("No `[i2p_Plural]` general default branch"));
        }

        [Test]
        public void Convert_ReportsUnsafeLiteralCharactersOutsidePlaceholders()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(
                "{[COUNT]} [i2p_One] pipe | brace { } slash \\");

            string details = result.ReviewItems[0].Details;
            StringAssert.Contains("`|`", details);
            StringAssert.Contains("`{`", details);
            StringAssert.Contains("`}`", details);
            StringAssert.Contains("`\\`", details);
            StringAssert.Contains("split or break", details);
        }

        [Test]
        public void TryCreatePluralReview_ReturnsNullWhenNoPluralTagExists()
        {
            Assert.That(I2ParameterConverter.TryCreatePluralReview(null), Is.Null);
            Assert.That(I2ParameterConverter.TryCreatePluralReview(string.Empty), Is.Null);
            Assert.That(I2ParameterConverter.TryCreatePluralReview("{[COUNT]} [i2g_Male] text"), Is.Null);
            Assert.That(I2ParameterConverter.TryCreatePluralReview("i2p_One] no opening bracket"), Is.Null);
            Assert.That(I2ParameterConverter.TryCreatePluralReview("[i2p"), Is.Null);
        }

        [Test]
        public void TryCreatePluralReview_DetectsUnterminatedTagWithoutClosingBracket()
        {
            ManualReviewItem item = I2ParameterConverter.TryCreatePluralReview(
                "before [i2p_Many",
                "UI/Key",
                "cs",
                "Assets/x.asset");

            Assert.That(item, Is.Not.Null);
            Assert.That(item.Category, Is.EqualTo(ManualReviewCategory.PluralRule));
            Assert.That(item.Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
            Assert.That(item.OriginalValue, Is.EqualTo("before [i2p_Many"));
            Assert.That(item.TermKey, Is.EqualTo("UI/Key"));
            Assert.That(item.LocaleCode, Is.EqualTo("cs"));
            Assert.That(item.SourcePath, Is.EqualTo("Assets/x.asset"));
        }

        [Test]
        public void TryCreatePluralReview_ReportsUnterminatedTagAndFollowingClosedTag()
        {
            ManualReviewItem item = I2ParameterConverter.TryCreatePluralReview(
                "[i2p_One broken [i2p_Other]",
                "UI/Key",
                "en",
                "Assets/x.csv");

            Assert.That(item, Is.Not.Null);
            Assert.That(item.Category, Is.EqualTo(ManualReviewCategory.PluralRule));
            Assert.That(item.Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
            Assert.That(item.OriginalValue, Is.EqualTo("[i2p_One broken [i2p_Other]"));
            Assert.That(item.SourcePath, Is.EqualTo("Assets/x.csv"));
            StringAssert.Contains("`[i2p_One broken` is missing its closing `]`", item.Details);
            StringAssert.Contains("`[i2p_Other]` has no documented I2 branch meaning", item.Details);
        }

        [Test]
        public void TryCreatePluralReview_ReportsClosedTagAfterUnterminatedTag()
        {
            ManualReviewItem item = I2ParameterConverter.TryCreatePluralReview(
                "[i2p_Many broken [i2p_One] one [i2p_Other] other");

            Assert.That(item, Is.Not.Null);
            StringAssert.Contains("`[i2p_Many broken` is missing its closing `]`", item.Details);
            Assert.That(item.Details, Does.Not.Contain("`[i2p_One]` is missing"));
            StringAssert.Contains("`[i2p_Other]` has no documented I2 branch meaning", item.Details);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("en")]
        [TestCase("en-US")]
        [TestCase("en_US")]
        [TestCase("EN-us")]
        public void TryCreatePluralReview_UsesEnglishSuggestedAction(string localeCode)
        {
            ManualReviewItem item = I2ParameterConverter.TryCreatePluralReview("[i2p_One]", null, localeCode, null);

            Assert.That(item, Is.Not.Null);
            StringAssert.Contains("{count:plural:one item|{} items}", item.SuggestedAction);
            StringAssert.Contains("select separate localized entries in code", item.SuggestedAction);
        }

        [Test]
        public void TryCreatePluralReview_UsesLocaleSpecificSuggestedAction()
        {
            ManualReviewItem item = I2ParameterConverter.TryCreatePluralReview("[i2p_One]", null, "cs", null);

            Assert.That(item, Is.Not.Null);
            StringAssert.Contains("locale 'cs'", item.SuggestedAction);
            StringAssert.Contains("plural rule for 'cs'", item.SuggestedAction);
            Assert.That(item.SuggestedAction, Does.Not.Contain("{count:plural:"));
        }

        [Test]
        public void TryCreatePluralReview_ReportsAllNamedTagsWithoutUnknownWording()
        {
            foreach (string tag in new[]
                     {
                         "Plural", "Zero", "One", "Two", "Few", "Many"
                     })
            {
                ManualReviewItem item = I2ParameterConverter.TryCreatePluralReview(
                    "{[COUNT]} [i2p_" + tag + "] form");
                Assert.That(item, Is.Not.Null);
                Assert.That(
                    item.Details,
                    Does.Not.Contain("has no documented branch meaning"),
                    "Known plural tag '" + tag + "' must not be reported as unknown.");
            }

            ManualReviewItem other = I2ParameterConverter.TryCreatePluralReview("{[COUNT]} [i2p_Other] form");
            Assert.That(other, Is.Not.Null);
            Assert.That(other.Details, Does.Not.Contain("has no documented branch meaning"));
            StringAssert.Contains("has no documented I2 branch meaning", other.Details);
        }
    }
}
