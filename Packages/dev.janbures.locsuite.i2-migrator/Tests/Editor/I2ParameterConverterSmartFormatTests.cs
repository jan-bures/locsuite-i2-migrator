using LocSuite.I2Migrator.Editor.Parsing;
using NUnit.Framework;
using UnityEngine.Localization.SmartFormat;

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
                formatted = NewFormatter().Format(result.ConvertedText, new { count = 1 });
            });

            Assert.That(formatted, Is.Not.Empty);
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
    }
}
