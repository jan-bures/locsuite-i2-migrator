using System;
using UnityEngine.UIElements;

namespace LocSuite.I2Migrator.Editor.UI
{
    internal delegate bool PathPickerNormalizeDelegate(string selectedPath, out string normalizedPath, out string errorMessage);

    /// <summary>
    /// Shared labelled path row used by every editable file or folder picker in the window.
    /// The row owns no validation policy; the window supplies normalization and validation so
    /// project-only and project-or-external fields share exactly the same structure and behavior.
    /// </summary>
    internal sealed class PathPickerRow : VisualElement
    {
        private readonly Func<string> _browse;
        private readonly PathPickerNormalizeDelegate _normalizePickedPath;
        private readonly Action _afterValueAssigned;
        private readonly Action<string> _onValidPickedPath;

        public PathPickerRow(
            string rowName,
            string labelText,
            string requirementBadgeText,
            string scopeBadgeText,
            string textFieldName,
            string browseButtonName,
            string errorLabelName,
            Func<string> browse,
            PathPickerNormalizeDelegate normalizePickedPath,
            Action afterValueAssigned,
            Action<string> onValidPickedPath = null)
        {
            if (string.IsNullOrEmpty(rowName))
            {
                throw new ArgumentException("A row name is required.", nameof(rowName));
            }

            name = rowName;
            _browse = browse ?? throw new ArgumentNullException(nameof(browse));
            _normalizePickedPath = normalizePickedPath ?? throw new ArgumentNullException(nameof(normalizePickedPath));
            _afterValueAssigned = afterValueAssigned;
            _onValidPickedPath = onValidPickedPath;

            AddToClassList("locsuite-path-group");
            style.flexShrink = 1f;
            style.minWidth = 0f;

            VisualElement header = new VisualElement();
            header.AddToClassList("locsuite-path-header");
            Add(header);

            Label label = new Label(labelText ?? string.Empty);
            label.AddToClassList("locsuite-path-label");
            header.Add(label);

            Label requirementBadge = new Label(requirementBadgeText ?? string.Empty);
            requirementBadge.AddToClassList("locsuite-field-badge");
            requirementBadge.AddToClassList(string.Equals(requirementBadgeText, "Required", StringComparison.Ordinal)
                ? "locsuite-field-badge-required"
                : "locsuite-field-badge-optional");
            header.Add(requirementBadge);

            Label scopeBadge = new Label(scopeBadgeText ?? string.Empty);
            scopeBadge.AddToClassList("locsuite-field-badge");
            scopeBadge.AddToClassList("locsuite-field-badge-scope");
            header.Add(scopeBadge);

            InputRow = new VisualElement();
            InputRow.AddToClassList("locsuite-path-row");
            Add(InputRow);

            TextField = new TextField
            {
                name = textFieldName,
                label = string.Empty
            };
            TextField.AddToClassList("locsuite-path-input");
            TextField.style.flexGrow = 1f;
            TextField.style.flexShrink = 1f;
            TextField.style.minWidth = 0f;
            InputRow.Add(TextField);

            BrowseButton = new Button(InvokeBrowse)
            {
                name = browseButtonName,
                text = "Browse..."
            };
            BrowseButton.AddToClassList("locsuite-browse-button");
            InputRow.Add(BrowseButton);

            ErrorLabel = new Label(string.Empty)
            {
                name = errorLabelName
            };
            ErrorLabel.AddToClassList("locsuite-inline-error");
            ErrorLabel.style.display = DisplayStyle.None;
            ErrorLabel.style.whiteSpace = WhiteSpace.Normal;
            Add(ErrorLabel);
        }

        public TextField TextField { get; }

        public VisualElement InputRow { get; }

        public Button BrowseButton { get; }

        public Label ErrorLabel { get; }

        /// <summary>
        /// Runs the picker. A cancelled picker deliberately leaves both the typed value and the
        /// current error state untouched, which keeps pasted paths safe when a dialog is dismissed.
        /// </summary>
        internal void InvokeBrowse()
        {
            string selected = _browse();
            if (string.IsNullOrEmpty(selected))
            {
                return;
            }

            string normalized;
            string error;
            if (!_normalizePickedPath(selected, out normalized, out error))
            {
                SetError(error);
                _afterValueAssigned?.Invoke();
                return;
            }

            if (_onValidPickedPath != null)
            {
                _onValidPickedPath(normalized);
                return;
            }

            TextField.value = normalized;
            ClearError();
            _afterValueAssigned?.Invoke();
        }

        internal void SetError(string message)
        {
            ErrorLabel.text = message ?? string.Empty;
            ErrorLabel.style.display = string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        internal void ClearError()
        {
            SetError(string.Empty);
        }
    }
}
