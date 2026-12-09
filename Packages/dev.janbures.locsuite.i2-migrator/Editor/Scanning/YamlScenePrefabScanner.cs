using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using LocSuite.I2Migrator.Editor.Model;

namespace LocSuite.I2Migrator.Editor.Scanning
{
    /// <summary>
    /// Result of scanning one scene or prefab.
    /// </summary>
    public sealed class YamlSceneScanResult
    {
        /// <summary>Project-relative asset path that was scanned.</summary>
        public string AssetPath { get; set; } = string.Empty;

        /// <summary>Asset kind label: "Prefab", "Scene", "Asset", or "Unknown".</summary>
        public string AssetKind { get; set; } = string.Empty;

        /// <summary>Planned components, sorted by asset path, hierarchy path, then file ID.</summary>
        public List<PlannedComponentAction> Components { get; set; } = new List<PlannedComponentAction>();

        /// <summary>Structured findings that need a human decision.</summary>
        public List<ManualReviewItem> ManualReviewItems { get; set; } = new List<ManualReviewItem>();

        /// <summary>Deterministic, human-readable scanner warnings.</summary>
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// Clean-room reader for the subset of Unity YAML that scenes and prefabs use. It finds I2
    /// <c>Localize</c> components by their serialized shape only, so it never needs I2 assemblies
    /// (or I2 script GUIDs) to classify an object.
    /// </summary>
    public static class YamlScenePrefabScanner
    {
        private const int MaxHierarchyDepth = 512;

        /// <summary>
        /// Scans Unity YAML content. <paramref name="assetPath"/> is used for reporting only and
        /// may be <c>null</c>.
        /// </summary>
        public static YamlSceneScanResult Scan(
            string yamlContent,
            string assetPath = null,
            string assetKind = null)
        {
            if (yamlContent == null)
            {
                throw new ArgumentNullException(nameof(yamlContent));
            }

            string path = assetPath ?? string.Empty;
            YamlSceneScanResult result = new YamlSceneScanResult
            {
                AssetPath = path,
                AssetKind = string.IsNullOrEmpty(assetKind) ? DetectAssetKind(path) : assetKind
            };

            List<Document> documents = ReadDocuments(yamlContent);
            SceneIndex index = new SceneIndex();
            for (int i = 0; i < documents.Count; i++)
            {
                index.Add(documents[i]);
            }

            HashSet<string> warned = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < documents.Count; i++)
            {
                Document document = documents[i];
                if (document.ClassId != 114 || document.Stripped || document.Body == null)
                {
                    continue;
                }

                if (!IsLocalizeComponent(document.Body))
                {
                    continue;
                }

                PlannedComponentAction component = BuildComponent(document, index, result, warned);
                result.Components.Add(component);
            }

            result.Components.Sort(CompareComponents);
            result.ManualReviewItems.Sort(CompareReviewItems);
            result.Warnings.Sort(StringComparer.Ordinal);
            return result;
        }

        /// <summary>
        /// Reads and scans a Unity YAML file. The asset kind is derived from the extension when
        /// <paramref name="assetPath"/> is not supplied.
        /// </summary>
        public static YamlSceneScanResult ScanFile(string fullPath, string assetPath = null)
        {
            if (string.IsNullOrEmpty(fullPath))
            {
                throw new ArgumentException("A Unity YAML file path is required.", nameof(fullPath));
            }

            string content = File.ReadAllText(fullPath);
            string reportedPath = string.IsNullOrEmpty(assetPath) ? fullPath : assetPath;
            return Scan(content, reportedPath);
        }

