using System;
using System.Collections.Generic;
using System.Linq;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Helpers
{
    // Builds the CustomRewardEvent for a locally triggered ("test") redeem. Every string is set
    // (to "" unless something meaningful applies), like the ones built from Twitch's JSON.
    // IsTest marks it as one. The ones from Create are run but stay out of the redeem history; the ones from CreateSeeds
    // are only put in the history, never run.
    internal static class TestRedeemEventHelper
    {
        /// <summary>
        /// Seeding stops at this many entries in the history. The rest is left for real redemptions, so those don't push
        /// each other out of a history filled with fake ones.
        /// </summary>
        public const int MaxSeededHistory = 900;

        /// <summary>
        /// Up to <paramref name="count"/> fake waiting redemptions of the active profile's redeems, for a history that holds
        /// <paramref name="historyCount"/> entries now: fewer when it would pass <see cref="MaxSeededHistory"/>.
        /// </summary>
        public static List<CustomRewardEvent> CreateSeeds(int count, int historyCount)
        {
            List<string> titles = (RedeemHelper.redeems ?? new List<RedeemData>())
                .Where(redeem => !string.IsNullOrEmpty(redeem.title))
                .Select(redeem => RedeemManager.GetFullTitle(redeem))
                .ToList();

            if (titles.Count == 0)
                titles.AddRange(new[] { "Meteor", "Weather", "Surprise chest" });

            count = Math.Min(count, MaxSeededHistory - historyCount);

            Random random = new Random();
            List<CustomRewardEvent> seeds = new List<CustomRewardEvent>();

            for (int i = 1; i <= count; i++)
            {
                seeds.Add(new CustomRewardEvent
                {
                    IsTest            = true,
                    RedemptionId      = "seed-" + Guid.NewGuid(),   // the history holds one entry per id
                    BroadcasterId     = "",
                    RedeemerId        = "",
                    BroadcasterName   = "",
                    RedeemerName      = "SeedViewer" + i,
                    UserInput         = "",
                    Status            = CustomRewardRedemptionState.Unfulfilled,
                    CustomRewardId    = "",
                    CustomRewardTitle = titles[random.Next(titles.Count)],
                    RedeemId          = "",
                    CustomRewardCost  = random.Next(1, 20) * 100,
                    CustomRewardPrompt = "",
                    RedeemedAt        = DateTime.Now.ToShortDateString()
                });
            }

            return seeds;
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
                IsTest            = true,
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
