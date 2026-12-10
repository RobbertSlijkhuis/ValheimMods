using Jotunn.Managers;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Asks the player about one received sync (SYNC_ISSUES.md decision 13): who sent which profile, which redeems it adds
    /// and removes compared with the player's own profile of that name (by redeem id), and Accept / Decline / Later.
    /// Later closes it without answering; the offer keeps waiting. Owned by <see cref="WizshBoneGUI"/>, which opens it
    /// with the window.
    /// </summary>
    internal class SyncOfferDialog
    {
        private GameObject m_panel;
        private Text       m_titleText;
        private Text       m_infoText;
        private GameObject m_listContent;
        private GameObject m_listRoot;
        private Text       m_listText;
        private Button     m_acceptButton;
        private Button     m_declineButton;
        private Button     m_laterButton;
        private bool       m_blockingInput;

        private const float PanelWidth  = 600f;
        private const float PanelHeight = 480f;
        private const float ListWidth   = PanelWidth - 60f;
        private const float ListTopY    = -150f;
        private const float ListHeight  = 210f;
        private const float BtnY        = 40f;
        private const float BtnWidth    = 160f;
        private const float BtnHeight   = 50f;
        private const float LineHeight  = 20f;

        /// <summary>The offer shown, or null when closed.</summary>
        public ProfileSyncHelper.SyncOffer Offer { get; private set; }

        public bool IsVisible => m_panel != null && m_panel.activeSelf;

        public void Init()
        {
            if (m_panel != null)
                return;

            m_panel = GUIManager.Instance.CreateWoodpanel(
                parent:    GUIManager.CustomGUIFront.transform,
                anchorMin: new Vector2(0.5f, 0.5f),
                anchorMax: new Vector2(0.5f, 0.5f),
                position:  Vector2.zero,
                width:     PanelWidth,
                height:    PanelHeight,
                draggable: false
            );

            m_titleText = CreateText(m_panel.transform, new Vector2(0f, -40f), PanelWidth - 40f, 30f, 18, GUIManager.Instance.ValheimOrange, TextAnchor.MiddleCenter);
            m_infoText = CreateText(m_panel.transform, new Vector2(0f, -95f), PanelWidth - 50f, 70f, 14, GUIManager.Instance.ValheimBeige, TextAnchor.MiddleCenter);

            m_listContent = ScrollableList.CreateFixed(m_panel, "SyncOfferRedeems", new Vector2(0f, ListTopY), ListWidth, ListHeight, autoHideScrollbar: true);
            m_listRoot = ScrollableList.GetRoot(m_listContent);
            m_listText = CreateText(m_listContent.transform, Vector2.zero, ListWidth - 30f, LineHeight, GuiFieldBuilder.FieldFontSize + 1, GUIManager.Instance.ValheimBeige, TextAnchor.UpperLeft);
            RectTransform listRt = m_listText.rectTransform;
            listRt.anchorMin = listRt.anchorMax = listRt.pivot = new Vector2(0f, 1f);
            listRt.anchoredPosition = new Vector2(10f, -6f);

            m_acceptButton  = CreateButton("Accept", -180f, GUIManager.Instance.ValheimOrange);
            m_declineButton = CreateButton("Decline", 0f, GUIManager.Instance.ValheimBeige);
            m_laterButton   = CreateButton("Later", 180f, GUIManager.Instance.ValheimBeige);

            m_panel.SetActive(false);
        }

        /// <summary>
        /// Shows <paramref name="offer"/>. <paramref name="onAnswer"/> gets true for Accept, false for Decline; Later
        /// only closes. The dialog closes before either is called.
        /// </summary>
        public bool Show(ProfileSyncHelper.SyncOffer offer, int waiting, Action<bool> onAnswer)
        {
            if (m_panel == null || offer == null)
                return false;

            Offer = offer;

            // The offer itself was checked when it arrived (ProfileSyncHelper.RPC_Deliver), so only this player's own
            // copy can fail to read here. The dialog still opens, so the offer can be answered.
            List<string> added, removed;
            bool isNew;
            int incomingCount;
            string compareError = null;
            try
            {
                ProfileSyncHelper.CompareRedeems(offer, out added, out removed, out isNew, out incomingCount);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not compare synced profile '{offer.ProfileName}' with your own: {e.Message}");
                added = new List<string>();
                removed = new List<string>();
                isNew = false;
                incomingCount = 0;
                compareError = "Your own copy of this profile can't be read, so the changes can't be listed.";
            }

            m_titleText.text = waiting > 1 ? $"Synced profile (1 of {waiting} waiting)" : "Synced profile";
            m_infoText.text = isNew
                ? $"{offer.SenderName} sent you profile '{offer.ProfileName}' with {incomingCount} redeems.\nYou don't have this profile yet: it is added as it was sent."
                : $"{offer.SenderName} sent you a new version of your profile '{offer.ProfileName}'.\n" +
                  "Your own Redeems, Chatting, Deaths and Status HUD settings stay as they are.\nYour current version is kept under Backups.";

            SetList(compareError != null ? new List<string> { compareError } : BuildList(isNew, added, removed));

            m_acceptButton.onClick.RemoveAllListeners();
            m_acceptButton.onClick.AddListener(() => { Hide(); onAnswer?.Invoke(true); });
            m_declineButton.onClick.RemoveAllListeners();
            m_declineButton.onClick.AddListener(() => { Hide(); onAnswer?.Invoke(false); });
            m_laterButton.onClick.RemoveAllListeners();
            m_laterButton.onClick.AddListener(Hide);

            m_panel.transform.SetAsLastSibling();
            m_panel.SetActive(true);

            if (!m_blockingInput)
            {
                m_blockingInput = true;
                InputBlockGate.Push();
            }

            return true;
        }

        public void Hide()
        {
            Offer = null;

            if (m_panel != null)
                m_panel.SetActive(false);

            if (m_blockingInput)
            {
                m_blockingInput = false;
                InputBlockGate.Pop();
            }
        }

        private static List<string> BuildList(bool isNew, List<string> added, List<string> removed)
        {
            var lines = new List<string>();

            if (isNew)
                return lines;

            if (added.Count == 0 && removed.Count == 0)
            {
                lines.Add("No redeems added or removed (existing redeems may still have changed).");
                return lines;
            }

            if (added.Count > 0)
            {
                lines.Add($"<color=#7FD47F>Added ({added.Count}):</color>");
                foreach (string title in added)
                    lines.Add("  + " + title);
            }

            if (removed.Count > 0)
            {
                lines.Add($"<color=#E07060>Removed ({removed.Count}):</color>");
                foreach (string title in removed)
                    lines.Add("  - " + title);
            }

            return lines;
        }

        private void SetList(List<string> lines)
        {
            var sb = new StringBuilder();
            foreach (string line in lines)
                sb.AppendLine(line);

            m_listText.supportRichText = true;
            m_listText.text = sb.ToString();

            float height = Mathf.Max(1, lines.Count) * LineHeight + 12f;
            m_listText.rectTransform.sizeDelta = new Vector2(m_listText.rectTransform.sizeDelta.x, height);
            ScrollableList.SetContentHeight(m_listContent, height);
            m_listRoot.SetActive(lines.Count > 0);
        }

        private static Text CreateText(Transform parent, Vector2 position, float width, float height, int fontSize, Color color, TextAnchor alignment)
        {
            Text text = GUIManager.Instance.CreateText(
                text:                "",
                parent:              parent,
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

        private Button CreateButton(string label, float x, Color textColor)
        {
            GameObject btnObj = GuiHelper.CreateButton(
                text:      label,
                parent:    m_panel.transform,
                anchorMin: new Vector2(0.5f, 0f),
                anchorMax: new Vector2(0.5f, 0f),
                position:  new Vector2(x, BtnY),
                width:     BtnWidth,
                height:    BtnHeight
            );
            btnObj.SetActive(true);
            btnObj.GetComponentInChildren<Text>().color = textColor;
            return btnObj.GetComponent<Button>();
        }
    }
}