        private static PlannedComponentAction BuildComponent(
            Document document,
            SceneIndex index,
            YamlSceneScanResult result,
            HashSet<string> warned)
        {
            YamlNode body = document.Body;
            long gameObjectId = GetFileId(body.Get("m_GameObject"));
            string hierarchyPath = index.BuildHierarchyPath(gameObjectId, result.Warnings, warned);
            string hierarchyIndexPath = index.BuildHierarchyIndexPath(gameObjectId);

            string primaryTerm = GetScalar(body, "mTerm");
            string secondaryTerm = GetScalar(body, "mTermSecondary");

            PlannedComponentAction component = new PlannedComponentAction
            {
                AssetPath = result.AssetPath,
                AssetKind = result.AssetKind,
                HierarchyPath = hierarchyPath,
                HierarchyIndexPath = hierarchyIndexPath,
                GameObjectFileId = gameObjectId,
                ComponentFileId = document.FileId,
                PrimaryTerm = primaryTerm,
                SecondaryTerm = secondaryTerm,
                ScanSource = ComponentScanSource.YamlFallback
            };

            GameObjectInfo gameObject;
            List<long> componentIds = index.TryGetGameObject(gameObjectId, out gameObject)
                ? gameObject.ComponentFileIds
                : new List<long>();

            ClassifyTarget(document.FileId, componentIds, index, component);
            ReadExistingLocalizer(document.FileId, gameObjectId, index, component);

            if (!string.IsNullOrEmpty(secondaryTerm))
            {
                result.ManualReviewItems.Add(new ManualReviewItem(
                    ManualReviewCategory.SecondaryTermFontOverride,
                    ManualReviewSeverity.ActionRequired,
                    result.AssetPath,
                    hierarchyPath,
                    primaryTerm,
                    string.Empty,
                    secondaryTerm,
                    "Rebuild the per-language font or sprite swap with a LocSuite asset table or a LocalizedFont variable.",
                    "I2 switches fonts through mTermSecondary. Unity Localization has no direct equivalent, " +
                    "so this object needs a per-language font asset before the I2 component can be removed."));
            }

            if (HasCallbackListener(body))
            {
                component.HasCallback = true;
                result.ManualReviewItems.Add(new ManualReviewItem(
                    ManualReviewCategory.CustomCallback,
                    ManualReviewSeverity.ActionRequired,
                    result.AssetPath,
                    hierarchyPath,
                    primaryTerm,
                    string.Empty,
                    DescribeCallback(body),
                    "Move the callback to the StringChanged or AssetChanged event of the new localizer.",
                    "I2 LocalizeCallBack listeners run after the term changes. The replacement event fires " +
                    "with a different signature, so the handler needs a manual review."));
            }

            if (component.TargetComponentType == TargetComponentKind.Unknown)
            {
                result.ManualReviewItems.Add(new ManualReviewItem(
                    ManualReviewCategory.MissingComponentTarget,
                    ManualReviewSeverity.ActionRequired,
                    result.AssetPath,
                    hierarchyPath,
                    primaryTerm,
                    string.Empty,
                    component.PrimaryTerm,
                    "Add a TMP_Text, UI.Text, UI.Image, or SpriteRenderer to the object before migrating.",
                    "No sibling component on this GameObject can receive a localized value, so the I2 " +
                    "Localize component cannot be replaced automatically."));
            }
            else if (component.HasAmbiguousTarget)
            {
                result.ManualReviewItems.Add(new ManualReviewItem(
                    ManualReviewCategory.MissingComponentTarget,
                    ManualReviewSeverity.ActionRequired,
                    result.AssetPath,
                    hierarchyPath,
                    primaryTerm,
                    string.Empty,
                    component.TargetComponentType.ToString(),
                    "Keep exactly one compatible target component on this GameObject, then re-run the scan.",
                    "More than one compatible target component (TMP_Text, UI.Text, UI.Image, or " +
                    "SpriteRenderer) sits on this GameObject, so the migrator cannot pick a sibling safely."));
            }

            return component;
        }

        private static void ClassifyTarget(
            long componentId,
            List<long> componentIds,
            SceneIndex index,
            PlannedComponentAction component)
        {
            int compatibleCount = 0;
            for (int i = 0; i < componentIds.Count; i++)
            {
                long candidateId = componentIds[i];
                if (candidateId == componentId)
                {
                    continue;
                }

                Document candidate;
                if (!index.TryGetDocument(candidateId, out candidate) || candidate.Stripped || candidate.Body == null)
                {
                    continue;
                }

                TargetComponentKind kind;
                if (candidate.ClassId == 212)
                {
                    kind = TargetComponentKind.SpriteRenderer;
                }
                else if (candidate.ClassId == 114)
                {
                    kind = ClassifyMonoBehaviour(candidate.Body);
                }
                else
                {
                    continue;
                }

                if (kind == TargetComponentKind.Unknown)
                {
                    continue;
                }

                compatibleCount++;
                if (compatibleCount == 1)
                {
                    component.TargetComponentFileId = candidateId;
                    component.TargetComponentType = kind;
                    component.TargetLocalizerType = kind == TargetComponentKind.UiImage ||
                                                    kind == TargetComponentKind.SpriteRenderer
                        ? LocalizerComponentKind.LocalizeSpriteEvent
                        : LocalizerComponentKind.LocalizeStringEvent;
                }
            }

            if (compatibleCount == 0)
            {
                component.TargetComponentType = TargetComponentKind.Unknown;
                component.TargetLocalizerType = LocalizerComponentKind.None;
                return;
            }

            if (compatibleCount > 1)
            {
                component.HasAmbiguousTarget = true;
            }
        }

        private static TargetComponentKind ClassifyMonoBehaviour(YamlNode body)
        {
            if (HasKey(body, "m_text") &&
                (HasKey(body, "m_fontAsset") || HasKey(body, "m_isRightToLeft") || HasKey(body, "m_enableAutoSizing")))
            {
                return TargetComponentKind.TmpText;
            }

            if (HasKey(body, "m_Text") && (HasKey(body, "m_FontData") || HasKey(body, "m_SupportRichText")))
            {
                return TargetComponentKind.LegacyText;
            }

            if (HasKey(body, "m_Sprite") &&
                (HasKey(body, "m_Type") || HasKey(body, "m_FillMethod") || HasKey(body, "m_PreserveAspect")))
            {
                return TargetComponentKind.UiImage;
            }

            return TargetComponentKind.Unknown;
        }

