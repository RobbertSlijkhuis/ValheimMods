using Jotunn.Entities;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// Debug aid: console/Redeems-tab test redeems come from the logged-in streamer (TestRedeemEventHelper).
    /// While a fake redeemer is set, those test events get a "seed-" Twitch ID instead, which lets the whole
    /// chain - leaderboard entry, object tags, death credit - be tested as another viewer without live Twitch
    /// redeems. "seed-" entries are removed by WBTILeaderboardClear.
    /// </summary>
    internal class FakeRedeemerCommand : ConsoleCommand
    {
        public static string Id { get; private set; }

        public override string Name => "WBTIFakeRedeemer";

        public override string Help => "Give console/Redeems-tab test redeems a fake viewer so leaderboard + death credit can be tested. Usage: WBTIFakeRedeemer <name> (on), WBTIFakeRedeemer off. Clear the data with WBTILeaderboardClear.";

        public override void Run(string[] args)
        {
            if (args.Length == 0 || args[0].ToLowerInvariant() == "off")
            {
                Id = null;
                Jotunn.Logger.LogWarning("[WBTI] Fake redeemer: off. Test redeems are not counted anywhere again.");
                return;
            }

            Id = args[0];
            Jotunn.Logger.LogWarning($"[WBTI] Fake redeemer: test redeems now count as viewer '{Id}' (id {LeaderboardHelper.SeedIdPrefix}{Id}).");
        }

        /// <summary>Stamps a test event with the fake viewer, if one is set.</summary>
        public static void Apply(CustomRewardEvent customRewardEvent)
        {
            if (Id == null || customRewardEvent == null)
                return;

            customRewardEvent.RedeemerId = LeaderboardHelper.SeedIdPrefix + Id;
            customRewardEvent.RedeemerName = Id;
        }
    }
}
