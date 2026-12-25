using System.Collections.Generic;
using System.Linq;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.TwitchApi;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Modal, read-only breakdown of the Twitch slots: a "Right now" card (<see cref="SlotsSummaryCard"/>) with what this
    /// mod and the channel's other rewards use now, and a row per condition the player hasn't reached yet that changes
    /// them (<see cref="TwitchCustomRewards.GetSlotForecast"/>), each with a <see cref="SlotsBar"/>.
    /// Opened from the Details button on the Redeems tab's Twitch slots card. Built like <see cref="LeaderboardsDialog"/>
    /// (full-screen dim blocker, wood panel, <see cref="InputBlockGate"/>).
    /// </summary>
    internal class SlotBreakdownDialog
    {
        private GameObject m_root;
        private GameObject m_panel;
        private SlotsSummaryCard m_rightNowCard;
        private Text m_warningText;
        private GameObject m_retryBtn;
        private GameObject m_listContent;
        private bool m_blockingInput;
        private bool m_subscribed;

        // ── layout ───────────────────────────────────────────────────────────
        private const float PanelWidth = 640f;
        private const float PanelHeight = 746f;   // even: the panel is centred, so an odd height puts its top edge (and every text placed from it) on a half pixel
        private const float Margin = 30f;

        private const float LeftEdgeX = -(PanelWidth / 2f) + Margin;                      // -290
        private const float RightEdgeX = (PanelWidth / 2f) - Margin;                      // 290
        private const float ListRightX = RightEdgeX - ScrollableList.ScrollbarWidth;       // the list's usable right edge
        private const float ListWidth = PanelWidth - 2f * Margin;

        private const float TitleY = -35f;
        private const float IntroY = -70f;
        private const float IntroHeight = 36f;
        private const float BlockedY = -230f;
        private const float HeaderY = -270f;
        private const float ListTopY = -285f;
        private const float ListHeight = 380f;
        private const float BtnY = 40f;
        private const float BtnWidth = 160f;
        private const float BtnHeight = 50f;
        private const float RetryBtnWidth = 100f;
        private const float RetryBtnHeight = 32f;

        // The "Right now" card, at SlotsSummaryCard's default size (110 high).
        private const float CardTopY = -95f;

        // A condition row: icon, the title with a bar under it, and the slots with the change on the right.
        private const float RowHeight = 56f;
        private const float IconSize = 32f;   // about the height of the title and the bar under it together
        private const float IconGap = 8f;
        private const float IconX = LeftEdgeX + ListRow.LeftPadding + IconSize / 2f;
        private const float RowRightW = 110f;
        private const float RowRightEdgeX = ListRightX - ListRow.LeftPadding;
        private const float RowRightX = RowRightEdgeX - RowRightW / 2f;
        private const float RowRightGap = 16f;
        private const float RowLabelLeftX = LeftEdgeX + ListRow.LeftPadding + IconSize + IconGap;
        private const float RowLabelW = RowRightEdgeX - RowRightW - RowRightGap - RowLabelLeftX;
        private const float RowLabelX = RowLabelLeftX + RowLabelW / 2f;
        private const float RowTopLineY = 11f;
        private const float RowBottomLineY = -12f;
        private const float RowBarHeight = 8f;
        private const int RowSlotsFontSize = 16;
        private const int RowChangeFontSize = 13;

        /// <summary>
        /// Creates the dialog once and hides it. Must be called after
        /// <see cref="GUIManager.OnCustomGUIAvailable"/>.
        /// </summary>
        public void Init()
        {
            if (m_root != null)
                return;

            m_root = GuiHelper.CreateRegion(
                GUIManager.CustomGUIFront, "SlotBreakdownDialog",
                anchorMin: Vector2.zero, anchorMax: Vector2.one,
                offsetMin: Vector2.zero, offsetMax: Vector2.zero);
            GuiHelper.AddBackground(m_root, new Color(0f, 0f, 0f, 0.55f)); // raycast target: blocks clicks underneath

            m_panel = GUIManager.Instance.CreateWoodpanel(
                parent:    m_root.transform,
                anchorMin: new Vector2(0.5f, 0.5f),
                anchorMax: new Vector2(0.5f, 0.5f),
                position:  new Vector2(0f, 0f),
                width:     PanelWidth,
                height:    PanelHeight,
                draggable: false
            );

            CreateLabel(m_panel, "Twitch slots", new Vector2(0f, TitleY), PanelWidth - 80f, 30f, 20,
                GUIManager.Instance.ValheimOrange, TextAnchor.MiddleCenter);

            CreateLabel(m_panel,
                $"Twitch allows at most {TwitchRewardLimitHelper.MaxRewards} custom channel point rewards per channel. " +
                "They are shared by every app and the rewards the streamer made themselves.",
                new Vector2(0f, IntroY), ListWidth, IntroHeight, GuiFieldBuilder.FieldFontSize,
                GUIManager.Instance.ValheimBeige, TextAnchor.MiddleLeft);

            // No Details (this is it) and no Retry of its own: the warning line under it has one.
            m_rightNowCard = SlotsSummaryCard.Create(m_panel, new Vector2(0f, CardTopY), ListWidth,
                new SlotsSummaryCard.Options { Title = "Right now" });

            // Filled in by Refresh: a skipped update (with Retry), or a condition ahead that goes over the limit.
            float warningTextWidth = ListWidth - RetryBtnWidth - 10f;
            m_warningText = CreateLabel(m_panel, "",
                new Vector2(LeftEdgeX + warningTextWidth / 2f, BlockedY), warningTextWidth, 40f, 14,
                Color.red, TextAnchor.MiddleLeft);

            m_retryBtn = GuiHelper.CreateButton(
                text:      "Retry",
                parent:    m_panel.transform,
                anchorMin: new Vector2(0.5f, 1f),
                anchorMax: new Vector2(0.5f, 1f),
                position:  new Vector2(RightEdgeX - RetryBtnWidth / 2f, BlockedY),
                width:     RetryBtnWidth,
                height:    RetryBtnHeight
            );
            m_retryBtn.GetComponent<Button>().onClick.AddListener(OnRetry);

            CreateLabel(m_panel, "After each condition", new Vector2(0f, HeaderY), ListWidth, 20f,
                GuiFieldBuilder.FieldFontSize, GUIManager.Instance.ValheimOrange, TextAnchor.MiddleLeft);

            m_listContent = ScrollableList.CreateFixed(
                m_panel, "SlotForecast", new Vector2(0f, ListTopY), ListWidth, ListHeight, autoHideScrollbar: true);

            GameObject closeBtn = GuiHelper.CreateButton(
                text:      "Close",
                parent:    m_panel.transform,
                anchorMin: new Vector2(0.5f, 0f),
                anchorMax: new Vector2(0.5f, 0f),
                position:  new Vector2(0f, BtnY),
                width:     BtnWidth,
                height:    BtnHeight
            );
            closeBtn.SetActive(true);
            closeBtn.GetComponentInChildren<Text>().color = GUIManager.Instance.ValheimOrange;
            closeBtn.GetComponent<Button>().onClick.AddListener(Hide);

            m_root.SetActive(false);
        }

        public void Show()
        {
            if (m_root == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] SlotBreakdownDialog.Show called before Init().");
                return;
            }

            if (Game.instance == null)
            {
                ToastNotifications.Show("The Twitch slots are only available inside a world.", ToastType.Warning);
                return;
            }

            Refresh();

            m_root.transform.SetAsLastSibling();
            m_root.SetActive(true);

            // What it shows can change while it is open: a lookup of the channel's rewards finishes, Retry, a kill.
            if (!m_subscribed)
            {
                m_subscribed = true;
                TwitchCustomRewards.ChannelRewardCountsChanged += OnChanged;
                ProgressionHelper.Changed += OnChanged;
            }

            if (!m_blockingInput)
            {
                m_blockingInput = true;
                InputBlockGate.Push();
            }
        }

        public void Hide()
        {
            if (m_root != null)
                m_root.SetActive(false);

            Unsubscribe();

            if (m_blockingInput)
            {
                m_blockingInput = false;
                InputBlockGate.Pop();
            }
        }

        private void Unsubscribe()
        {
            if (!m_subscribed)
                return;

            m_subscribed = false;
            TwitchCustomRewards.ChannelRewardCountsChanged -= OnChanged;
            ProgressionHelper.Changed -= OnChanged;
        }

        private void OnChanged()
        {
            // The UI was destroyed while the dialog was open (a scene change): the static events outlive it.
            if (m_root == null || Game.instance == null)
            {
                Unsubscribe();
                return;
            }

            if (m_root.activeSelf)
                Refresh();
        }

        private void OnRetry()
        {
            // The result comes back through ChannelRewardCountsChanged, which refreshes the dialog.
            if (Game.instance != null)
                Game.instance.gameObject.GetComponent<TwitchCustomRewards>().RetryPush();
        }

        // ── content ──────────────────────────────────────────────────────────

        private void Refresh()
        {
            TwitchCustomRewards customRewards = Game.instance.gameObject.GetComponent<TwitchCustomRewards>();
            int? others = customRewards.IsLoggedIn ? customRewards.OtherChannelRewards : null;
            int max = TwitchRewardLimitHelper.MaxRewards;

            m_rightNowCard.Refresh(customRewards);

            List<SlotForecastRow> forecast = customRewards.GetSlotForecast();

            // One warning under the card, never two: the last update to Twitch was skipped (with Retry) comes first,
            // else the first condition still ahead that would go over the limit (its row is red).
            bool blocked = customRewards.PushBlockedByLimit;
            SlotForecastRow firstOver = forecast.FirstOrDefault(row => row.Slots + (others ?? 0) > max);

            m_warningText.text = blocked
                ? "The last update was skipped: over the Twitch limit. Free up slots, then press Retry."
                : firstOver != null ? OverLimitAhead(firstOver, firstOver.Slots + (others ?? 0) - max) : "";
            m_warningText.gameObject.SetActive(blocked || firstOver != null);
            m_retryBtn.SetActive(blocked);

            RefreshList(forecast, others);
        }

        // Short enough for the warning's two lines (m_warningText is 40 px high); a long condition name can still take
        // it to a third line, which is cut off.
        private static string OverLimitAhead(SlotForecastRow row, int over)
        {
            string redeems = over == 1 ? "1 redeem" : $"{over} redeems";
            return $"\"{row.Condition.Label}\" puts you {over} over the limit: Twitch updates stop there. " +
                   $"Disable {redeems} that unlock by then.";
        }

        private void RefreshList(List<SlotForecastRow> rows, int? others)
        {
            GuiHelper.ClearContainer(m_listContent);

            float yOffset = -(ListRow.ListTopPadding + RowHeight / 2f);

            for (int i = 0; i < rows.Count; i++)
            {
                BuildRow(rows[i], others, yOffset, i);
                yOffset -= RowHeight + ListRow.ItemSpacing;
            }

            if (!ProgressionHelper.IsReady || ZoneSystem.instance == null)
                BuildEmptyState("Conditions can't be checked right now.");
            else if (rows.Count == 0)
                BuildEmptyState("No condition you haven't reached yet changes the slots.");

            RectTransform contentRt = m_listContent.GetComponent<RectTransform>();
            contentRt.sizeDelta = new Vector2(contentRt.sizeDelta.x, Mathf.Abs(yOffset) + RowHeight / 2f);
        }

        private void BuildRow(SlotForecastRow data, int? others, float yOffset, int rowIndex)
        {
            var (row, rowBackground) = ListRow.Create(m_listContent, "SlotForecastRow", yOffset, RowHeight);
            rowBackground.color = ListRow.ZebraColor(rowIndex);

            int used = data.Slots + (others ?? 0);

            CreateIcon(row, ProgressionHelper.GetIcon(data.Condition.Id));

            CreateCell(row, data.Condition.Label, RowLabelX, RowTopLineY, RowLabelW, GuiFieldBuilder.FieldFontSize, TextAnchor.MiddleLeft);
            SlotsBar.Create(row, new Vector2(RowLabelX, RowBottomLineY), RowLabelW, RowBarHeight, anchor: new Vector2(0.5f, 0.5f))
                .Set(others, data.Slots, TwitchRewardLimitHelper.MaxRewards);

            // Only the slots in use in the colour of this mod's part of the row's bar; the limit stays beige.
            string usedHex = ColorUtility.ToHtmlStringRGB(SlotsColor.BarColor(used));
            CreateCell(row, $"<color=#{usedHex}>{used}</color> / {TwitchRewardLimitHelper.MaxRewards}",
                RowRightX, RowTopLineY, RowRightW, RowSlotsFontSize, TextAnchor.MiddleRight);
            CreateCell(row, SlotsColor.Change(data), RowRightX, RowBottomLineY, RowRightW, RowChangeFontSize, TextAnchor.MiddleRight);
        }

        private void BuildEmptyState(string message)
        {
            CreateLabel(m_listContent, message, new Vector2(0f, -(ListRow.ListTopPadding + 30f)), ListWidth - 2f * Margin, 30f, 16,
                GUIManager.Instance.ValheimBeige, TextAnchor.MiddleCenter);
        }

        // No icon found (logged at startup by ProgressionHelper.ResolveSources): the space stays empty, so labels line up.
        private static void CreateIcon(GameObject row, Sprite sprite)
        {
            if (sprite == null)
                return;

            GameObject iconObj = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconObj.transform.SetParent(row.transform, false);

            RectTransform iconRt = iconObj.GetComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0.5f, 0.5f);
            iconRt.anchorMax = new Vector2(0.5f, 0.5f);
            iconRt.sizeDelta = new Vector2(IconSize, IconSize);
            iconRt.anchoredPosition = new Vector2(IconX, 0f);

            Image image = iconObj.GetComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
        }

        // Placed from the row's centre.
        private static Text CreateCell(GameObject row, string text, float x, float y, float width, int fontSize, TextAnchor alignment)
        {
            Text label = GUIManager.Instance.CreateText(
                text: text,
                parent: row.transform,
                anchorMin: new Vector2(0.5f, 0.5f),
                anchorMax: new Vector2(0.5f, 0.5f),
                position: new Vector2(x, y),
                font: GUIManager.Instance.AveriaSerifBold,
                fontSize: fontSize,
                color: GUIManager.Instance.ValheimBeige,
                outline: true,
                outlineColor: Color.black,
                width: width,
                height: 24f,
                addContentSizeFitter: false
            ).GetComponent<Text>();
            label.alignment = alignment;
            return label;
        }

        // Anchored to the parent's top edge.
        private static Text CreateLabel(GameObject parent, string text, Vector2 position, float width, float height, int fontSize, Color color, TextAnchor alignment)
        {
            Text label = GUIManager.Instance.CreateText(
                text: text,
                parent: parent.transform,
                anchorMin: new Vector2(0.5f, 1f),
                anchorMax: new Vector2(0.5f, 1f),
                position: position,
                font: GUIManager.Instance.AveriaSerifBold,
                fontSize: fontSize,
                color: color,
                outline: true,
                outlineColor: Color.black,
                width: width,
                height: height,
                addContentSizeFitter: false
            ).GetComponent<Text>();
            label.alignment = alignment;
            return label;
        }
    }
}