        private static void ReadExistingLocalizer(
            long localizeFileId,
            long gameObjectId,
            SceneIndex index,
            PlannedComponentAction component)
        {
            LocalizerComponentKind desired = component.TargetLocalizerType;
            if (desired == LocalizerComponentKind.None)
            {
                return;
            }

            List<Document> locals = index.GetMonoBehaviours(gameObjectId);
            for (int i = 0; i < locals.Count; i++)
            {
                Document candidate = locals[i];
                if (candidate.FileId == localizeFileId || candidate.Body == null)
                {
                    continue;
                }

                YamlNode reference;
                YamlNode eventNode;
                if (!TryReadLocalizer(candidate.Body, desired, out reference, out eventNode))
                {
                    continue;
                }

                string tableName;
                string entryKey;
                ReadLocalizedReference(reference, out tableName, out entryKey);

                component.HasExistingLocalizer = true;
                component.ExistingLocalizerType = desired;
                component.ExistingLocalizerTable = tableName;
                component.ExistingLocalizerKey = entryKey;
                component.ExistingListenerCount = CountListeners(eventNode);
                component.ExistingListenerMatchesTarget = HasMatchingListener(
                    eventNode,
                    desired,
                    component.TargetComponentFileId);
                return;
            }
        }

        private static bool TryReadLocalizer(
            YamlNode body,
            LocalizerComponentKind desired,
            out YamlNode reference,
            out YamlNode eventNode)
        {
            reference = null;
            eventNode = null;

            if (desired == LocalizerComponentKind.LocalizeStringEvent)
            {
                if (!HasKey(body, "m_StringReference") || !HasKey(body, "m_UpdateString"))
                {
                    return false;
                }

                reference = body.Get("m_StringReference");
                eventNode = body.Get("m_UpdateString");
                return true;
            }

            if (desired == LocalizerComponentKind.LocalizeSpriteEvent)
            {
                if (!HasKey(body, "m_AssetReference") || !HasKey(body, "m_UpdateAsset"))
                {
                    return false;
                }

                reference = body.Get("m_AssetReference");
                eventNode = body.Get("m_UpdateAsset");
                return true;
            }

            return false;
        }

        private static void ReadLocalizedReference(YamlNode reference, out string tableName, out string entryKey)
        {
            tableName = string.Empty;
            entryKey = string.Empty;
            if (reference == null)
            {
                return;
            }

            YamlNode tableReference = reference.Get("m_TableReference");
            YamlNode entryReference = reference.Get("m_TableEntryReference");
            tableName = GetScalar(tableReference, "m_TableCollectionName");
            entryKey = GetScalar(entryReference, "m_Key");
            if (string.IsNullOrEmpty(entryKey))
            {
                string keyId = GetScalar(entryReference, "m_KeyId");
                if (!string.IsNullOrEmpty(keyId) && keyId != "0")
                {
                    entryKey = keyId;
                }
            }
        }

        private static int CountListeners(YamlNode eventNode)
        {
            YamlNode calls = GetPersistentCalls(eventNode);
            return calls != null && calls.IsSequence ? calls.Sequence.Count : 0;
        }

