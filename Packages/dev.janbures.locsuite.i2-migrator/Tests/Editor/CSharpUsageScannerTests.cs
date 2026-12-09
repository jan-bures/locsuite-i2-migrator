using System;
using System.Collections.Generic;
using System.IO;
using LocSuite.I2Migrator.Editor.Model;
using LocSuite.I2Migrator.Editor.Scanning;
using NUnit.Framework;

namespace LocSuite.I2Migrator.Editor.Tests
{
    [TestFixture]
    public sealed class CSharpUsageScannerTests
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

        private static CSharpUsageScanResult ScanFixture()
        {
            return CSharpUsageScanner.ScanFile(
                FixturePath("synthetic_i2_usage.cs.txt"),
                "Assets/Synthetic/SyntheticI2Usage.cs");
        }

        [Test]
        public void ScanFile_ReportsEveryI2Usage()
        {
            CSharpUsageScanResult result = ScanFixture();

            List<string> symbols = new List<string>();
            for (int i = 0; i < result.Usages.Count; i++)
            {
                symbols.Add(result.Usages[i].Symbol);
            }

            Assert.That(symbols, Is.EqualTo(new[]
            {
                "using I2.Loc",
                "LocalizationManager.GetTranslation",
                "ScriptLocalization.Menu",
                "I2.Loc.Localize",
                "LocalizedString",
                "SetTerm("
            }));
        }

        [Test]
        public void ScanFile_PreservesOneBasedLineNumbers()
        {
            CSharpUsageScanResult result = ScanFixture();

            Assert.That(result.Usages.Count, Is.EqualTo(6));
            Assert.That(result.Usages[0].LineNumber, Is.EqualTo(2));
            Assert.That(result.Usages[1].LineNumber, Is.EqualTo(18));
            Assert.That(result.Usages[2].LineNumber, Is.EqualTo(19));
            Assert.That(result.Usages[3].LineNumber, Is.EqualTo(20));
            Assert.That(result.Usages[4].LineNumber, Is.EqualTo(21));
            Assert.That(result.Usages[5].LineNumber, Is.EqualTo(22));
        }

        [Test]
        public void ScanFile_IgnoresCommentsAndStringLiterals()
        {
            CSharpUsageScanResult result = ScanFixture();

            for (int i = 0; i < result.Usages.Count; i++)
            {
                PlannedCSharpUsage usage = result.Usages[i];
                Assert.That(usage.LineSnippet.Contains("Commented/Out"), Is.False, usage.LineSnippet);
                Assert.That(usage.LineSnippet.Contains("BlockComment"), Is.False, usage.LineSnippet);
                Assert.That(usage.LineSnippet.Contains("StringLiteral"), Is.False, usage.LineSnippet);
                Assert.That(usage.LineSnippet.Contains("VerbatimCall"), Is.False, usage.LineSnippet);
            }
        }

        [Test]
        public void ScanFile_TrimsSnippetsAndSetsAssetPath()
        {
            CSharpUsageScanResult result = ScanFixture();

            for (int i = 0; i < result.Usages.Count; i++)
            {
                PlannedCSharpUsage usage = result.Usages[i];
                Assert.That(usage.AssetPath, Is.EqualTo("Assets/Synthetic/SyntheticI2Usage.cs"));
                Assert.That(usage.LineSnippet, Is.EqualTo(usage.LineSnippet.Trim()));
                Assert.That(usage.LineSnippet, Is.Not.Empty);
                Assert.That(usage.Suggestion, Is.Not.Empty);
            }
        }

        [Test]
        public void ScanFile_EmitsManualReviewItems()
        {
            CSharpUsageScanResult result = ScanFixture();

            Assert.That(result.ManualReviewItems.Count, Is.EqualTo(result.Usages.Count));
            for (int i = 0; i < result.ManualReviewItems.Count; i++)
            {
                Assert.That(result.ManualReviewItems[i].Category, Is.EqualTo(ManualReviewCategory.CSharpUsage));
                Assert.That(result.ManualReviewItems[i].Severity, Is.EqualTo(ManualReviewSeverity.ActionRequired));
                Assert.That(result.ManualReviewItems[i].SourcePath, Is.EqualTo("Assets/Synthetic/SyntheticI2Usage.cs"));
            }
        }

        [Test]
        public void Scan_LocalizedStringRequiresI2Namespace()
        {
            CSharpUsageScanResult withoutNamespace = CSharpUsageScanner.Scan(
                "public class Probe { LocalizedString value; }\n",
                "Assets/Probe.cs");

            Assert.That(withoutNamespace.Usages, Is.Empty);

            CSharpUsageScanResult withUsing = CSharpUsageScanner.Scan(
                "using I2.Loc;\npublic class Probe { LocalizedString value; }\n",
                "Assets/Probe.cs");

            Assert.That(withUsing.Usages.Count, Is.EqualTo(2));
            Assert.That(withUsing.Usages[0].Symbol, Is.EqualTo("using I2.Loc"));
            Assert.That(withUsing.Usages[1].Symbol, Is.EqualTo("LocalizedString"));
        }

