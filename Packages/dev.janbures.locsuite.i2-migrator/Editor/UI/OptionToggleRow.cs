using UnityEngine;
using UnityEngine.UIElements;

namespace LocSuite.I2Migrator.Editor.UI
{
    /// <summary>
    /// Shared two-column migration option row. The fixed-width checkbox column keeps every
    /// checkbox on the same vertical axis while the flexible right column owns the title and help.
    /// </summary>
    internal static class OptionToggleRow
    {
        internal static VisualElement Build(
            string rowName,
            string toggleName,
            string title,
            string helpText,
            out Toggle toggle)
        {
            VisualElement row = new VisualElement
            {
                name = rowName,
                focusable = true
            };
            row.AddToClassList("locsuite-option-row");
            row.style.flexShrink = 1f;
            row.style.minWidth = 0f;

            VisualElement checkboxColumn = new VisualElement();
            checkboxColumn.AddToClassList("locsuite-option-checkbox-column");
            row.Add(checkboxColumn);

            Toggle createdToggle = new Toggle
            {
                name = toggleName,
                text = string.Empty,
                label = string.Empty,
                focusable = false,
                tabIndex = -1
            };
            createdToggle.AddToClassList("locsuite-option-toggle");
            checkboxColumn.Add(createdToggle);
            toggle = createdToggle;

            VisualElement content = new VisualElement();
            content.AddToClassList("locsuite-option-content");
            row.Add(content);

            Label titleLabel = new Label(title ?? string.Empty);
            titleLabel.AddToClassList("locsuite-option-title");
            titleLabel.pickingMode = PickingMode.Ignore;
            content.Add(titleLabel);

            if (!string.IsNullOrEmpty(helpText))
            {
                Label helpLabel = new Label(helpText);
                helpLabel.AddToClassList("locsuite-option-help");
                helpLabel.pickingMode = PickingMode.Ignore;
                content.Add(helpLabel);
            }

            row.RegisterCallback<ClickEvent>(evt =>
            {
                if (IsInside(evt.target as VisualElement, createdToggle))
                {
                    return;
                }

                createdToggle.value = !createdToggle.value;
                row.Focus();
                evt.StopPropagation();
            });

            row.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (IsInside(evt.target as VisualElement, createdToggle))
                {
                    return;
                }

                if (evt.keyCode == KeyCode.Space || evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
                {
                    createdToggle.value = !createdToggle.value;
                    evt.StopPropagation();
                }
            });

            return row;
        }

        private static bool IsInside(VisualElement element, VisualElement possibleAncestor)
        {
            for (VisualElement current = element; current != null; current = current.parent)
            {
                if (ReferenceEquals(current, possibleAncestor))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
