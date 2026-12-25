using System;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.TwitchApi;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// A card with the Twitch slots in use right now: the total out of the limit on the left, what it is made of on the
    /// right (the channel's other rewards, this mod's), and a <see cref="SlotsBar"/> of them along the bottom. Optional
    /// Details and Retry buttons on its right. Used by the Redeems tab and
    /// <see cref="SlotBreakdownDialog"/>, so both show the same numbers. Filled in by <see cref="Refresh"/>.
    /// </summary>
    internal class SlotsSummaryCard
    {
        /// <summary>How the card looks and what it offers. The sizes default to the slot breakdown dialog's card.</summary>
        public class Options
        {
            public string Title = "";

            public float Height = 110f;
            public float Padding = 14f;

            // From the card's top edge.
            public float LabelY = -22f;
            public float ValueY = -52f;
            public float BarY = -90f;
            public float BarHeight = 10f;

            public float TotalWidth = 200f;
            public int TotalFontSize = 18;
            public int TotalNumberSize = 30;
            public float StatWidth = 130f;
            public int StatValueFontSize = 20;

            /// <summary>Shows a Details button on the card's right that calls this. None when null.</summary>
            public Action OnDetails;

            /// <summary>
            /// Shows a Retry button on the card's right (left of Details) that calls this, while the last update to Twitch
            /// was skipped for being over the limit (<see cref="TwitchCustomRewards.PushBlockedByLimit"/>). None when null.
            /// </summary>
            public Action OnRetry;
        }

        private const float ButtonWidth = 80f;
        private const float ButtonHeight = 30f;
        private const float ButtonGap = 10f;

        private Text m_totalText;
        private Text m_oursText;
        private Text m_othersText;
        private SlotsBar m_bar;
        private GameObject m_retryBtn;
        private int m_totalNumberSize;

        /// <summary>Creates the card with its top centre at <paramref name="topCentre"/>, measured from <paramref name="parent"/>'s top centre.</summary>
        public static SlotsSummaryCard Create(GameObject parent, Vector2 topCentre, float width, Options options)
        {
            SlotsSummaryCard summary = new SlotsSummaryCard { m_totalNumberSize = options.TotalNumberSize };
            GameObject card = GuiHelper.CreateCard(parent, topCentre, width, options.Height);
            Color beige = GUIManager.Instance.ValheimBeige;

            // x is measured from the card's centre.
            float leftX = -width / 2f + options.Padding;
            float rightX = width / 2f - options.Padding;

            // The buttons take a column on the right; the numbers and the bar stop a padding short of it.
            float buttonsWidth = 0f;
            if (options.OnDetails != null)
                buttonsWidth += ButtonWidth;
            if (options.OnRetry != null)
                buttonsWidth += (buttonsWidth > 0f ? ButtonGap : 0f) + ButtonWidth;

            float contentRightX = buttonsWidth > 0f ? rightX - buttonsWidth - options.Padding : rightX;

            GuiHelper.CreateCardText(card, options.Title, options.LabelY, GuiFieldBuilder.FieldFontSize, beige,
                options.TotalWidth, x: leftX + options.TotalWidth / 2f);
            summary.m_totalText = GuiHelper.CreateCardText(card, "", options.ValueY, options.TotalFontSize, beige,
                options.TotalWidth, height: options.TotalNumberSize + 10f, x: leftX + options.TotalWidth / 2f);

            // Right-aligned columns, the last one flush with the content's right edge. Each number has its part's
            // colour in the bar.
            summary.m_othersText = CreateStat(card, options, "Already on Twitch", contentRightX - options.StatWidth * 1.5f);
            summary.m_oursText = CreateStat(card, options, "WizshBone", contentRightX - options.StatWidth / 2f);

            summary.m_bar = SlotsBar.Create(card, new Vector2((leftX + contentRightX) / 2f, options.BarY),
                contentRightX - leftX, options.BarHeight);

            float buttonY = -options.Height / 2f;
            float nextButtonX = rightX - ButtonWidth / 2f;

            if (options.OnDetails != null)
            {
                GameObject detailsBtn = CreateButton(card, "Details", new Vector2(nextButtonX, buttonY), options.OnDetails);
                detailsBtn.SetActive(true);
                detailsBtn.AddComponent<TooltipTrigger>().Init("Twitch slots", "Shows the slots in use at every condition you haven't reached yet that changes them.");
                nextButtonX -= ButtonWidth + ButtonGap;
            }

            // Shown by Refresh.
            if (options.OnRetry != null)
                summary.m_retryBtn = CreateButton(card, "Retry", new Vector2(nextButtonX, buttonY), options.OnRetry);

            return summary;
        }

        /// <summary>Shows the slots in use now. Call it again whenever they may have changed.</summary>
        public void Refresh(TwitchCustomRewards customRewards)
        {
            int ours = customRewards.CountPushedRedeems();
            int? others = customRewards.IsLoggedIn ? customRewards.OtherChannelRewards : null;

            // Without the channel's other rewards this shows what we know: this mod's own.
            int total = ours + (others ?? 0);

            m_totalText.text = SlotsColor.Fraction(total, m_totalNumberSize);
            m_oursText.text = ours.ToString();
            m_oursText.color = SlotsColor.BarColor(total);

            // Logged out the answer is simply missing; logged in it means the lookup failed.
            m_othersText.text = others.HasValue
                ? others.Value.ToString()
                : customRewards.IsLoggedIn ? "unknown" : Emphasis.Of("Log in");
            m_othersText.color = others.HasValue ? GuiHelper.BlueGreyColor : GUIManager.Instance.ValheimBeige;

            m_bar.Set(others, ours, TwitchRewardLimitHelper.MaxRewards);

            // Only offered while the last update to Twitch was skipped for being over the limit.
            if (m_retryBtn != null)
                m_retryBtn.SetActive(customRewards.PushBlockedByLimit);
        }

        // One of the card's numbers: its label, and the value under it (returned). Both right-aligned.
        private static Text CreateStat(GameObject card, Options options, string label, float x)
        {
            Color beige = GUIManager.Instance.ValheimBeige;

            GuiHelper.CreateCardText(card, label, options.LabelY, GuiFieldBuilder.FieldFontSize, beige, options.StatWidth, x: x)
                .alignment = TextAnchor.MiddleRight;

            Text value = GuiHelper.CreateCardText(card, "", options.ValueY, options.StatValueFontSize, beige, options.StatWidth,
                height: options.StatValueFontSize + 12f, x: x);
            value.alignment = TextAnchor.MiddleRight;
            return value;
        }

        // Placed from the card's top centre.
        private static GameObject CreateButton(GameObject card, string text, Vector2 position, Action onClick)
        {
            GameObject button = GuiHelper.CreateButton(
                text:      text,
                parent:    card.transform,
                anchorMin: new Vector2(0.5f, 1f),
                anchorMax: new Vector2(0.5f, 1f),
                position:  position,
                width:     ButtonWidth,
                height:    ButtonHeight
            );
            button.GetComponent<Button>().onClick.AddListener(() => onClick());
            return button;
        }
    }
}
