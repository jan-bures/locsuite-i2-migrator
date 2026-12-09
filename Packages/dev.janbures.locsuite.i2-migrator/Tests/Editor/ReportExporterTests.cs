using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using LocSuite.I2Migrator.Editor.Execution;
using LocSuite.I2Migrator.Editor.Model;
using NUnit.Framework;

namespace LocSuite.I2Migrator.Editor.Tests
{
    [TestFixture]
    public sealed class ReportExporterTests
    {
        private static MigrationPlan BuildSamplePlan()
        {
            I2SourceModel model = new I2SourceModel
            {
                SourceName = "SyntheticSource",
                SourcePath = "Assets/Synthetic/I2Languages.asset",
                SourceKind = I2SourceKind.YamlAsset
            };

            model.Languages.Add(new I2LanguageEntry
            {
                Name = "English",
                Code = "en",
                HasExplicitCode = true
            });

            model.Terms.Add(new I2TermEntry
            {
                Term = "UI/Title",
                TermType = I2TermType.Text,
                HasExplicitTermType = true,
                Description = "Panel heading",
                Translations = new List<string> { "Title | Subtitle" }
            });

            model.Terms.Add(new I2TermEntry
            {
                Term = "Sprites/Icon",
                TermType = I2TermType.Sprite,
                HasExplicitTermType = true,
                Translations = new List<string> { "icon" }
            });

            PlannedComponentAction component = new PlannedComponentAction
            {
                AssetPath = "Assets/Synthetic/SyntheticLocalizePanel.prefab",
                AssetKind = "Prefab",
                HierarchyPath = "Root/Panel/Title",
                ComponentFileId = 5002,
                TargetComponentFileId = 6002,
                PrimaryTerm = "UI/Title",
                TargetComponentType = TargetComponentKind.TmpText,
                TargetLocalizerType = LocalizerComponentKind.LocalizeStringEvent,
                ScanSource = ComponentScanSource.YamlFallback
            };

            MigrationPlan plan = MigrationPlanner.BuildPlan(
                model,
                new MigrationOptions(),
                null,
                new List<PlannedComponentAction> { component },
                new List<PlannedCSharpUsage>
                {
                    new PlannedCSharpUsage
                    {
                        AssetPath = "Assets/Scripts/Menu.cs",
                        LineNumber = 12,
                        Symbol = "LocalizationManager.GetTranslation",
                        LineSnippet = "string s = LocalizationManager.GetTranslation(\"UI/Title\");",
                        Suggestion = "Replace with a LocalizedString reference."
                    }
                });

            return plan;
        }

        private static MigrationPlan BuildPluralPlan()
        {
            const string original = "{[COUNT]} items\r\n[i2p_One]one item[I2P_ONE]again";

            MigrationPlan plan = new MigrationPlan();
            plan.Entries.Add(new PlannedEntryAction
            {
                TableName = "Dialogue",
                EntryKey = "AppleCount",
                LocaleCode = "en",
                OriginalValue = original,
                ConvertedValue = original,
                IsSmart = false,
                Action = EntryActionKind.SkipManualReview,
                TermType = I2TermType.Text
            });

            plan.ManualReviewItems.Add(new ManualReviewItem(
                ManualReviewCategory.PluralRule,
                ManualReviewSeverity.ActionRequired,
                "Assets/Localization/I2Languages.asset",
                string.Empty,
                "Dialogue/AppleCount",
                "en",
                original,
                "Confirm which argument supplies the count.",
                "The plural tag is duplicated.\nResolve it before switching the component."));

            MigrationPlanner.RecalculateSummary(plan);
            return plan;
        }

        private static MigrationResult BuildSampleResult(MigrationPlan plan)
        {
            MigrationResult result = new MigrationResult
            {
                DryRun = true,
                Succeeded = true,
                Plan = plan
            };

            result.CreatedLocaleAssets.Add("Assets/Localization/Locales/en.asset");
            result.MutatedAssetPaths.Add("Assets/Synthetic/SyntheticLocalizePanel.prefab");
            result.ModifiedEntries = 1;
            result.ModifiedComponents = 1;
            return result;
        }

