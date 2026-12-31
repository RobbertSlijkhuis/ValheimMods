namespace WizshBoneTwitchIntegration.TwitchApi.Models
{
    /// <summary>
    /// One redemption of a channel point reward, as the redeem code works with it. Built from an EventSub notification
    /// (TwitchEventSubClient), from the Helix redemption list (the queue read and the catch-up after a lost connection)
    /// or locally for a test redeem (TestRedeemEventHelper). Compared by reference: the redeem history keeps one instance
    /// per redemption id (RedeemHistory.AddOrGet), which goes through the redeem code and the bulk queue and carries
    /// the local state at the bottom.
    /// </summary>
    public class CustomRewardEvent
    {
        /// <summary>The redemption's own id; one made up in the game for a test redeem (<see cref="IsTest"/>).</summary>
        public string RedemptionId;

        public string BroadcasterId;
        public string BroadcasterName;

        public string RedeemerId;

        /// <summary>The viewer's login name. Not set on an event built in the game, like a test redeem.</summary>
        public string RedeemerLogin;

        /// <summary>The viewer's display name. Settable: WBTIFakeRedeemer gives a test redeem another viewer.</summary>
        public string RedeemerName;

        public string UserInput;
        public CustomRewardRedemptionState Status;

        public string CustomRewardId;
        public string CustomRewardTitle;
        public long CustomRewardCost;
        public string CustomRewardPrompt;

        public string RedeemedAt;

        // What follows is local state kept by the mod; nothing of it comes from Twitch.

        /// <summary>
        /// A test redeem (TestRedeemEventHelper): it exists only in the game, so completing or refunding it sends nothing to
        /// Twitch.
        /// </summary>
        public bool IsTest;

        /// <summary>The id of the <c>RedeemData</c> this redemption runs; set by HandleRedeem, empty on an event built elsewhere.</summary>
        public string RedeemId;

        /// <summary>The redeem is not in the active profile: left unresolved in the history for the streamer to decide.</summary>
        public bool IsUnknown;

        /// <summary>A complete or refund of this redemption is being sent to Twitch right now.</summary>
        public bool IsResolving;

        /// <summary>Twitch did not accept the last complete or refund, so the redemption is still waiting.</summary>
        public bool ResolveFailed;

        /// <summary>
        /// Why the redeem was rejected, in words for the viewer ("the streamer is inside a Twitch safe zone!"). Set before
        /// the refund; the chat message that tells the viewer follows once the refund result is known.
        /// </summary>
        public string RejectReason;
    }
}
