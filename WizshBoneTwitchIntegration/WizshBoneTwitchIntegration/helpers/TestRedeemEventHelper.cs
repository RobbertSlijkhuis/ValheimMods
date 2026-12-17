using System;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Helpers
{
    // Builds the CustomRewardEvent for a locally triggered ("test") redeem. Every string is set
    // (to "" unless something meaningful applies), like the ones built from Twitch's JSON.
    // RedemptionId = Guid.Empty is also what marks an event as a test redeem, which stays out of the redeem history.
    internal static class TestRedeemEventHelper
    {
        /// <summary>Whether the event came from <see cref="Create"/>: it exists only in the game, not on Twitch.</summary>
        public static bool IsTestRedeem(CustomRewardEvent entry)
        {
            return entry.RedemptionId == Guid.Empty.ToString();
        }

        /// <summary>
        /// The event carries the redeem's id, which HandleRedeem finds the redeem by, and its Twitch-facing (prefixed)
        /// title, which what the redeem spawns looks the redeem up by again later. It comes from the streamer logged in to
        /// Twitch (their ID and display name), so it counts and credits like their own redeems, at 0 points: nothing was
        /// paid. Logged out it comes from "WizshBone", without an ID (not counted, no credit).
        /// </summary>
        public static CustomRewardEvent Create(RedeemData redeem)
        {
            TwitchUserInfo streamer = TwitchAuth.GetLoggedInUser();

            return new CustomRewardEvent
            {
                RedemptionId      = Guid.Empty.ToString(),
                BroadcasterId     = "",
                RedeemerId        = streamer?.channelId ?? "",
                BroadcasterName   = "",
                RedeemerName      = streamer?.displayName ?? "WizshBone",
                UserInput         = "",
                Status            = CustomRewardRedemptionState.Unfulfilled,
                CustomRewardId    = "",
                CustomRewardTitle = RedeemManager.GetFullTitle(redeem),
                RedeemId          = redeem.id,
                CustomRewardCost  = 0,
                CustomRewardPrompt = "",
                RedeemedAt        = DateTime.Now.ToShortDateString()
            };
        }
    }
}