        private static string NewTempDirectory()
        {
            string path = Path.Combine(
                Path.GetTempPath(),
                "locsuite-m2a-report-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void DeleteDirectory(string path)
        {
            if (path != null && Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }

        [Test]
        public void ExportJson_ProducesValidJson()
        {
            MigrationPlan plan = BuildSamplePlan();
            string json = ReportExporter.ExportJson(plan, BuildSampleResult(plan));

            AssertValidJson(json);
            Assert.That(json.Contains("\"locales\""), Is.True);
            Assert.That(json.Contains("\"entries\""), Is.True);
            Assert.That(json.Contains("\"manualReviewItems\""), Is.True);
        }

        [Test]
        public void ExportJson_IsDeterministicAndOmitsTimestampByDefault()
        {
            MigrationPlan plan = BuildSamplePlan();

            string first = ReportExporter.ExportJson(plan);
            string second = ReportExporter.ExportJson(plan);

            Assert.That(first, Is.EqualTo(second));
            Assert.That(first.Contains("generatedUtc"), Is.False);
            Assert.That(first.Contains("\r"), Is.False);
        }

        [Test]
        public void ExportJson_IncludesTimestampWhenProvided()
        {
            MigrationPlan plan = BuildSamplePlan();

            string json = ReportExporter.ExportJson(plan, null, "2026-12-09T10:00:00Z");

            AssertValidJson(json);
            Assert.That(json.Contains("2026-12-09T10:00:00Z"), Is.True);
        }

        [Test]
        public void ExportJson_IncludesResultBlockOnlyWhenProvided()
        {
            MigrationPlan plan = BuildSamplePlan();

            Assert.That(ReportExporter.ExportJson(plan).Contains("\"result\""), Is.False);

            string withResult = ReportExporter.ExportJson(plan, BuildSampleResult(plan));
            Assert.That(withResult.Contains("\"dryRun\": true"), Is.True);
            Assert.That(withResult.Contains("\"succeeded\": true"), Is.True);
        }

        [Test]
        public void ExportJson_EscapesSpecialCharacters()
        {
            MigrationPlan plan = BuildSamplePlan();
            plan.Entries[0].ConvertedValue = "Line\nBreak \"quoted\" \\ backslash";

            string json = ReportExporter.ExportJson(plan);

            AssertValidJson(json);
            Assert.That(json.Contains("Line\\nBreak \\\"quoted\\\" \\\\ backslash"), Is.True);
        }

        [Test]
        public void ExportMarkdown_ContainsEverySection()
        {
            MigrationPlan plan = BuildSamplePlan();
            string markdown = ReportExporter.ExportMarkdown(plan, BuildSampleResult(plan));

            Assert.That(markdown, Does.Contain("# I2 Localization migration report"));
            Assert.That(markdown, Does.Contain("## Summary"));
            Assert.That(markdown, Does.Contain("## Locales"));
            Assert.That(markdown, Does.Contain("## Tables"));
            Assert.That(markdown, Does.Contain("## Entries"));
            Assert.That(markdown, Does.Contain("## Components"));
            Assert.That(markdown, Does.Contain("## C# usages"));
            Assert.That(markdown, Does.Contain("## Manual review"));
            Assert.That(markdown.Contains("\r"), Is.False);
        }

        [Test]
        public void ExportMarkdown_EscapesTablePipes()
        {
            MigrationPlan plan = BuildSamplePlan();
            string markdown = ReportExporter.ExportMarkdown(plan);

            Assert.That(markdown, Does.Contain("Title \\| Subtitle"));
        }

        [Test]
        public void ExportMarkdown_OmitsTimestampByDefault()
        {
            MigrationPlan plan = BuildSamplePlan();

            string withoutTimestamp = ReportExporter.ExportMarkdown(plan);
            string withTimestamp = ReportExporter.ExportMarkdown(plan, null, "2026-12-09T10:00:00Z");

            Assert.That(withoutTimestamp.Contains("Generated (UTC)"), Is.False);
            Assert.That(withTimestamp, Does.Contain("Generated (UTC): 2026-12-09T10:00:00Z"));
        }

        [Test]
        public void WriteReports_WritesBothFilesWithoutBomAndWithLf()
        {
            MigrationPlan plan = BuildSamplePlan();
            string directory = NewTempDirectory();

            try
            {
                ReportExporter.WriteReports(directory, plan);

                string jsonPath = Path.Combine(directory, "migration-report.json");
                string markdownPath = Path.Combine(directory, "migration-report.md");

                Assert.That(File.Exists(jsonPath), Is.True);
                Assert.That(File.Exists(markdownPath), Is.True);

                byte[] jsonBytes = File.ReadAllBytes(jsonPath);
                Assert.That(jsonBytes.Length > 3, Is.True);
                Assert.That(jsonBytes[0], Is.Not.EqualTo((byte)0xEF));
                AssertValidJson(File.ReadAllText(jsonPath));
                Assert.That(File.ReadAllText(jsonPath).Contains("\r"), Is.False);
                Assert.That(File.ReadAllText(markdownPath).Contains("\r"), Is.False);
            }
            finally
            {
                DeleteDirectory(directory);
            }
        }

        [Test]
        public void WriteReports_SetsReportPathsOnResult()
        {
            MigrationPlan plan = BuildSamplePlan();
            MigrationResult result = BuildSampleResult(plan);
            string directory = NewTempDirectory();

            try
            {
                ReportExporter.WriteReports(directory, plan, result);

                Assert.That(result.JsonReportPath, Is.EqualTo(Path.Combine(directory, "migration-report.json")));
                Assert.That(result.MarkdownReportPath, Is.EqualTo(Path.Combine(directory, "migration-report.md")));
                Assert.That(File.Exists(result.JsonReportPath), Is.True);
                Assert.That(File.Exists(result.MarkdownReportPath), Is.True);
            }
            finally
            {
                DeleteDirectory(directory);
            }
        }

        [Test]
        public void WriteReports_ConsecutiveDryRunsAreByteIdentical()
        {
            MigrationPlan plan = BuildSamplePlan();
            string first = NewTempDirectory();
            string second = NewTempDirectory();

            try
            {
                ReportExporter.WriteReports(first, plan);
                ReportExporter.WriteReports(second, plan);

                Assert.That(
                    File.ReadAllBytes(Path.Combine(first, "migration-report.json")),
                    Is.EqualTo(File.ReadAllBytes(Path.Combine(second, "migration-report.json"))));
                Assert.That(
                    File.ReadAllBytes(Path.Combine(first, "migration-report.md")),
                    Is.EqualTo(File.ReadAllBytes(Path.Combine(second, "migration-report.md"))));
            }
            finally
            {
                DeleteDirectory(first);
                DeleteDirectory(second);
            }
        }

        [Test]
        public void WriteReports_EmptyDirectory_Throws()
        {
            MigrationPlan plan = BuildSamplePlan();

            Assert.Throws<ArgumentException>(delegate
            {
                ReportExporter.WriteReports(string.Empty, plan);
            });
        }

        [Test]
        public void WriteReports_WhenMarkdownWriteFails_LeavesNoOrphanJsonAndResetsPaths()
        {
            MigrationPlan plan = BuildSamplePlan();
            MigrationResult result = BuildSampleResult(plan);
            string directory = NewTempDirectory();
            string markdownCollisionDir = Path.Combine(directory, ReportExporter.MarkdownReportFileName);
            Directory.CreateDirectory(markdownCollisionDir);

            try
            {
                Assert.Catch<Exception>(delegate
                {
                    ReportExporter.WriteReports(directory, plan, result);
                });

                Assert.That(File.Exists(Path.Combine(directory, ReportExporter.JsonReportFileName)), Is.False);
                Assert.That(result.JsonReportPath, Is.Empty);
                Assert.That(result.MarkdownReportPath, Is.Empty);
            }
            finally
            {
                DeleteDirectory(directory);
            }
        }

        [Test]
        public void WriteReports_WhenMarkdownIsLockedAfterJsonPublish_RollsBackJsonAndClearsPaths()
        {
            MigrationPlan plan = BuildSamplePlan();
            string directory = NewTempDirectory();
            string jsonPath = Path.Combine(directory, ReportExporter.JsonReportFileName);
            string markdownPath = Path.Combine(directory, ReportExporter.MarkdownReportFileName);
            byte[] previousJsonBytes = System.Text.Encoding.UTF8.GetBytes("{\"previous\":true}");

            try
            {
                // A directory collision at markdownPath fails after replacedJson = true on every OS
                // (POSIX unlink succeeds on an open FileShare.None file handle on Linux).
                Directory.CreateDirectory(markdownPath);

                MigrationResult freshResult = BuildSampleResult(plan);
                Assert.Catch<Exception>(delegate
                {
                    ReportExporter.WriteReports(directory, plan, freshResult);
                });

                Assert.That(File.Exists(jsonPath), Is.False,
                    "Newly published JSON report must be rolled back when Markdown move/delete fails.");
                Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);
                Assert.That(freshResult.JsonReportPath, Is.Empty);
                Assert.That(freshResult.MarkdownReportPath, Is.Empty);

                File.WriteAllBytes(jsonPath, previousJsonBytes);
                MigrationResult overwriteResult = BuildSampleResult(plan);
                Assert.Catch<Exception>(delegate
                {
                    ReportExporter.WriteReports(directory, plan, overwriteResult);
                });

                Assert.That(File.ReadAllBytes(jsonPath), Is.EqualTo(previousJsonBytes),
                    "Prior JSON report bytes must be restored if Markdown publication fails after JSON replacement.");
                Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);
                Assert.That(overwriteResult.JsonReportPath, Is.Empty);
                Assert.That(overwriteResult.MarkdownReportPath, Is.Empty);

                Directory.Delete(markdownPath, true);
                if (File.Exists(jsonPath))
                {
                    File.Delete(jsonPath);
                }

                if (Path.DirectorySeparatorChar == '\\')
                {
                    MigrationResult lockedFreshResult = BuildSampleResult(plan);
                    using (new FileStream(markdownPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                    {
                        Assert.Catch<Exception>(delegate
                        {
                            ReportExporter.WriteReports(directory, plan, lockedFreshResult);
                        });
                    }

                    Assert.That(File.Exists(jsonPath), Is.False,
                        "Newly published JSON report must be rolled back when locked Markdown blocks deletion.");
                    Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);
                    Assert.That(lockedFreshResult.JsonReportPath, Is.Empty);
                    Assert.That(lockedFreshResult.MarkdownReportPath, Is.Empty);

                    File.WriteAllBytes(jsonPath, previousJsonBytes);
                    MigrationResult lockedOverwriteResult = BuildSampleResult(plan);
                    using (new FileStream(markdownPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                    {
                        Assert.Catch<Exception>(delegate
                        {
                            ReportExporter.WriteReports(directory, plan, lockedOverwriteResult);
                        });
                    }

                    Assert.That(File.ReadAllBytes(jsonPath), Is.EqualTo(previousJsonBytes),
                        "Prior JSON report bytes must be restored when locked Markdown fails after JSON replacement.");
                    Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);
                    Assert.That(lockedOverwriteResult.JsonReportPath, Is.Empty);
                    Assert.That(lockedOverwriteResult.MarkdownReportPath, Is.Empty);
                }
            }
            finally
            {
                DeleteDirectory(directory);
            }
        }

        [Test]
        public void WriteReports_WhenExistingJsonIsExclusivelyLocked_ThrowsAndClearsPaths()
        {
            MigrationPlan plan = BuildSamplePlan();
            MigrationResult result = BuildSampleResult(plan);
            string directory = NewTempDirectory();
            string jsonPath = Path.Combine(directory, ReportExporter.JsonReportFileName);

            try
            {
                byte[] existingBytes = System.Text.Encoding.UTF8.GetBytes("{\"locked\":true}");
                File.WriteAllBytes(jsonPath, existingBytes);

                using (new FileStream(jsonPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.Catch<Exception>(delegate
                    {
                        ReportExporter.WriteReports(directory, plan, result);
                    });
                }

                Assert.That(File.ReadAllBytes(jsonPath), Is.EqualTo(existingBytes));
                Assert.That(result.JsonReportPath, Is.Empty);
                Assert.That(result.MarkdownReportPath, Is.Empty);
            }
            finally
            {
                DeleteDirectory(directory);
            }
        }

        [Test]
        public void ExportMarkdown_IncludesSuggestedActionAndSuggestionColumns()
        {
            MigrationPlan plan = BuildSamplePlan();
            string markdown = ReportExporter.ExportMarkdown(plan);

            Assert.That(markdown, Does.Contain("| Suggested Action |"));
            Assert.That(markdown, Does.Contain("| Suggestion |"));
            Assert.That(markdown, Does.Contain("| Asset | Line | Symbol | Snippet | Suggestion |"));
            Assert.That(
                markdown,
                Does.Contain("| Category | Severity | Asset | Object | Term | Locale | Original | Suggested Action | Details |"));
            Assert.That(markdown, Does.Contain("Replace with a LocalizedString reference."));
            Assert.That(markdown, Does.Contain("Migrate this term by hand"));
        }

        [Test]
        public void ExportJson_PreservesMultilinePluralOriginalValueVerbatim()
        {
            string json = ReportExporter.ExportJson(BuildPluralPlan());

            AssertValidJson(json);
            Assert.That(json, Does.Contain("\"entriesSkipManualReview\": 1"));
            Assert.That(json, Does.Contain("\"action\": \"SkipManualReview\""));

            const string encoded = "{[COUNT]} items\\r\\n[i2p_One]one item[I2P_ONE]again";
            Assert.That(
                Regex.Matches(json, Regex.Escape(encoded)).Count,
                Is.EqualTo(3),
                "The entry original, the entry converted value, and the review row must keep the full decoded value.");
        }

        [Test]
        public void ExportMarkdown_RendersPluralSkipRowsAndFullOriginalCells()
        {
            string markdown = ReportExporter.ExportMarkdown(BuildPluralPlan());

            Assert.That(markdown, Does.Contain("| Entries skipped (manual review) | 1 |"));
            Assert.That(markdown, Does.Contain("| Skipped · plural review required |"));
            Assert.That(
                markdown,
                Does.Contain("| Category | Severity | Asset | Object | Term | Locale | Original | Suggested Action | Details |"));

            const string escapedOriginal = "{[COUNT]} items<br>[i2p_One]one item[I2P_ONE]again";
            Assert.That(
                markdown.Split(new[] { escapedOriginal }, StringSplitOptions.None).Length - 1,
                Is.EqualTo(3),
                "The entry original, the entry converted value, and the review row must keep the full escaped value.");
            Assert.That(
                markdown,
                Does.Contain("The plural tag is duplicated.<br>Resolve it before switching the component."));
            Assert.That(markdown.Contains("\r"), Is.False);
        }

        [Test]
        public void ExportMarkdown_EscapesSuggestedActionPipes()
        {
            MigrationPlan plan = BuildSamplePlan();
            plan.ManualReviewItems.Add(new ManualReviewItem(
                ManualReviewCategory.DuplicateTerm,
                ManualReviewSeverity.Warning,
                "Assets/Synthetic/I2Languages.asset",
                string.Empty,
                "UI/Title",
                "en",
                string.Empty,
                "Rename A | B",
                "Two terms collide."));

            string markdown = ReportExporter.ExportMarkdown(plan);

            Assert.That(markdown, Does.Contain("Rename A \\| B"));
        }

        [Test]
        public void WriteReports_RecordsReportPathsInsideWrittenFiles()
        {
            MigrationPlan plan = BuildSamplePlan();
            MigrationResult result = BuildSampleResult(plan);
            string directory = NewTempDirectory();

            try
            {
                ReportExporter.WriteReports(directory, plan, result);

                string json = File.ReadAllText(result.JsonReportPath);
                string markdown = File.ReadAllText(result.MarkdownReportPath);

                Assert.That(result.JsonReportPath, Is.Not.Empty);
                Assert.That(result.MarkdownReportPath, Is.Not.Empty);
                AssertValidJson(json);
                Assert.That(json, Does.Contain("jsonReportPath"));
                Assert.That(json, Does.Contain("markdownReportPath"));
                Assert.That(json, Does.Contain(result.JsonReportPath.Replace("\\", "\\\\")));
                Assert.That(markdown, Does.Contain(result.JsonReportPath));
                Assert.That(markdown, Does.Contain(result.MarkdownReportPath));
            }
            finally
            {
                DeleteDirectory(directory);
            }
        }

        [Test]
        public void Export_ReportsExplicitRunStatus()
        {
            MigrationPlan plan = BuildSamplePlan();

            MigrationResult dryRun = BuildSampleResult(plan);
            string dryJson = ReportExporter.ExportJson(plan, dryRun);
            string dryMarkdown = ReportExporter.ExportMarkdown(plan, dryRun);
            AssertValidJson(dryJson);
            Assert.That(dryJson, Does.Contain("\"status\": \"DryRun\""));
            Assert.That(dryMarkdown, Does.Contain("- Status: Dry-run"));

            MigrationResult succeeded = BuildSampleResult(plan);
            succeeded.DryRun = false;
            MigrationPlan cleanPlan = new MigrationPlan();
            cleanPlan.Entries.Add(new PlannedEntryAction
            {
                TableName = "UI",
                EntryKey = "Title",
                LocaleCode = "en",
                OriginalValue = "Title",
                ConvertedValue = "Title",
                Action = EntryActionKind.Add
            });
            MigrationPlanner.RecalculateSummary(cleanPlan);
            string succeededJson = ReportExporter.ExportJson(cleanPlan, succeeded);
            string succeededMarkdown = ReportExporter.ExportMarkdown(cleanPlan, succeeded);
            AssertValidJson(succeededJson);
            Assert.That(succeededJson, Does.Contain("\"status\": \"Succeeded\""));
            Assert.That(succeededMarkdown, Does.Contain("- Status: Succeeded"));

            MigrationPlanSummary heldSummary = new MigrationPlanSummary
            {
                EntriesSkipManualReview = 1,
                ReviewActionRequiredCount = 1
            };
            plan.Summary = heldSummary;

            MigrationResult held = BuildSampleResult(plan);
            held.DryRun = false;
            string heldJson = ReportExporter.ExportJson(plan, held);
            string heldMarkdown = ReportExporter.ExportMarkdown(plan, held);
            AssertValidJson(heldJson);
            Assert.That(heldJson, Does.Contain("\"status\": \"AppliedWithManualReview\""));
            Assert.That(heldMarkdown, Does.Contain("- Status: Applied with manual review"));

            MigrationResult failed = BuildSampleResult(plan);
            failed.DryRun = false;
            failed.Succeeded = false;
            failed.Errors.Add("boom");
            string failedJson = ReportExporter.ExportJson(plan, failed);
            string failedMarkdown = ReportExporter.ExportMarkdown(plan, failed);
            AssertValidJson(failedJson);
            Assert.That(failedJson, Does.Contain("\"status\": \"Failed\""));
            Assert.That(failedMarkdown, Does.Contain("- Status: Failed"));
        }

        [Test]
        public void Export_EmptyPlan_IsStillValid()
        {
            MigrationPlan plan = new MigrationPlan();

            AssertValidJson(ReportExporter.ExportJson(plan));
            Assert.That(ReportExporter.ExportMarkdown(plan), Does.Contain("_None._"));
        }

        private static void AssertValidJson(string json)
        {
            Assert.That(json, Is.Not.Null);
            int index = 0;
            SkipWhitespace(json, ref index);
            ParseJsonValue(json, ref index);
            SkipWhitespace(json, ref index);
            Assert.That(index, Is.EqualTo(json.Length), "Unexpected trailing content in JSON at index " + index + ".");
        }

        private static void SkipWhitespace(string json, ref int index)
        {
            while (index < json.Length)
            {
                char c = json[index];
                if (c != ' ' && c != '\t' && c != '\n' && c != '\r')
                {
                    return;
                }

                index++;
            }
        }

        private static void ParseJsonValue(string json, ref int index)
        {
            Assert.That(index, Is.LessThan(json.Length), "Unexpected end of JSON.");

            char c = json[index];
            if (c == '{')
            {
                ParseJsonObject(json, ref index);
                return;
            }

            if (c == '[')
            {
                ParseJsonArray(json, ref index);
                return;
            }

            if (c == '"')
            {
                ParseJsonString(json, ref index);
                return;
            }

            if (c == 't')
            {
                ExpectLiteral(json, ref index, "true");
                return;
            }

            if (c == 'f')
            {
                ExpectLiteral(json, ref index, "false");
                return;
            }

            if (c == 'n')
            {
                ExpectLiteral(json, ref index, "null");
                return;
            }

            ParseJsonNumber(json, ref index);
        }

        private static void ParseJsonObject(string json, ref int index)
        {
            Expect(json, ref index, '{');
            SkipWhitespace(json, ref index);
            if (Peek(json, index) == '}')
            {
                index++;
                return;
            }

            while (true)
            {
                SkipWhitespace(json, ref index);
                ParseJsonString(json, ref index);
                SkipWhitespace(json, ref index);
                Expect(json, ref index, ':');
                SkipWhitespace(json, ref index);
                ParseJsonValue(json, ref index);
                SkipWhitespace(json, ref index);

                char next = Peek(json, index);
                index++;
                if (next == '}')
                {
                    return;
                }

                Assert.That(next, Is.EqualTo(','), "Expected ',' or '}' in JSON object.");
            }
        }

        private static void ParseJsonArray(string json, ref int index)
        {
            Expect(json, ref index, '[');
            SkipWhitespace(json, ref index);
            if (Peek(json, index) == ']')
            {
                index++;
                return;
            }

            while (true)
            {
                SkipWhitespace(json, ref index);
                ParseJsonValue(json, ref index);
                SkipWhitespace(json, ref index);

                char next = Peek(json, index);
                index++;
                if (next == ']')
                {
                    return;
                }

                Assert.That(next, Is.EqualTo(','), "Expected ',' or ']' in JSON array.");
            }
        }

        private static void ParseJsonString(string json, ref int index)
        {
            Expect(json, ref index, '"');
            while (index < json.Length)
            {
                char c = json[index];
                if (c == '"')
                {
                    index++;
                    return;
                }

                if (c == '\\')
                {
                    index++;
                    Assert.That(index, Is.LessThan(json.Length), "Unterminated escape in JSON string.");
                    char escape = json[index];
                    Assert.That(
                        escape == '"' || escape == '\\' || escape == '/' ||
                        escape == 'b' || escape == 'f' || escape == 'n' ||
                        escape == 'r' || escape == 't' || escape == 'u',
                        Is.True,
                        "Invalid JSON escape '\\" + escape + "'.");
                    if (escape == 'u')
                    {
                        Assert.That(index + 4, Is.LessThan(json.Length), "Truncated unicode escape.");
                        for (int i = 1; i <= 4; i++)
                        {
                            Assert.That(Uri.IsHexDigit(json[index + i]), Is.True, "Invalid unicode escape digit.");
                        }

                        index += 4;
                    }

                    index++;
                    continue;
                }

                Assert.That(c >= ' ' || c == '\n' || c == '\r' || c == '\t', Is.True, "Raw control character in JSON string.");
                index++;
            }

            Assert.Fail("Unterminated JSON string.");
        }

        private static void ParseJsonNumber(string json, ref int index)
        {
            int start = index;
            if (Peek(json, index) == '-')
            {
                index++;
            }

            while (index < json.Length)
            {
                char c = json[index];
                bool digit = c >= '0' && c <= '9';
                if (!digit && c != '.' && c != 'e' && c != 'E' && c != '+' && c != '-')
                {
                    break;
                }

                index++;
            }

            Assert.That(index, Is.GreaterThan(start), "Expected a JSON number.");
        }

        private static void ExpectLiteral(string json, ref int index, string literal)
        {
            Assert.That(
                index + literal.Length <= json.Length &&
                string.CompareOrdinal(json, index, literal, 0, literal.Length) == 0,
                Is.True,
                "Expected literal '" + literal + "' at index " + index + ".");
            index += literal.Length;
        }

        private static void Expect(string json, ref int index, char expected)
        {
            Assert.That(index, Is.LessThan(json.Length), "Unexpected end of JSON.");
            Assert.That(json[index], Is.EqualTo(expected), "Expected '" + expected + "' at index " + index + ".");
            index++;
        }

        private static char Peek(string json, int index)
        {
            return index < json.Length ? json[index] : '\0';
        }
    }
}
