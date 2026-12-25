using System;
using System.Collections.Generic;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// A redeem disabled in the profile can keep its reward on Twitch, disabled (hidden from viewers), so redemptions
    /// still waiting on it can be completed or refunded: deleting the reward would make Twitch mark them FULFILLED. It
    /// is kept only while it fits next to the rest under Twitch's reward limit. This decides which kept rewards go
    /// when a sync needs their slots (a boss kill that adds redeems, for example).
    /// </summary>
    internal static class KeptDisabledRewardHelper
    {
        public struct KeptReward
        {
            public string RedeemId;

            /// <summary>When the redeem was disabled (UTC).</summary>
            public DateTime DisabledAt;

            /// <summary>Redemptions on its reward are still waiting on Twitch.</summary>
            public bool HasPending;
        }

        /// <summary>
        /// The redeem ids of the <paramref name="count"/> kept rewards to delete: the ones with nothing waiting first,
        /// then the ones disabled longest ago. Every one when <paramref name="count"/> is the list's size or more.
        /// </summary>
        public static List<string> PickToDrop(IList<KeptReward> kept, int count)
        {
            List<KeptReward> order = new List<KeptReward>(kept);

            // Stable order (List.Sort isn't): the index breaks ties.
            List<int> indexes = new List<int>();
            for (int i = 0; i < order.Count; i++)
                indexes.Add(i);

            indexes.Sort((a, b) =>
            {
                int pending = order[a].HasPending.CompareTo(order[b].HasPending);
                if (pending != 0)
                    return pending;

                int age = order[a].DisabledAt.CompareTo(order[b].DisabledAt);
                return age != 0 ? age : a.CompareTo(b);
            });

            List<string> drop = new List<string>();

            for (int i = 0; i < indexes.Count && drop.Count < count; i++)
                drop.Add(order[indexes[i]].RedeemId);

            return drop;
        }
    }
}
