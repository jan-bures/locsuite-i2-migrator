using System;
using System.Globalization;
using LocSuite.I2Migrator.Editor.Parsing;
using NUnit.Framework;
// LocSuite I2 Migrator targets com.unity.localization StringTableCollection assets,
// whose Smart String syntax ({{ brace escaping + ReflectionSource) is implemented by
// UnityEngine.Localization.SmartFormat. com.unity.localization 2.0 on Unity 6.7 LTS
// marks these types [Obsolete] in favor of Unity's separate built-in Unity.SmartStrings
// module (which drops {{ escaping and ReflectionSource), while still using them for
// package StringTableCollection entries.
#pragma warning disable CS0618
using UnityEngine.Localization.SmartFormat;
using UnityEngine.Localization.SmartFormat.Core.Formatting;

namespace LocSuite.I2Migrator.Editor.Tests
{
    /// <summary>
    /// Verifies that the parameter converter never emits text that makes Unity's
    /// <see cref="SmartFormatter"/> throw or silently drop characters. These tests need the
    /// Unity Localization package because the real parser/settings behaviour is the contract.
    /// </summary>
    [TestFixture]
    public sealed class I2ParameterConverterSmartFormatTests
    {
        private static SmartFormatter NewFormatter()
        {
            return Smart.CreateDefaultSmartFormat();
        }

        private static string FormatIfSmart(SmartFormatter formatter, ParameterConversionResult result, object args)
        {
            if (!result.IsSmart)
            {
                return result.ConvertedText;
            }

            return formatter.Format(result.ConvertedText, args);
        }

        private static void AssertPluralForms(
            string locale,
            string format,
            int[] counts,
            string[] expected)
        {
            SmartFormatter formatter = NewFormatter();
            CultureInfo culture = CultureInfo.GetCultureInfo(locale);
            for (int i = 0; i < counts.Length; i++)
            {
                string actual = formatter.Format(culture, format, new { count = counts[i] });
                Assert.That(
                    actual,
                    Is.EqualTo(expected[i]),
                    "locale '" + locale + "', count " + counts[i] + ", format '" + format + "'");
            }
        }

        [Test]
        public void Convert_NestedParameterMixedWithValidOne_IsNotPromoted()
        {
            const string input = "{[OK]} {[{[INNER]}]}";

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.DoesNotThrow(() =>
            {
                FormatIfSmart(NewFormatter(), result, new { OK = "ok", INNER = "inner" });
            });
        }

        [Test]
        public void Convert_ComplexParameterMixedWithValidOne_IsNotPromoted()
        {
            const string input = "{[OK]} {[A:N0]}";

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.IsSmart, Is.False);
            Assert.That(result.ConvertedText, Is.EqualTo(input));
            Assert.DoesNotThrow(() =>
            {
                FormatIfSmart(NewFormatter(), result, new { OK = "ok", A = 10 });
            });
        }

