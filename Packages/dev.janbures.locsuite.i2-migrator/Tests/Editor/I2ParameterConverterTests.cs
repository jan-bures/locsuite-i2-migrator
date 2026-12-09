using System.Collections.Generic;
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
            ParameterConversionResult result = I2ParameterConverter.Convert("{[COUNT]} [i2p_One] apple [i2p_Other] apples");

            Assert.That(result.ConvertedText, Is.EqualTo("{COUNT} [i2p_One] apple [i2p_Other] apples"));
            Assert.That(result.IsSmart, Is.True);
            List<ManualReviewItem> pluralItems = result.ReviewItems
                .Where(item => item.Category == ManualReviewCategory.PluralRule)
                .ToList();
            Assert.That(pluralItems.Count, Is.EqualTo(2));
            Assert.That(pluralItems[0].Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
            StringAssert.Contains("i2p_One", pluralItems[0].OriginalValue);
        }

        [Test]
        public void Convert_FlagsAllPluralKeysCaseInsensitively()
        {
            string input = "[I2P_ZERO] [i2p_one] [i2P_TWO] [i2p_Few] [i2p_MANY] [i2p_Other] [i2p_Plural]";

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.IsSmart, Is.False);
            Assert.That(
                result.ReviewItems.Count(item => item.Category == ManualReviewCategory.PluralRule),
                Is.EqualTo(7));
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
        public void Convert_CombinesParameterConversionWithTagReviewItems()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(
                "{[PLAYER]} has [i2p_One] an apple [i2p_Other] apples");

            Assert.That(result.ConvertedText, Is.EqualTo("{PLAYER} has [i2p_One] an apple [i2p_Other] apples"));
            Assert.That(result.IsSmart, Is.True);
            CollectionAssert.AreEqual(new[] { "PLAYER" }, result.ParameterNames);
            Assert.That(result.ReviewItems.Count, Is.EqualTo(2));
            Assert.That(
                result.ReviewItems.Count(item => item.Category == ManualReviewCategory.PluralRule),
                Is.EqualTo(2));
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
        public void Convert_RecognisesTagsInsideConvertedStringsOnlyOnce()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[A]} [i2p_Other] x");

            int pluralCount = result.ReviewItems.Count(item => item.Category == ManualReviewCategory.PluralRule);
            Assert.That(pluralCount, Is.EqualTo(1));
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
    }
}