        private static bool HasMatchingListener(
            YamlNode eventNode,
            LocalizerComponentKind localizerKind,
            long targetComponentFileId)
        {
            YamlNode calls = GetPersistentCalls(eventNode);
            if (calls == null || !calls.IsSequence)
            {
                return false;
            }

            string expectedMethod = localizerKind == LocalizerComponentKind.LocalizeSpriteEvent
                ? "set_sprite"
                : "set_text";

            for (int i = 0; i < calls.Sequence.Count; i++)
            {
                YamlNode call = calls.Sequence[i];
                if (call == null)
                {
                    continue;
                }

                if (!string.Equals(GetScalar(call, "m_MethodName"), expectedMethod, StringComparison.Ordinal))
                {
                    continue;
                }

                // A missing or default m_CallState is "RuntimeOnly" or "EditorAndRuntime" only when
                // the source writes an explicit 2; anything else must not count as wired.
                int callState;
                if (!int.TryParse(
                        GetScalar(call, "m_CallState"),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out callState) ||
                    callState != 2)
                {
                    continue;
                }

                if (targetComponentFileId != 0 &&
                    GetFileId(call.Get("m_Target")) != targetComponentFileId)
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        private static YamlNode GetPersistentCalls(YamlNode eventNode)
        {
            if (eventNode == null)
            {
                return null;
            }

            YamlNode persistentCalls = eventNode.Get("m_PersistentCalls");
            if (persistentCalls == null)
            {
                return null;
            }

            return persistentCalls.Get("m_Calls");
        }

        private static bool HasCallbackListener(YamlNode body)
        {
            YamlNode callback = body.Get("LocalizeCallBack");
            if (callback == null)
            {
                return false;
            }

            YamlNode persistentCalls = callback.Get("m_PersistentCalls");
            YamlNode calls = persistentCalls != null ? persistentCalls.Get("m_Calls") : null;
            if (calls == null || !calls.IsSequence)
            {
                return false;
            }

            for (int i = 0; i < calls.Sequence.Count; i++)
            {
                YamlNode call = calls.Sequence[i];
                if (call == null)
                {
                    continue;
                }

                if (GetFileId(call.Get("m_Target")) != 0)
                {
                    return true;
                }

                if (!string.IsNullOrEmpty(GetScalar(call, "m_MethodName")))
                {
                    return true;
                }
            }

            return false;
        }

        private static string DescribeCallback(YamlNode body)
        {
            YamlNode callback = body.Get("LocalizeCallBack");
            YamlNode persistentCalls = callback != null ? callback.Get("m_PersistentCalls") : null;
            YamlNode calls = persistentCalls != null ? persistentCalls.Get("m_Calls") : null;
            if (calls == null || !calls.IsSequence || calls.Sequence.Count == 0)
            {
                return "LocalizeCallBack";
            }

            YamlNode first = calls.Sequence[0];
            string methodName = GetScalar(first, "m_MethodName");
            long target = GetFileId(first != null ? first.Get("m_Target") : null);
            return "m_Target=" + target.ToString(CultureInfo.InvariantCulture) +
                   (string.IsNullOrEmpty(methodName) ? string.Empty : ", m_MethodName=" + methodName);
        }

        private static bool IsLocalizeComponent(YamlNode body)
        {
            if (body == null || !body.IsMapping || !HasKey(body, "mTerm"))
            {
                return false;
            }

            return HasKey(body, "mTermSecondary") ||
                   HasKey(body, "PrimaryTermModifier") ||
                   HasKey(body, "LocalizeCallBack") ||
                   HasKey(body, "CorrectRTL") ||
                   HasKey(body, "mLocalizeOnAwake") ||
                   HasKey(body, "FinalTerm");
        }

        private static int CompareComponents(PlannedComponentAction left, PlannedComponentAction right)
        {
            int compare = string.CompareOrdinal(left.AssetPath, right.AssetPath);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.HierarchyPath, right.HierarchyPath);
            if (compare != 0)
            {
                return compare;
            }

            return left.ComponentFileId.CompareTo(right.ComponentFileId);
        }

        private static int CompareReviewItems(ManualReviewItem left, ManualReviewItem right)
        {
            int compare = left.Category.CompareTo(right.Category);
            if (compare != 0)
            {
                return compare;
            }

            compare = left.Severity.CompareTo(right.Severity);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.SourcePath, right.SourcePath);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.ObjectPath, right.ObjectPath);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.TermKey, right.TermKey);
            if (compare != 0)
            {
                return compare;
            }