        [Test]
        public void Scan_DetectsI2LocQualifiedReference()
        {
            CSharpUsageScanResult result = CSharpUsageScanner.Scan(
                "public class Probe { I2.Loc.LocalizedString value; }\n",
                "Assets/Probe.cs");

            Assert.That(result.Usages.Count, Is.EqualTo(1));
            Assert.That(result.Usages[0].Symbol, Is.EqualTo("LocalizedString"));
            Assert.That(result.Usages[0].LineNumber, Is.EqualTo(1));
        }

        [Test]
        public void Scan_IgnoresCommentedAndQuotedPatterns()
        {
            const string source =
                "// using I2.Loc\n" +
                "/* LocalizationManager.GetTranslation */\n" +
                "var text = \"ScriptLocalization.Menu\";\n" +
                "var verbatim = @\"SetTerm(\";\n" +
                "var ch = '\\'';\n";

            CSharpUsageScanResult result = CSharpUsageScanner.Scan(source, "Assets/Probe.cs");

            Assert.That(result.Usages, Is.Empty);
        }

        [Test]
        public void Scan_PreservesNewlinesAcrossMultilineStringsAndComments()
        {
            const string source =
                "using I2.Loc;\n" +
                "/* comment\n" +
                "   still a comment\n" +
                "   LocalizationManager.GetTranslation */\n" +
                "var multiline = @\"first\n" +
                "second SetTerm(\n" +
                "third\";\n" +
                "var real = LocalizationManager.GetTranslation(\"Key\");\n";

            CSharpUsageScanResult result = CSharpUsageScanner.Scan(source, "Assets/Probe.cs");

            Assert.That(result.Usages.Count, Is.EqualTo(2));
            Assert.That(result.Usages[0].Symbol, Is.EqualTo("using I2.Loc"));
            Assert.That(result.Usages[0].LineNumber, Is.EqualTo(1));
            Assert.That(result.Usages[1].Symbol, Is.EqualTo("LocalizationManager.GetTranslation"));
            Assert.That(result.Usages[1].LineNumber, Is.EqualTo(8));
        }

        [Test]
        public void Scan_DetectsMultilineLocalizationManagerCall()
        {
            const string source =
                "public class Probe\n" +
                "{\n" +
                "    public void Run()\n" +
                "    {\n" +
                "        string title = LocalizationManager\n" +
                "            .GetTranslation(\"UI/Menu/Title\");\n" +
                "    }\n" +
                "}\n";

            CSharpUsageScanResult result = CSharpUsageScanner.Scan(source, "Assets/Probe.cs");

            Assert.That(result.Usages.Count, Is.EqualTo(1));
            Assert.That(result.Usages[0].Symbol, Is.EqualTo("LocalizationManager.GetTranslation"));
            Assert.That(result.Usages[0].LineNumber, Is.EqualTo(5));
            Assert.That(result.Usages[0].LineSnippet, Does.Contain("LocalizationManager"));
            Assert.That(result.ManualReviewItems[0].ObjectPath, Is.EqualTo("Line 5"));
        }

        [Test]
        public void Scan_DetectsUsingDirectiveSplitAcrossLines()
        {
            const string source =
                "using\n" +
                "    I2.Loc;\n" +
                "public class Probe { LocalizedString value; }\n";

            CSharpUsageScanResult result = CSharpUsageScanner.Scan(source, "Assets/Probe.cs");

            Assert.That(result.Usages.Count, Is.EqualTo(2));
            Assert.That(result.Usages[0].Symbol, Is.EqualTo("using I2.Loc"));
            Assert.That(result.Usages[0].LineNumber, Is.EqualTo(1));
            Assert.That(result.Usages[1].Symbol, Is.EqualTo("LocalizedString"));
            Assert.That(result.Usages[1].LineNumber, Is.EqualTo(3));
        }

        [Test]
        public void Scan_MultilineMatchDoesNotShiftLaterLineNumbers()
        {
            const string source =
                "class Probe\n" +
                "{\n" +
                "    void Run(ScriptLocalization\n" +
                "        .Menu value) { }\n" +
                "    void Other() { I2.Loc.Localize localize = null; }\n" +
                "}\n";

            CSharpUsageScanResult result = CSharpUsageScanner.Scan(source, "Assets/Probe.cs");

            Assert.That(result.Usages.Count, Is.EqualTo(2));
            Assert.That(result.Usages[0].Symbol, Is.EqualTo("ScriptLocalization.Menu"));
            Assert.That(result.Usages[0].LineNumber, Is.EqualTo(3));
            Assert.That(result.Usages[1].Symbol, Is.EqualTo("I2.Loc.Localize"));
            Assert.That(result.Usages[1].LineNumber, Is.EqualTo(5));
            Assert.That(result.Warnings, Is.Empty);
        }

        [Test]
        public void Scan_EmptySource_ReturnsEmptyResult()
        {
            CSharpUsageScanResult result = CSharpUsageScanner.Scan(string.Empty, "Assets/Empty.cs");

            Assert.That(result.Usages, Is.Empty);
            Assert.That(result.ManualReviewItems, Is.Empty);
        }

        [Test]
        public void Scan_NullSource_Throws()
        {
            Assert.Throws<ArgumentNullException>(delegate
            {
                CSharpUsageScanner.Scan(null);
            });
        }

        [Test]
        public void ScanFile_MissingPath_Throws()
        {
            Assert.Throws<ArgumentException>(delegate
            {
                CSharpUsageScanner.ScanFile(null);
            });
        }
    }
}
