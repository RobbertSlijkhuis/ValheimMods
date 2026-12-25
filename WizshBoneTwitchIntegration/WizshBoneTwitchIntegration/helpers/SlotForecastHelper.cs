using System;
using System.Collections.Generic;
using System.Linq;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>One condition the player hasn't reached yet, with the Twitch slots this mod's redeems would use then.</summary>
    internal class SlotForecastRow
    {
        public ProgressionCondition Condition;

        /// <summary>This mod's redeems on Twitch once this condition is reached. Without the channel's other rewards.</summary>
        public int Slots;

        /// <summary>The change from the row before (from now for the first row): what reaching this condition itself does. Never 0.</summary>
        public int StepDelta;

        /// <summary>The change from now.</summary>
        public int TotalDelta;
    }

    /// <summary>
    /// Which redeems take a Twitch slot, and how many will once the player reaches the conditions still ahead
    /// (<see cref="ProgressionConditions"/>). Shown by the slot breakdown dialog.
    /// </summary>
    internal static class SlotForecastHelper
    {
        /// <summary>From this many slots in use (ours plus the channel's other rewards) the counter warns.</summary>
        public const int WarnThreshold = 40;

        /// <summary>
        /// Whether a redeem is sent to Twitch, enabled, with <paramref name="isMet"/> saying which conditions are met:
        /// a real type, enabled, and allowed by its conditions (<see cref="ProgressionHelper.IsAllowedBy"/>).
        /// </summary>
        public static bool CountsForSlots(RedeemData redeem, Func<string, bool> isMet)
        {
            return redeem.type != RedeemType.Undefined
                && redeem.enabled
                && ProgressionHelper.IsAllowedBy(redeem.unlockCondition, redeem.lockCondition, isMet);
        }

        public static int Count(IEnumerable<RedeemData> redeems, Func<string, bool> isMet)
        {
            return redeems.Count(r => r != null && CountsForSlots(r, isMet));
        }

        /// <summary>
        /// One row per condition not met yet (<paramref name="isMet"/>) that changes the slot count, in the order of
        /// <see cref="ProgressionConditions.All"/>. A condition that leaves the count as it is gets no row (also when it
        /// adds one redeem and removes another), but still counts as reached for the rows after it.
        /// Each row counts every earlier unmet condition as reached too: the usual playthrough reaches them in that
        /// order, so the numbers climb the way they will, and an overflow shows up before it happens. A player who
        /// skips a step (e.g. gets Bronze without killing Eikthyr) gets other numbers; the first row is always exact.
        /// </summary>
        public static List<SlotForecastRow> Forecast(IList<RedeemData> redeems, Func<string, bool> isMet)
        {
            List<SlotForecastRow> rows = new List<SlotForecastRow>();
            HashSet<string> assumed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Func<string, bool> isMetOrAssumed = id => isMet(id) || assumed.Contains(id);

            int current = Count(redeems, isMet);
            int previous = current;

            foreach (ProgressionCondition condition in ProgressionConditions.All)
            {
                if (isMet(condition.Id))
                    continue;

                assumed.Add(condition.Id);
                int slots = Count(redeems, isMetOrAssumed);

                if (slots == previous)
                    continue;

                rows.Add(new SlotForecastRow
                {
                    Condition = condition,
                    Slots = slots,
                    StepDelta = slots - previous,
                    TotalDelta = slots - current,
                });

                previous = slots;
            }

            return rows;
        }
    }
}