            return string.CompareOrdinal(left.OriginalValue, right.OriginalValue);
        }

        private static string DetectAssetKind(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return "Unknown";
            }

            string extension = Path.GetExtension(assetPath);
            if (string.Equals(extension, ".prefab", StringComparison.OrdinalIgnoreCase))
            {
                return "Prefab";
            }

            if (string.Equals(extension, ".unity", StringComparison.OrdinalIgnoreCase))
            {
                return "Scene";
            }

            if (string.Equals(extension, ".asset", StringComparison.OrdinalIgnoreCase))
            {
                return "Asset";
            }

            return "Unknown";
        }

        private static bool HasKey(YamlNode node, string key)
        {
            return node != null && node.IsMapping && node.Get(key) != null;
        }

        private static string GetScalar(YamlNode node, string key)
        {
            if (node == null)
            {
                return string.Empty;
            }

            YamlNode value = node.Get(key);
            if (value == null || !value.IsScalar)
            {
                return string.Empty;
            }

            return value.ScalarValue ?? string.Empty;
        }

        private static long GetFileId(YamlNode node)
        {
            if (node == null)
            {
                return 0;
            }

            if (node.IsMapping)
            {
                return ParseLong(GetScalar(node, "fileID"));
            }

            if (!node.IsScalar)
            {
                return 0;
            }

            string text = node.ScalarValue ?? string.Empty;
            int marker = text.IndexOf("fileID", StringComparison.Ordinal);
            if (marker < 0)
            {
                return ParseLong(text);
            }

            int index = marker + "fileID".Length;
            while (index < text.Length && text[index] != ':')
            {
                index++;
            }

            index++;
            return ParseLong(text.Substring(index));
        }

        private static int ParseInt(string text)
        {
            long value = ParseLong(text);
            if (value > int.MaxValue)
            {
                return int.MaxValue;
            }

            if (value < int.MinValue)
            {
                return int.MinValue;
            }

            return (int)value;
        }

        private static long ParseLong(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            int start = 0;
            while (start < text.Length && (text[start] == ' ' || text[start] == '\t'))
            {
                start++;
            }

            int end = start;
            if (end < text.Length && (text[end] == '-' || text[end] == '+'))
            {
                end++;
            }

            while (end < text.Length && text[end] >= '0' && text[end] <= '9')
            {
                end++;
            }

            if (end <= start)
            {
                return 0;
            }

            long value;
            if (long.TryParse(
                    text.Substring(start, end - start),
                    NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture,
                    out value))
            {
                return value;
            }

            return 0;
        }

        private static List<Document> ReadDocuments(string content)
        {
            List<Document> documents = new List<Document>();
            List<YamlLine> current = new List<YamlLine>();
            string normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] rawLines = normalized.Split('\n');

            DocumentHeader header = new DocumentHeader();
            for (int i = 0; i < rawLines.Length; i++)
            {
                string raw = rawLines[i];
                if (raw.Length > 0 && raw[0] == '\uFEFF')
                {
                    raw = raw.Substring(1);
                }

                if (raw.StartsWith("%", StringComparison.Ordinal))
                {
                    continue;
                }

                if (raw.StartsWith("---", StringComparison.Ordinal))
                {
                    FlushDocument(documents, current, header);
                    current = new List<YamlLine>();
                    header = ParseHeader(raw);
                    continue;
                }

                int indent = 0;
                while (indent < raw.Length && (raw[indent] == ' ' || raw[indent] == '\t'))
                {
                    indent++;
                }

                string text = raw.Substring(indent).TrimEnd(' ', '\t');
                current.Add(new YamlLine
                {
                    Indent = indent,
                    Text = text,
                    IsBlank = text.Length == 0,
                    IsComment = text.StartsWith("#", StringComparison.Ordinal)
                });
            }

            FlushDocument(documents, current, header);
            return documents;
        }

        private static void FlushDocument(List<Document> documents, List<YamlLine> lines, DocumentHeader header)
        {
            if (lines == null || lines.Count == 0)
            {
                return;
            }

            int index = 0;
            YamlNode root = ParseMapping(lines, ref index, FirstContentIndent(lines));
            if (root == null || !root.IsMapping || root.Map.Count == 0)
            {
                return;
            }

            YamlNode body = root.Map[0].Value;
            if (body == null || !body.IsMapping)
            {
                return;
            }

            documents.Add(new Document
            {
                ClassId = header.ClassId,
                FileId = header.FileId,
                Stripped = header.Stripped,
                Body = body
            });
        }

        private static int FirstContentIndent(List<YamlLine> lines)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (!lines[i].IsBlank && !lines[i].IsComment)
                {
                    return lines[i].Indent;
                }
            }

            return 0;
        }

        private static DocumentHeader ParseHeader(string line)
        {
            DocumentHeader header = new DocumentHeader();
            int classMarker = line.IndexOf("!u!", StringComparison.Ordinal);
            if (classMarker >= 0)
            {
                int index = classMarker + 3;
                int start = index;
                while (index < line.Length && line[index] >= '0' && line[index] <= '9')
                {
                    index++;
                }

                if (index > start)
                {
                    int classId;
                    if (int.TryParse(
                            line.Substring(start, index - start),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out classId))
                    {
                        header.ClassId = classId;
                    }
                }
            }

            int ampersand = line.IndexOf('&');
            if (ampersand >= 0)
            {
                header.FileId = ParseLong(line.Substring(ampersand + 1));
            }

            header.Stripped = line.IndexOf(" stripped", StringComparison.Ordinal) >= 0;
            return header;
        }

        private static YamlNode ParseMapping(List<YamlLine> lines, ref int index, int indent)
        {
            YamlNode node = YamlNode.NewMapping();
            while (true)
            {
                SkipTrivia(lines, ref index);
                if (index >= lines.Count)
                {
                    break;
                }

                YamlLine line = lines[index];
                if (line.Indent != indent || IsSequenceItem(line.Text))
                {
                    break;
                }

                string key;
                string rest;
                if (!SplitKey(line.Text, out key, out rest))
                {
                    index++;
                    continue;
                }

                index++;
                YamlNode value;
                if (rest.Length == 0)
                {
                    value = ParseChild(lines, ref index, indent);
                }
                else
                {
                    value = YamlNode.NewScalar(Unquote(rest));
                }

                node.Map.Add(new KeyValuePair<string, YamlNode>(key, value));
            }

            return node;
        }

        private static YamlNode ParseChild(List<YamlLine> lines, ref int index, int parentIndent)
        {
            SkipTrivia(lines, ref index);
            if (index >= lines.Count)
            {
                return YamlNode.NewScalar(string.Empty);
            }

            YamlLine line = lines[index];
            if (line.Indent > parentIndent)
            {
                return ParseBlock(lines, ref index, line.Indent);
            }

            if (line.Indent == parentIndent && IsSequenceItem(line.Text))
            {
                return ParseSequence(lines, ref index, parentIndent);
            }

            return YamlNode.NewScalar(string.Empty);
        }

        private static YamlNode ParseSequence(List<YamlLine> lines, ref int index, int indent)
        {
            YamlNode node = YamlNode.NewSequence();
            while (true)
            {
                SkipTrivia(lines, ref index);
                if (index >= lines.Count)
                {
                    break;
                }

                YamlLine line = lines[index];
                if (line.Indent != indent || !IsSequenceItem(line.Text))
                {
                    break;
                }

                string content = line.Text.Length > 1 ? line.Text.Substring(1).TrimStart() : string.Empty;
                if (content.Length == 0)
                {
                    node.Sequence.Add(YamlNode.NewScalar(string.Empty));
                    index++;
                    continue;
                }

                if (IsSequenceItem(content))
                {
                    lines[index] = new YamlLine
                    {
                        Indent = indent + 2,
                        Text = content,
                        IsBlank = false,
                        IsComment = false
                    };

                    node.Sequence.Add(ParseSequence(lines, ref index, indent + 2));
                    continue;
                }

                string key;
                string rest;
                if (SplitKey(content, out key, out rest))
                {
                    lines[index] = new YamlLine
                    {
                        Indent = indent + 2,
                        Text = content,
                        IsBlank = false,
                        IsComment = false
                    };

                    node.Sequence.Add(ParseMapping(lines, ref index, indent + 2));
                    continue;
                }

                node.Sequence.Add(YamlNode.NewScalar(Unquote(content)));
                index++;
            }

            return node;
        }

        private static YamlNode ParseBlock(List<YamlLine> lines, ref int index, int indent)
        {
            SkipTrivia(lines, ref index);
            if (index >= lines.Count)
            {
                return YamlNode.NewScalar(string.Empty);
            }

            if (IsSequenceItem(lines[index].Text))
            {
                return ParseSequence(lines, ref index, indent);
            }

            return ParseMapping(lines, ref index, indent);
        }

        private static void SkipTrivia(List<YamlLine> lines, ref int index)
        {
            while (index < lines.Count && (lines[index].IsBlank || lines[index].IsComment))
            {
                index++;
            }
        }

        private static bool IsSequenceItem(string text)
        {
            return text.Length > 0 && text[0] == '-' &&
                   (text.Length == 1 || text[1] == ' ' || text[1] == '\t');
        }

        private static bool SplitKey(string text, out string key, out string rest)
        {
            key = string.Empty;
            rest = string.Empty;
            int depth = 0;
            char quote = '\0';
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quote != '\0')
                {
                    if (c == quote)
                    {
                        quote = '\0';
                    }

                    continue;
                }

                if (c == '\'' || c == '"')
                {
                    quote = c;
                    continue;
                }

                if (c == '{' || c == '[')
                {
                    depth++;
                    continue;
                }

                if (c == '}' || c == ']')
                {
                    depth--;
                    continue;
                }

                if (c == ':' && depth == 0)
                {
                    key = text.Substring(0, i).Trim();
                    rest = text.Substring(i + 1).Trim();
                    return key.Length > 0;
                }
            }

            return false;
        }

        private static string Unquote(string value)
        {
            if (value == null)
            {
                return string.Empty;
            }

            string trimmed = value.Trim();
            if (trimmed.Length >= 2)
            {
                if (trimmed[0] == '\'' && trimmed[trimmed.Length - 1] == '\'')
                {
                    return trimmed.Substring(1, trimmed.Length - 2).Replace("''", "'");
                }

                if (trimmed[0] == '"' && trimmed[trimmed.Length - 1] == '"')
                {
                    StringBuilder builder = new StringBuilder(trimmed.Length);
                    for (int i = 1; i < trimmed.Length - 1; i++)
                    {
                        char c = trimmed[i];
                        if (c == '\\' && i + 1 < trimmed.Length - 1)
                        {
                            i++;
                            char escape = trimmed[i];
                            switch (escape)
                            {
                                case 'n':
                                    builder.Append('\n');
                                    break;
                                case 'r':
                                    builder.Append('\r');
                                    break;
                                case 't':
                                    builder.Append('\t');
                                    break;
                                default:
                                    builder.Append(escape);
                                    break;
                            }

                            continue;
                        }

                        builder.Append(c);
                    }

                    return builder.ToString();
                }
            }

            return trimmed;
        }

        private sealed class SceneIndex
        {
            private readonly Dictionary<long, GameObjectInfo> _gameObjects =
                new Dictionary<long, GameObjectInfo>();

            private readonly Dictionary<long, TransformInfo> _transforms =
                new Dictionary<long, TransformInfo>();

            private readonly Dictionary<long, long> _gameObjectToTransform =
                new Dictionary<long, long>();

            private readonly Dictionary<long, Document> _documents =
                new Dictionary<long, Document>();

            private readonly Dictionary<long, List<Document>> _monoBehaviours =
                new Dictionary<long, List<Document>>();

            private Dictionary<long, int> _siblingIndexByTransform;

            public void Add(Document document)
            {
                if (document == null || document.Body == null || document.Stripped)
                {
                    return;
                }

                _documents[document.FileId] = document;

                if (document.ClassId == 1)
                {
                    AddGameObject(document);
                    return;
                }

                if (document.ClassId == 4 || document.ClassId == 224)
                {
                    AddTransform(document);
                    return;
                }

                if (document.ClassId == 114)
                {
                    long gameObjectId = GetFileId(document.Body.Get("m_GameObject"));
                    if (gameObjectId == 0)
                    {
                        return;
                    }

                    List<Document> list;
                    if (!_monoBehaviours.TryGetValue(gameObjectId, out list))
                    {
                        list = new List<Document>();
                        _monoBehaviours[gameObjectId] = list;
                    }

                    list.Add(document);
                }
            }

            public bool TryGetGameObject(long fileId, out GameObjectInfo gameObject)
            {
                return _gameObjects.TryGetValue(fileId, out gameObject);
            }

            public bool TryGetDocument(long fileId, out Document document)
            {
                return _documents.TryGetValue(fileId, out document);
            }

            public List<Document> GetMonoBehaviours(long gameObjectId)
            {
                List<Document> list;
                if (_monoBehaviours.TryGetValue(gameObjectId, out list))
                {
                    return list;
                }

                return new List<Document>();
            }

            public string BuildHierarchyPath(long gameObjectId, List<string> warnings, HashSet<string> warned)
            {
                List<string> segments = new List<string>();
                HashSet<long> visited = new HashSet<long>();

                long transformId;
                if (!_gameObjectToTransform.TryGetValue(gameObjectId, out transformId))
                {
                    Warn(warnings, warned, "GameObject " + gameObjectId.ToString(CultureInfo.InvariantCulture) +
                                           " has no Transform document; the hierarchy path is incomplete.");
                    return string.Empty;
                }

                int depth = 0;
                while (transformId != 0)
                {
                    if (++depth > MaxHierarchyDepth)
                    {
                        Warn(warnings, warned, "Hierarchy walk for GameObject " +
                                               gameObjectId.ToString(CultureInfo.InvariantCulture) +
                                               " exceeded the maximum depth; the path may be incomplete.");
                        break;
                    }

                    if (!visited.Add(transformId))
                    {
                        Warn(warnings, warned, "Transform cycle detected at file ID " +
                                               transformId.ToString(CultureInfo.InvariantCulture) +
                                               "; the hierarchy path stops there.");
                        break;
                    }

                    TransformInfo transform;
                    if (!_transforms.TryGetValue(transformId, out transform))
                    {
                        Warn(warnings, warned, "Transform " + transformId.ToString(CultureInfo.InvariantCulture) +
                                               " is missing or stripped; the hierarchy path stops there.");
                        break;
                    }

                    segments.Add(ResolveName(transform.GameObjectId));
                    transformId = transform.FatherId;
                }

                segments.Reverse();
                return string.Join("/", segments.ToArray());
            }

            public string BuildHierarchyIndexPath(long gameObjectId)
            {
                long transformId;
                if (!_gameObjectToTransform.TryGetValue(gameObjectId, out transformId))
                {
                    return string.Empty;
                }

                EnsureSiblingIndexes();

                List<int> segments = new List<int>();
                HashSet<long> visited = new HashSet<long>();
                long current = transformId;
                int depth = 0;
                while (current != 0)
                {
                    if (++depth > MaxHierarchyDepth || !visited.Add(current))
                    {
                        return string.Empty;
                    }

                    TransformInfo transform;
                    if (!_transforms.TryGetValue(current, out transform))
                    {
                        return string.Empty;
                    }

                    int siblingIndex;
                    if (!_siblingIndexByTransform.TryGetValue(current, out siblingIndex))
                    {
                        return string.Empty;
                    }

                    segments.Add(siblingIndex);
                    current = transform.FatherId;
                }

                segments.Reverse();
                StringBuilder builder = new StringBuilder();
                for (int i = 0; i < segments.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append('/');
                    }

                    builder.Append(segments[i].ToString(CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }

            private void EnsureSiblingIndexes()
            {
                if (_siblingIndexByTransform != null)
                {
                    return;
                }

                Dictionary<long, List<TransformInfo>> byFather =
                    new Dictionary<long, List<TransformInfo>>();
                foreach (KeyValuePair<long, TransformInfo> pair in _transforms)
                {
                    TransformInfo transform = pair.Value;
                    List<TransformInfo> group;
                    if (!byFather.TryGetValue(transform.FatherId, out group))
                    {
                        group = new List<TransformInfo>();
                        byFather[transform.FatherId] = group;
                    }

                    group.Add(transform);
                }

                _siblingIndexByTransform = new Dictionary<long, int>();
                foreach (KeyValuePair<long, List<TransformInfo>> pair in byFather)
                {
                    long fatherId = pair.Key;
                    List<TransformInfo> group = pair.Value;
                    List<long> ordered = new List<long>();

                    TransformInfo parent;
                    if (fatherId != 0 &&
                        _transforms.TryGetValue(fatherId, out parent) &&
                        parent.Children.Count > 0)
                    {
                        for (int i = 0; i < parent.Children.Count; i++)
                        {
                            long childId = parent.Children[i];
                            TransformInfo childInfo;
                            if (_transforms.TryGetValue(childId, out childInfo) &&
                                childInfo.FatherId == fatherId &&
                                !ordered.Contains(childId))
                            {
                                ordered.Add(childId);
                            }
                        }
                    }

                    List<TransformInfo> remaining = new List<TransformInfo>();
                    for (int i = 0; i < group.Count; i++)
                    {
                        if (!ordered.Contains(group[i].FileId))
                        {
                            remaining.Add(group[i]);
                        }
                    }

                    remaining.Sort(CompareTransformsByRootOrder);
                    for (int i = 0; i < remaining.Count; i++)
                    {
                        ordered.Add(remaining[i].FileId);
                    }

                    for (int i = 0; i < ordered.Count; i++)
                    {
                        _siblingIndexByTransform[ordered[i]] = i;
                    }
                }
            }

            private static int CompareTransformsByRootOrder(TransformInfo left, TransformInfo right)
            {
                int compare = left.RootOrder.CompareTo(right.RootOrder);
                if (compare != 0)
                {
                    return compare;
                }

                return left.FileId.CompareTo(right.FileId);
            }

            private string ResolveName(long gameObjectId)
            {
                GameObjectInfo gameObject;
                if (!_gameObjects.TryGetValue(gameObjectId, out gameObject))
                {
                    return "(missing)";
                }

                return string.IsNullOrEmpty(gameObject.Name) ? "(unnamed)" : gameObject.Name;
            }

            private void AddGameObject(Document document)
            {
                GameObjectInfo gameObject = new GameObjectInfo
                {
                    Name = GetScalar(document.Body, "m_Name")
                };

                YamlNode components = document.Body.Get("m_Component");
                if (components != null && components.IsSequence)
                {
                    for (int i = 0; i < components.Sequence.Count; i++)
                    {
                        YamlNode item = components.Sequence[i];
                        long componentId = item != null && item.IsMapping
                            ? GetFileId(item.Get("component"))
                            : 0;

                        if (componentId != 0)
                        {
                            gameObject.ComponentFileIds.Add(componentId);
                        }
                    }
                }

                _gameObjects[document.FileId] = gameObject;
            }

            private void AddTransform(Document document)
            {
                TransformInfo transform = new TransformInfo
                {
                    FileId = document.FileId,
                    GameObjectId = GetFileId(document.Body.Get("m_GameObject")),
                    FatherId = GetFileId(document.Body.Get("m_Father")),
                    RootOrder = ParseInt(GetScalar(document.Body, "m_RootOrder"))
                };

                YamlNode children = document.Body.Get("m_Children");
                if (children != null && children.IsSequence)
                {
                    for (int i = 0; i < children.Sequence.Count; i++)
                    {
                        long childId = GetFileId(children.Sequence[i]);
                        if (childId != 0)
                        {
                            transform.Children.Add(childId);
                        }
                    }
                }

                _transforms[document.FileId] = transform;
                if (transform.GameObjectId != 0 && !_gameObjectToTransform.ContainsKey(transform.GameObjectId))
                {
                    _gameObjectToTransform[transform.GameObjectId] = document.FileId;
                }
            }

            private static void Warn(List<string> warnings, HashSet<string> warned, string message)
            {
                if (warned.Add(message))
                {
                    warnings.Add(message);
                }
            }
        }

        private sealed class GameObjectInfo
        {
            public string Name = string.Empty;

            public List<long> ComponentFileIds = new List<long>();
        }

        private sealed class TransformInfo
        {
            public long FileId;

            public long GameObjectId;

            public long FatherId;

            public int RootOrder;

            public List<long> Children = new List<long>();
        }

        private sealed class DocumentHeader
        {
            public int ClassId;

            public long FileId;

            public bool Stripped;
        }

        private sealed class Document
        {
            public int ClassId;

            public long FileId;

            public bool Stripped;

            public YamlNode Body;
        }

        private enum YamlNodeKind
        {
            Scalar = 0,
            Mapping = 1,
            Sequence = 2
        }

        private sealed class YamlNode
        {
            private YamlNode(YamlNodeKind kind)
            {
                Kind = kind;
            }

            public YamlNodeKind Kind { get; private set; }

            public string ScalarValue { get; private set; }

            public List<KeyValuePair<string, YamlNode>> Map { get; private set; }

            public List<YamlNode> Sequence { get; private set; }

            public bool IsScalar
            {
                get { return Kind == YamlNodeKind.Scalar; }
            }

            public bool IsMapping
            {
                get { return Kind == YamlNodeKind.Mapping; }
            }

            public bool IsSequence
            {
                get { return Kind == YamlNodeKind.Sequence; }
            }

            public static YamlNode NewScalar(string value)
            {
                YamlNode node = new YamlNode(YamlNodeKind.Scalar);
                node.ScalarValue = value ?? string.Empty;
                return node;
            }

            public static YamlNode NewMapping()
            {
                YamlNode node = new YamlNode(YamlNodeKind.Mapping);
                node.Map = new List<KeyValuePair<string, YamlNode>>();
                return node;
            }

            public static YamlNode NewSequence()
            {
                YamlNode node = new YamlNode(YamlNodeKind.Sequence);
                node.Sequence = new List<YamlNode>();
                return node;
            }

            public YamlNode Get(string key)
            {
                if (!IsMapping || key == null)
                {
                    return null;
                }

                for (int i = 0; i < Map.Count; i++)
                {
                    if (string.Equals(Map[i].Key, key, StringComparison.Ordinal))
                    {
                        return Map[i].Value;
                    }
                }

                return null;
            }
        }

        private struct YamlLine
        {
            public int Indent;

            public string Text;

            public bool IsBlank;

            public bool IsComment;
        }
    }
}
