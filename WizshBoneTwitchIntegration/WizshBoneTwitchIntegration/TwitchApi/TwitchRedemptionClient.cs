using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WizshBoneTwitchIntegration.TwitchApi.Models;

namespace WizshBoneTwitchIntegration.TwitchApi
{
    /// <summary>
    /// The redemption side of Helix's channel points API: completing or refunding a redemption, and listing the ones
    /// that are still waiting. Both only reach redemptions of rewards this app created. Call them on the main thread
    /// (see <see cref="TwitchHelixClient.SendAsync"/>).
    /// </summary>
    internal static class TwitchRedemptionClient
    {
        private const string RedemptionsPath = "channel_points/custom_rewards/redemptions";
        private const int PageSize = 50;
        private const int MaxPages = 20;

        /// <summary>Sets the redemption to Fulfilled (complete) or Canceled (refund the viewer's points).</summary>
        public static Task<TwitchHelixClient.Response> ResolveAsync(string broadcasterId, CustomRewardEvent entry, CustomRewardRedemptionState state)
        {
            string query = $"id={Uri.EscapeDataString(entry.RedemptionId)}"
                + $"&broadcaster_id={Uri.EscapeDataString(broadcasterId)}"
                + $"&reward_id={Uri.EscapeDataString(entry.CustomRewardId)}";
            string body = new JObject { ["status"] = state == CustomRewardRedemptionState.Fulfilled ? "FULFILLED" : "CANCELED" }.ToString(Formatting.None);

            return TwitchHelixClient.SendAsync(TwitchHelixClient.Patch, RedemptionsPath, query, body);
        }

        /// <summary>
        /// The redemptions of the reward that are still unfulfilled, newest first. With <paramref name="sinceUtc"/> the
        /// reading stops once it has reached redemptions made before that time (whole pages are returned, so some older
        /// ones come along); without it, every waiting redemption is read. A reward that no longer exists (Twitch answers
        /// 404) has none waiting: an empty list. null when Twitch could not be asked, its
        /// answer could not be read, or there are so many waiting that the page limit was hit first, so the list would
        /// be incomplete.
        /// </summary>
        public static async Task<List<CustomRewardEvent>> ListUnfulfilledAsync(string broadcasterId, string rewardId, DateTime? sinceUtc = null)
        {
            List<CustomRewardEvent> found = new List<CustomRewardEvent>();
            string cursor = null;

            try
            {
                for (int page = 0; page < MaxPages; page++)
                {
                    string query = $"broadcaster_id={Uri.EscapeDataString(broadcasterId)}"
                        + $"&reward_id={Uri.EscapeDataString(rewardId)}&status=UNFULFILLED&sort=NEWEST&first={PageSize}"
                        + (cursor == null ? "" : $"&after={Uri.EscapeDataString(cursor)}");

                    TwitchHelixClient.Response response = await TwitchHelixClient.SendAsync(HttpMethod.Get, RedemptionsPath, query);

                    // The reward is gone (e.g. redeems were switched off while this read was out): nothing waits on it
                    // any more, since Twitch marks a deleted reward's waiting redemptions FULFILLED. That includes the ones
                    // earlier pages returned, so they are dropped too.
                    if (response.Status == 404)
                        return new List<CustomRewardEvent>();

                    if (!response.IsSuccess)
                    {
                        Jotunn.Logger.LogWarning($"[WBTI] Could not read the pending redemptions of a reward: {response}");
                        return null;
                    }

                    JObject json = CustomRewardEventParser.ParseObject(response.Body);

                    // Newest first: once a redemption older than the window shows up, the rest is older still.
                    bool reachedOlder = false;

                    if (json["data"] is JArray data)
                    {
                        foreach (JToken item in data)
                        {
                            CustomRewardEvent redemption = CustomRewardEventParser.FromJson(item);
                            found.Add(redemption);

                            if (sinceUtc.HasValue && CustomRewardEventParser.TryParseRedeemedAt(redemption.RedeemedAt, out DateTime madeAt) && madeAt < sinceUtc.Value)
                                reachedOlder = true;
                        }
                    }

                    cursor = (string)json["pagination"]?["cursor"];

                    if (reachedOlder || string.IsNullOrEmpty(cursor))
                        return found;
                }

                Jotunn.Logger.LogWarning($"[WBTI] Too many redemptions are waiting on a reward to look through them all ({MaxPages * PageSize}).");
                return null;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not read the pending redemptions of a reward: {e.Message}");
                return null;
            }
        }

        /// <summary>What <see cref="GetAsync"/> found out about one redemption.</summary>
        public enum LookupResult
        {
            /// <summary>Twitch has the redemption; its status is in the out parameter.</summary>
            Found,

            /// <summary>The reward is gone. Deleting a reward marks its waiting redemptions FULFILLED (Twitch's docs).</summary>
            RewardGone,

            /// <summary>Twitch could not be asked, or the answer did not have the redemption.</summary>
            Failed,
        }

        /// <summary>
        /// Asks Twitch where one redemption stands now. Used after a complete or refund was answered with 404, which
        /// Twitch gives both for a redemption that is not waiting anymore and for a reward that is gone.
        /// </summary>
        public static async Task<LookupResult> GetAsync(string broadcasterId, string rewardId, string redemptionId, Action<CustomRewardRedemptionState> onFound)
        {
            try
            {
                string query = $"broadcaster_id={Uri.EscapeDataString(broadcasterId)}"
                    + $"&reward_id={Uri.EscapeDataString(rewardId)}&id={Uri.EscapeDataString(redemptionId)}";

                TwitchHelixClient.Response response = await TwitchHelixClient.SendAsync(HttpMethod.Get, RedemptionsPath, query);

                if (response.Status == 404)
                    return LookupResult.RewardGone;

                if (!response.IsSuccess)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Could not look up a redemption: {response}");
                    return LookupResult.Failed;
                }

                JObject json = CustomRewardEventParser.ParseObject(response.Body);

                if (json["data"] is JArray data && data.Count > 0)
                {
                    onFound(CustomRewardEventParser.FromJson(data[0]).Status);
                    return LookupResult.Found;
                }

                Jotunn.Logger.LogWarning("[WBTI] Twitch's answer to a redemption lookup did not have the redemption.");
                return LookupResult.Failed;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not look up a redemption: {e.Message}");
                return LookupResult.Failed;
            }
        }
    }
}
