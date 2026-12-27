using Jotunn.Entities;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// Debug aid for the redeem history: test redeems (WBTIUseRedeem, the Test button) are kept out of it, so this fills
    /// it with fake waiting redeems instead (<see cref="TwitchCustomRewards.SeedHistory"/>).
    /// </summary>
    internal class HistorySeedCommand : ConsoleCommand
    {
        private const int DefaultCount = 50;

        public override string Name => "WBTIHistorySeed";

        public override string Help =>
            $"Add fake waiting redeems to the redeem history (default {DefaultCount}, up to {TestRedeemEventHelper.MaxSeededHistory} in the history). Completing or refunding them sends nothing to Twitch. Gone after a logout or loading a world.";

        public override void Run(string[] args)
        {
            int count = DefaultCount;

            if (args.Length > 0 && (!int.TryParse(args[0], out count) || count < 1 || count > TestRedeemEventHelper.MaxSeededHistory))
            {
                Jotunn.Logger.LogWarning($"[WBTI] Usage: WBTIHistorySeed [1-{TestRedeemEventHelper.MaxSeededHistory}]");
                return;
            }

            TwitchCustomRewards rewards = LiveRedeemsHelper.GetRewards();

            if (rewards == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] History seed: no world loaded.");
                return;
            }

            int seeded = rewards.SeedHistory(count);
            Jotunn.Logger.LogWarning($"[WBTI] History seed: {seeded} fake redeems added ({rewards.m_redeemHistory.Count}/{RedeemHistory.MaxSize} in the history).");
        }
    }
}
