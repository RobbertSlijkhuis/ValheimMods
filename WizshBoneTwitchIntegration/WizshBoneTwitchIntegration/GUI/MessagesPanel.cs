using Jotunn.Managers;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// The list the top bar's Messages button opens on the right side of the window (SYNC_ISSUES.md decision 14): this
    /// session's <see cref="MessageLog"/>, newest first. A sent sync's entry opens its status panel again
    /// (<see cref="SyncStatusHUD"/>). Can be searched and filtered by type; both start empty on every open, so a
    /// forgotten filter can't hide a new message. Part of the shell panel, so it closes with the window.
    /// </summary>
    internal class MessagesPanel
    {
        public const float Width = 400f;

        private const float HeaderHeight = 50f;
        private const float Margin = 10f;

        // The search field (left) and the type filter (right), between the header and the list.
        private const float SearchWidth = 200f;
        private const float FilterWidth = 170f;
        private const float ToolbarY = -(HeaderHeight + GuiFieldBuilder.FieldHeight / 2f);
        private const float ListTop = HeaderHeight + GuiFieldBuilder.FieldHeight + Margin;

        private const float RowPadding = 8f;
        private const float RowGap = 4f;
        private const float TextInset = 10f;
        private const int FontSize = 13;

        private static readonly Color RowColor       = new Color(0f, 0f, 0f, 0.35f);
        private static readonly Color SyncRowColor   = new Color(0.25f, 0.18f, 0.08f, 0.6f);
        private static readonly Color SuccessColor   = new Color(0.55f, 0.85f, 0.55f, 1f);
        private static readonly Color WarningColor   = new Color(0.95f, 0.80f, 0.45f, 1f);
        private static readonly Color ErrorColor     = new Color(0.92f, 0.50f, 0.45f, 1f);

        private const string FilterSuccess = "Success";
        private const string FilterWarning = "Warning";
        private const string FilterError   = "Error";
        private const string FilterSync    = "Sync";

        private static readonly List<DropdownOption> FilterOptions = new List<DropdownOption>
        {
            new DropdownOption(FilterSuccess, "Success"),
            new DropdownOption(FilterWarning, "Warnings"),
            new DropdownOption(FilterError, "Errors"),
            new DropdownOption(FilterSync, "Profile syncs"),
        };

        private readonly SearchableChecklist m_typeFilter = new SearchableChecklist();
        private InputField m_searchField;

        private GameObject m_root;
        private GameObject m_listContent;
        private readonly List<GameObject> m_rows = new List<GameObject>();
        private Action<string> m_onOpenSync;
        private bool m_dirty;

        public bool IsVisible => m_root != null && m_root.activeSelf;

        /// <param name="onOpenSync">Opens the status panel of a sent sync (its syncId).</param>
        public void Create(GameObject panel, Action<string> onOpenSync)
        {
            m_onOpenSync = onOpenSync;

            m_root = GuiHelper.CreateRegion(
                panel, "Messages",
                anchorMin: new Vector2(1f, 0f),
                anchorMax: new Vector2(1f, 1f),
                offsetMin: new Vector2(-Width, 0f),
                offsetMax: new Vector2(0f, -ShellTopBar.Height));

            // Almost solid, so the tab underneath doesn't show through.
            GuiHelper.AddBackground(m_root, new Color(0.12f, 0.12f, 0.12f, 0.97f));

            Text title = GUIManager.Instance.CreateText(
                text:                "Messages",
                parent:              m_root.transform,
                anchorMin:           new Vector2(0f, 1f),
                anchorMax:           new Vector2(0f, 1f),
                position:            new Vector2(20f + 100f, -HeaderHeight / 2f),
                font:                GUIManager.Instance.AveriaSerifBold,
                fontSize:            18,
                color:               GUIManager.Instance.ValheimOrange,
                outline:             true,
                outlineColor:        Color.black,
                width:               200f,
                height:              30f,
                addContentSizeFitter: false
            ).GetComponent<Text>();
            title.alignment = TextAnchor.MiddleLeft;

            GuiHelper.CreateCloseButton(m_root, new Vector2(-30f, -HeaderHeight / 2f), Hide);

            m_searchField = GuiFieldBuilder.CreateInputField(
                m_root, new Vector2(-Width / 2f + Margin + SearchWidth / 2f, ToolbarY), SearchWidth,
                placeholderText: "Search messages...");
            m_searchField.onValueChanged.AddListener(_ => m_dirty = true);

            m_typeFilter.Build(
                m_root, new Vector2(Width / 2f - Margin - FilterWidth / 2f, ToolbarY), FilterWidth, GuiFieldBuilder.FieldHeight,
                FilterOptions, null, showSearch: false, emptyLabel: "All types");
            m_typeFilter.OnSelectionChanged += _ => m_dirty = true;

            m_listContent = ScrollableList.CreateStretched(
                m_root, "MessagesList",
                offsetMin: new Vector2(Margin, Margin),
                offsetMax: new Vector2(-Margin, -ListTop),
                autoHideScrollbar: true);

            MessageLog.Changed += OnLogChanged;
            m_root.SetActive(false);
        }

        public void Toggle()
        {
            if (IsVisible)
                Hide();
            else
                Show();
        }

        public void Show()
        {
            if (m_root == null)
                return;

            m_root.transform.SetAsLastSibling();
            m_root.SetActive(true);
            ResetFilter();
            Rebuild();
        }

        /// <summary>
        /// Empties the search and the type filter. Also called when the window opens again
        /// (<see cref="WizshBoneShellGUI.Show"/>): closing the window leaves this panel open inside it.
        /// </summary>
        public void ResetFilter()
        {
            m_searchField.text = "";
            m_typeFilter.SetOptions(FilterOptions);
            m_dirty = true;
        }

        public void Hide()
        {
            if (m_root != null)
                m_root.SetActive(false);
        }

        /// <summary>Called every frame while the window is open: rebuilds once after the log, the search or the filter changed.</summary>
        public void Refresh()
        {
            if (m_dirty && IsVisible)
                Rebuild();
        }

        /// <summary>
        /// Unsubscribes from the static <see cref="MessageLog.Changed"/>, which outlives this panel. Called by
        /// <see cref="WizshBoneShellGUI.Dispose"/> at the end of the session.
        /// </summary>
        public void Dispose()
        {
            MessageLog.Changed -= OnLogChanged;
        }

        private void OnLogChanged()
        {
            m_dirty = true;
        }

        private void Rebuild()
        {
            m_dirty = false;

            foreach (GameObject row in m_rows)
                UnityEngine.Object.Destroy(row);
            m_rows.Clear();

            float rowWidth = Width - 2f * Margin - ScrollableList.ScrollbarWidth;
            float y = 0f;
            IReadOnlyList<MessageLog.Entry> entries = MessageLog.Entries;
            string search = m_searchField.text.Trim();
            List<string> types = m_typeFilter.SelectedValues;

            for (int i = entries.Count - 1; i >= 0; i--)
            {
                MessageLog.Entry entry = entries[i];
                string message = MessageLog.Describe(entry);

                if (types.Count > 0 && !types.Contains(FilterOf(entry)))
                    continue;

                if (message.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                string text = $"{entry.Time:HH:mm}  {message}";

                switch (entry.Kind)
                {
                    case MessageLog.Kind.SyncSent:
                        string syncId = entry.Sent.SyncId;
                        y = AddRow(text + "\n<i>Click to show the answers</i>", GUIManager.Instance.ValheimOrange, SyncRowColor, rowWidth, y,
                            () => m_onOpenSync?.Invoke(syncId));
                        break;

                    case MessageLog.Kind.SyncReceived:
                        y = AddRow(text, GUIManager.Instance.ValheimOrange, SyncRowColor, rowWidth, y, null);
                        break;

                    default:
                        y = AddRow(text, ColorOf(entry.ToastType), RowColor, rowWidth, y, null);
                        break;
                }
            }

            if (m_rows.Count == 0)
            {
                string empty = entries.Count == 0 ? "No messages yet this session." : "No messages match.";
                y = AddRow(empty, GUIManager.Instance.ValheimBeige, RowColor, rowWidth, y, null);
            }

            ScrollableList.SetContentHeight(m_listContent, y);
        }

        // The type filter's option an entry belongs to.
        private static string FilterOf(MessageLog.Entry entry)
        {
            if (entry.Kind != MessageLog.Kind.Toast)
                return FilterSync;

            switch (entry.ToastType)
            {
                case ToastType.Success: return FilterSuccess;
                case ToastType.Warning: return FilterWarning;
                default:                return FilterError;
            }
        }

        // Adds one row at y (its top, going down) and returns where the next one starts.
        private float AddRow(string text, Color textColor, Color background, float width, float y, Action onClick)
        {
            GameObject row = new GameObject("MessageRow", typeof(RectTransform));
            row.transform.SetParent(m_listContent.transform, false);
            m_rows.Add(row);

            Image image = row.AddComponent<Image>();
            image.color = background;

            Text label = GUIManager.Instance.CreateText(
                text:                text,
                parent:              row.transform,
                anchorMin:           new Vector2(0f, 1f),
                anchorMax:           new Vector2(0f, 1f),
                position:            Vector2.zero,
                font:                GUIManager.Instance.AveriaSerifBold,
                fontSize:            FontSize,
                color:               textColor,
                outline:             true,
                outlineColor:        Color.black,
                width:               width - 2f * TextInset,
                height:              20f,
                addContentSizeFitter: false
            ).GetComponent<Text>();
            label.alignment = TextAnchor.UpperLeft;
            label.supportRichText = true;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;

            // The height the wrapped text needs at this width.
            float textWidth = width - 2f * TextInset;
            TextGenerationSettings settings = label.GetGenerationSettings(new Vector2(textWidth, 0f));
            float textHeight = label.cachedTextGeneratorForLayout.GetPreferredHeight(text, settings) / label.pixelsPerUnit;
            float height = textHeight + 2f * RowPadding;

            RectTransform labelRt = label.rectTransform;
            labelRt.pivot = new Vector2(0f, 1f);
            labelRt.sizeDelta = new Vector2(textWidth, textHeight);
            labelRt.anchoredPosition = new Vector2(TextInset, -RowPadding);

            RectTransform rowRt = row.GetComponent<RectTransform>();
            rowRt.anchorMin = new Vector2(0f, 1f);
            rowRt.anchorMax = new Vector2(0f, 1f);
            rowRt.pivot = new Vector2(0f, 1f);
            rowRt.sizeDelta = new Vector2(width, height);
            rowRt.anchoredPosition = new Vector2(0f, -y);

            if (onClick != null)
            {
                Button button = row.AddComponent<Button>();
                button.targetGraphic = image;
                button.onClick.AddListener(() =>
                {
                    GuiHelper.PlayClickSound();
                    onClick();
                });
            }

            return y + height + RowGap;
        }

        private static Color ColorOf(ToastType type)
        {
            switch (type)
            {
                case ToastType.Success: return SuccessColor;
                case ToastType.Warning: return WarningColor;
                default:                return ErrorColor;
            }
        }
    }
}
