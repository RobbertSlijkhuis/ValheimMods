using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Tags redeem-spawned objects with who redeemed them (Twitch ID + raw redeem title) on their
    /// <see cref="TwitchBasePersistentData"/>, so a death of the streamer can later be credited to
    /// the right viewer and redeem (<see cref="DeathCreditHelper"/>). Call it next to the existing
    /// SetData of whatever the redeem spawns.
    /// </summary>
    internal static class RedeemerTagHelper
    {
        /// <summary>
        /// Skipped for events without a RedeemerId (a test redeem while the streamer is logged out) - the
        /// same exclusion as the leaderboard's own recording. The streamer's own redeems are tagged like a
        /// viewer's. Also what a redeem creature knows its redeemer's Twitch ID by (TwitchCreatureClaim).
        /// </summary>
        public static void Apply(GameObject target, CustomRewardEvent customRewardEvent)
        {
            if (target == null || !TryResolve(customRewardEvent, out string id, out string rawTitle))
                return;

            target.GetComponent<TwitchBasePersistentData>()?.SetRedeemer(id, rawTitle);
        }

        /// <summary>
        /// The creditable identity of a redeem event: its Twitch ID and the redeem's raw title.
        /// False for events without a RedeemerId (a test redeem while the streamer is logged out)
        /// or whose redeem can't be found any more. The streamer counts as a viewer.
        /// </summary>
        public static bool TryResolve(CustomRewardEvent customRewardEvent, out string redeemerId, out string rawTitle)
        {
            redeemerId = null;
            rawTitle = null;

            if (customRewardEvent == null || string.IsNullOrEmpty(customRewardEvent.RedeemerId))
                return false;

            // The leaderboard keys on the raw RedeemData.title.
            RedeemData redeem = RedeemHelper.GetRedeemById(customRewardEvent.RedeemId);
            if (redeem == null)
                return false;

            redeemerId = customRewardEvent.RedeemerId;
            rawTitle = redeem.title;
            return true;
        }

        /// <summary>Copies a tag from one object to another (creatures summoned by a redeem creature).</summary>
        public static void Copy(GameObject from, GameObject to)
        {
            if (from == null || to == null)
                return;

            TwitchBasePersistentData source = from.GetComponentInParent<TwitchBasePersistentData>();
            if (source == null || !source.HasRedeemer)
                return;

            to.GetComponent<TwitchBasePersistentData>()?.SetRedeemer(source.RedeemerId, source.RedeemerRawTitle);
        }
    }
}
