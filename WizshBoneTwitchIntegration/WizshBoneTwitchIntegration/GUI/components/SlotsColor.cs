using Jotunn.Managers;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.TwitchApi;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Colours a Twitch slots figure (rich text) like the Twitch slots card (<see cref="SlotsSummaryCard"/>): Valheim yellow normally, orange
    /// from <see cref="SlotForecastHelper.WarnThreshold"/>, red over <see cref="TwitchRewardLimitHelper.MaxRewards"/>.
    /// </summary>
    internal static class SlotsColor
    {
        public static string Of(string text, int used)
        {
            if (used > TwitchRewardLimitHelper.MaxRewards)
                return $"<color=#{ColorUtility.ToHtmlStringRGB(Color.red)}>{text}</color>";

            if (used >= SlotForecastHelper.WarnThreshold)
                return $"<color=#{ColorUtility.ToHtmlStringRGB(GUIManager.Instance.ValheimOrange)}>{text}</color>";

            return Emphasis.Of(text);
        }

        /// <summary>
        /// "38 / 50": only the slots in use coloured (<see cref="Of"/>), the limit left in the text's own colour.
        /// <paramref name="numberSize"/> makes the slots in use bigger than the rest.
        /// </summary>
        public static string Fraction(int used, int? numberSize = null)
        {
            string number = Of(used.ToString(), used);
            if (numberSize.HasValue)
                number = $"<size={numberSize.Value}>{number}</size>";

            return $"{number} / {TwitchRewardLimitHelper.MaxRewards}";
        }

        /// <summary>The colour of this mod's part of a slots bar (<see cref="SlotsBar"/>), by the same rule as <see cref="Of"/>.</summary>
        public static Color BarColor(int used)
        {
            if (used > TwitchRewardLimitHelper.MaxRewards)
                return Color.red;

            if (used >= SlotForecastHelper.WarnThreshold)
                return GUIManager.Instance.ValheimOrange;

            return GuiHelper.BrightGreenColor;
        }

        /// <summary>
        /// A forecast row's change, "+2 / +5": what reaching the condition itself does, then the change from now.
        /// </summary>
        public static string Change(SlotForecastRow row)
        {
            return $"{Signed(row.StepDelta)} / {Signed(row.TotalDelta)}";
        }

        private static string Signed(int value)
        {
            // Invariant: a plain "-", which the UI font has, whatever the PC's number format.
            return value >= 0 ? $"+{value}" : value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