        [Test]
        public void Convert_LiteralBackslash_FormatsWithoutBecomingATab()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(@"{[PLAYER]} at C:\temp");

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo(@"{PLAYER} at C:\\temp"));

            string formatted = NewFormatter().Format(result.ConvertedText, new { PLAYER = "Alice" });

            Assert.That(formatted, Is.EqualTo(@"Alice at C:\temp"));
            Assert.That(formatted.IndexOf('\t'), Is.EqualTo(-1));
        }

        [Test]
        public void Convert_LiteralBrace_FormatsAsLiteralText()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("{[PLAYER]} 100% {literal}");

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo("{PLAYER} 100% {{literal}}"));

            string formatted = NewFormatter().Format(result.ConvertedText, new { PLAYER = "Bob" });

            Assert.That(formatted, Is.EqualTo("Bob 100% {literal}"));
        }

        [Test]
        public void Convert_ExistingSmartString_FormatsWithoutThrowing()
        {
            ParameterConversionResult dotted = I2ParameterConverter.Convert(
                "{player.name} joined",
                null,
                null,
                null,
                true);

            Assert.That(dotted.IsSmart, Is.True);
            Assert.That(dotted.ConvertedText, Is.EqualTo("{player.name} joined"));
            Assert.That(dotted.ReviewItems, Is.Empty);

            string formatted = NewFormatter().Format(
                dotted.ConvertedText,
                new { player = new { name = "Alice" } });

            Assert.That(formatted, Is.EqualTo("Alice joined"));
        }

        [Test]
        public void Convert_ExistingSmartStringWithPluralSyntax_FormatsWithoutThrowing()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert(
                "You have {count:plural:one apple|other apples}",
                null,
                null,
                null,
                true);

            Assert.That(result.IsSmart, Is.True);
            Assert.That(result.ConvertedText, Is.EqualTo("You have {count:plural:one apple|other apples}"));
            Assert.That(result.ReviewItems, Is.Empty);

            string formatted = string.Empty;
            Assert.DoesNotThrow(() =>
            {
                formatted = NewFormatter().Format(
                    CultureInfo.GetCultureInfo("en"),
                    result.ConvertedText,
                    new { count = 1 });
            });

            Assert.That(formatted, Is.EqualTo("You have one apple"));
        }

        [Test]
        public void Convert_SecondConversionPass_IsIdempotent_AndFormats()
        {
            ParameterConversionResult first = I2ParameterConverter.Convert(
                "{[PLAYER]} scored {[SCORE]} points");

            ParameterConversionResult second = I2ParameterConverter.Convert(
                first.ConvertedText,
                null,
                null,
                null,
                first.IsSmart);

            Assert.That(first.IsSmart, Is.True);
            Assert.That(second.IsSmart, Is.True);
            Assert.That(second.ConvertedText, Is.EqualTo(first.ConvertedText));
            Assert.That(second.ReviewItems, Is.Empty);

            string formatted = NewFormatter().Format(
                second.ConvertedText,
                new { PLAYER = "Alice", SCORE = 10 });

            Assert.That(formatted, Is.EqualTo("Alice scored 10 points"));
        }

        [Test]
        public void Convert_RawDoubleBracesWithParameter_RendersLiteralDoubleBracesInSmartFormat()
        {
            ParameterConversionResult result = I2ParameterConverter.Convert("Show {{braces}} {[Item1]}");

            Assert.That(result.IsSmart, Is.True);
            string formatted = NewFormatter().Format(result.ConvertedText, new { Item1 = "Alice" });

            Assert.That(formatted, Is.EqualTo("Show {{braces}} Alice"));
        }

        [Test]
        public void Plural_English_SelectsOneAndOther_ForBothAliases()
        {
            int[] counts = { 0, 1, 2, 3, 5, 21 };
            string[] expected = { "OTHER", "ONE", "OTHER", "OTHER", "OTHER", "OTHER" };

            AssertPluralForms("en", "{count:plural:ONE|OTHER}", counts, expected);
            AssertPluralForms("en", "{count:p:ONE|OTHER}", counts, expected);
        }

        [Test]
        public void Plural_French_SelectsOneForZeroAndOne_ForBothAliases()
        {
            int[] counts = { 0, 1, 2, 3, 5, 21 };
            string[] expected = { "ONE", "ONE", "OTHER", "OTHER", "OTHER", "OTHER" };

            AssertPluralForms("fr", "{count:plural:ONE|OTHER}", counts, expected);
            AssertPluralForms("fr", "{count:p:ONE|OTHER}", counts, expected);
        }

        [Test]
        public void Plural_Czech_SelectsOneFewAndRest_ForBothAliases()
        {
            int[] counts = { 0, 1, 2, 3, 5, 21 };
            string[] expected = { "REST", "ONE", "FEW", "FEW", "REST", "REST" };

            AssertPluralForms("cs", "{count:plural:ONE|FEW|REST}", counts, expected);
            AssertPluralForms("cs", "{count:p:ONE|FEW|REST}", counts, expected);
        }

        [Test]
        public void Plural_Russian_SelectsOneFewAndRest_ForBothAliases()
        {
            int[] counts = { 0, 1, 2, 3, 5, 21 };
            string[] expected = { "REST", "ONE", "FEW", "FEW", "REST", "ONE" };

            AssertPluralForms("ru", "{count:plural:ONE|FEW|REST}", counts, expected);
            AssertPluralForms("ru", "{count:p:ONE|FEW|REST}", counts, expected);
        }

        [Test]
        public void Plural_Japanese_AlwaysUsesTheFirstBranch_ForBothAliases()
        {
            int[] counts = { 0, 1, 2, 3, 5, 21 };
            string[] expected = { "DEFAULT", "DEFAULT", "DEFAULT", "DEFAULT", "DEFAULT", "DEFAULT" };

            AssertPluralForms("ja", "{count:plural:DEFAULT|UNREACHABLE}", counts, expected);
            AssertPluralForms("ja", "{count:p:DEFAULT|UNREACHABLE}", counts, expected);
        }

        [Test]
        public void Plural_EnglishThreeBranches_UsesZeroOneOther()
        {
            AssertPluralForms(
                "en",
                "{count:plural:ZERO|ONE|OTHER}",
                new[] { 0, 1, 2 },
                new[] { "ZERO", "ONE", "OTHER" });
        }

        [Test]
        public void Plural_ExplicitEnglishRule_OverridesFrenchCulture()
        {
            SmartFormatter formatter = NewFormatter();
            CultureInfo french = CultureInfo.GetCultureInfo("fr");

            Assert.That(
                formatter.Format(french, "{count:plural(en):ONE|OTHER}", new { count = 1 }),
                Is.EqualTo("ONE"));
            Assert.That(
                formatter.Format(french, "{count:plural(en):ONE|OTHER}", new { count = 2 }),
                Is.EqualTo("OTHER"));
            Assert.That(
                formatter.Format(french, "{count:plural:ONE|OTHER}", new { count = 2 }),
                Is.EqualTo("OTHER"));
        }

        [Test]
        public void Plural_FrenchDecimalCount_UsesOtherBranch()
        {
            string actual = NewFormatter().Format(
                CultureInfo.GetCultureInfo("fr"),
                "{count:plural:ONE|OTHER}",
                new { count = 1.5m });

            Assert.That(actual, Is.EqualTo("OTHER"));
        }

        [Test]
        public void Plural_Russian_ElevenAndTwelveUseRestBranch()
        {
            AssertPluralForms(
                "ru",
                "{count:plural:ONE|FEW|REST}",
                new[] { 11, 12 },
                new[] { "REST", "REST" });
        }

        [Test]
        public void Plural_SingleBranch_ThrowsFormattingException()
        {
            Assert.Throws<FormattingException>(() =>
                NewFormatter().Format(CultureInfo.GetCultureInfo("en"), "{count:plural:ONLY}", new { count = 1 }));
        }

        [Test]
        public void Plural_UnknownRuleKey_ThrowsFormattingException()
        {
            Assert.Throws<FormattingException>(() =>
                NewFormatter().Format(CultureInfo.GetCultureInfo("en"), "{count:plural(xx):A|B}", new { count = 1 }));
        }

        [Test]
        public void Plural_EscapedLiteralsInsideBranches_RenderWithoutSplittingBranches()
        {
            SmartFormatter formatter = NewFormatter();
            CultureInfo english = CultureInfo.GetCultureInfo("en");

            string escapedPipe = formatter.Format(
                english,
                "{count:plural:one\\u007Ctwo|other}",
                new { count = 1 });
            Assert.That(escapedPipe, Is.EqualTo("one|two"));
            Assert.That(
                formatter.Format(english, "{count:plural:one\\u007Ctwo|other}", new { count = 2 }),
                Is.EqualTo("other"));

            string escapedBraces = formatter.Format(
                english,
                "{count:plural:{{one}}|{{other}}}",
                new { count = 1 });
            Assert.That(escapedBraces, Is.EqualTo("{one}"));
            Assert.That(
                formatter.Format(english, "{count:plural:{{one}}|{{other}}}", new { count = 2 }),
                Is.EqualTo("{other}"));
        }

        [Test]
        public void Convert_UnresolvedI2Plural_FormatIfSmartReturnsOriginalWithoutFormatting()
        {
            const string input = "{[COUNT]} [i2p_One] apple [i2p_Other] apples";

            ParameterConversionResult result = I2ParameterConverter.Convert(input);

            Assert.That(result.IsSmart, Is.False);
            Assert.That(
                FormatIfSmart(NewFormatter(), result, new { COUNT = 1, count = 1 }),
                Is.EqualTo(input));
        }
    }
}
#pragma warning restore CS0618
