using Jotunn.Managers;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// The sender's view of one sync (SYNC_ISSUES.md decision 14): a panel on the right side of the screen, middle, with
    /// a row per player it went to and their answer (<see cref="ProfileSyncHelper.SyncAnswer"/>), updated live. It has a
    /// close button (clickable while the mouse cursor shows, e.g. with the window open); a sent sync's entry under
    /// Messages opens it again. A new sync replaces what it shows. Hidden with vanilla's Ctrl+F3 like
    /// <see cref="StatusMessageHUD"/>. Owned by <see cref="WizshBoneGUI"/>, so it works without the window open.
    /// </summary>
    internal class SyncStatusHUD
    {
        private GameObject m_panel;
        private Text m_titleText;
        private Text m_rowsText;
        private string m_syncId;
        private bool m_closed = true;

        private const float PanelWidth = 340f;
        private const float RightMargin = 30f;
        private const float RowHeight = 22f;
        private const float HeaderHeight = 70f;
        private const float FooterHeight = 25f;
        private const int MaxRows = 12;

        private static readonly Color WaitingColor  = new Color(0.85f, 0.85f, 0.85f, 1f);
        private static readonly Color AcceptedColor = new Color(0.50f, 0.83f, 0.50f, 1f);
        private static readonly Color DeclinedColor = new Color(0.88f, 0.44f, 0.38f, 1f);
        private static readonly Color OtherColor    = new Color(0.90f, 0.75f, 0.40f, 1f);

        public void Init()
        {
            if (m_panel != null)
                return;

            m_panel = GUIManager.Instance.CreateWoodpanel(
                parent:    GUIManager.CustomGUIFront.transform,
                anchorMin: new Vector2(1f, 0.5f),
                anchorMax: new Vector2(1f, 0.5f),
                position:  new Vector2(-RightMargin - PanelWidth / 2f, 0f),
                width:     PanelWidth,
                height:    HeaderHeight + FooterHeight + RowHeight,
                draggable: false
            );

            m_titleText = CreateText(new Vector2(-10f, -30f), PanelWidth - 70f, 30f, 16, GUIManager.Instance.ValheimOrange, TextAnchor.MiddleLeft);

            m_rowsText = CreateText(new Vector2(0f, -HeaderHeight + 10f), PanelWidth - 40f, RowHeight, GuiFieldBuilder.FieldFontSize + 1,
                GUIManager.Instance.ValheimBeige, TextAnchor.UpperLeft);
            m_rowsText.supportRichText = true;
            m_rowsText.verticalOverflow = VerticalWrapMode.Overflow;
            m_rowsText.rectTransform.pivot = new Vector2(0.5f, 1f);

            GameObject close = GuiHelper.CreateButton(
                text:      "X",
                parent:    m_panel.transform,
                anchorMin: new Vector2(1f, 1f),
                anchorMax: new Vector2(1f, 1f),
                position:  new Vector2(-30f, -30f),
                width:     34f,
                height:    34f
            );
            close.SetActive(true);
            close.GetComponent<Button>().onClick.AddListener(Close);

            ProfileSyncHelper.SentSyncChanged += OnSentSyncChanged;

            m_panel.SetActive(false);
        }

        /// <summary>Shows the sync <paramref name="syncId"/> (replacing whatever was shown).</summary>
        public void Show(string syncId)
        {
            if (m_panel == null || ProfileSyncHelper.GetSentSync(syncId) == null)
                return;

            m_syncId = syncId;
            m_closed = false;
            Refresh();
            SyncVisibility();
        }

        public void Close()
        {
            m_closed = true;
            SyncVisibility();
        }

        /// <summary>Unsubscribes; called when the owning <see cref="WizshBoneGUI"/> is destroyed (end of session).</summary>
        public void Dispose()
        {
            ProfileSyncHelper.SentSyncChanged -= OnSentSyncChanged;
        }

        /// <summary>Called every frame by <see cref="WizshBoneGUI"/>, so Ctrl+F3 takes effect at once.</summary>
        public void SyncVisibility()
        {
            if (m_panel == null)
                return;

            bool visible = !m_closed && !Hud.IsUserHidden() && ProfileSyncHelper.GetSentSync(m_syncId) != null;

            if (m_panel.activeSelf != visible)
            {
                m_panel.SetActive(visible);
                if (visible)
                    m_panel.transform.SetAsLastSibling();
            }
        }

        private void OnSentSyncChanged(ProfileSyncHelper.SentSync sent)
        {
            if (sent.SyncId == m_syncId)
                Refresh();
        }

        private void Refresh()
        {
            ProfileSyncHelper.SentSync sent = ProfileSyncHelper.GetSentSync(m_syncId);
            if (sent == null || m_panel == null)
                return;

            m_titleText.text = $"Sync '{sent.ProfileName}'";

            var lines = new List<string>();

            if (!sent.ReceiversKnown)
                lines.Add(Colored("Waiting for the server...", WaitingColor));
            else if (sent.Error != null)
                lines.Add(Colored("Failed: " + sent.Error, DeclinedColor));
            else if (sent.Receivers.Count == 0)
                lines.Add(Colored("No other players online.", WaitingColor));
            else
            {
                for (int i = 0; i < sent.Receivers.Count && i < MaxRows; i++)
                {
                    ProfileSyncHelper.SentSyncReceiver receiver = sent.Receivers[i];
                    lines.Add($"{receiver.Name}: {Colored(ProfileSyncHelper.Describe(receiver.Answer), ColorOf(receiver.Answer))}");
                }

                if (sent.Receivers.Count > MaxRows)
                    lines.Add($"...and {sent.Receivers.Count - MaxRows} more (see Messages)");
            }

            m_rowsText.text = string.Join("\n", lines);

            float rowsHeight = lines.Count * RowHeight;
            m_rowsText.rectTransform.sizeDelta = new Vector2(PanelWidth - 40f, rowsHeight);
            m_panel.GetComponent<RectTransform>().sizeDelta = new Vector2(PanelWidth, HeaderHeight + rowsHeight + FooterHeight);
        }

        private static Color ColorOf(ProfileSyncHelper.SyncAnswer answer)
        {
            switch (answer)
            {
                case ProfileSyncHelper.SyncAnswer.Waiting:  return WaitingColor;
                case ProfileSyncHelper.SyncAnswer.Accepted: return AcceptedColor;
                case ProfileSyncHelper.SyncAnswer.Declined:
                case ProfileSyncHelper.SyncAnswer.Failed:   return DeclinedColor;
                default:                                     return OtherColor;
            }
        }

        private static string Colored(string text, Color color)
        {
            return $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{text}</color>";
        }

        private Text CreateText(Vector2 position, float width, float height, int fontSize, Color color, TextAnchor alignment)
        {
            Text text = GUIManager.Instance.CreateText(
                text:                "",
                parent:              m_panel.transform,
                anchorMin:           new Vector2(0.5f, 1f),
                anchorMax:           new Vector2(0.5f, 1f),
                position:            position,
                font:                GUIManager.Instance.AveriaSerifBold,
                fontSize:            fontSize,
                color:               color,
                outline:             true,
                outlineColor:        Color.black,
                width:               width,
                height:              height,
                addContentSizeFitter: false
            ).GetComponent<Text>();
            text.alignment = alignment;
            return text;
        }
    }
}
