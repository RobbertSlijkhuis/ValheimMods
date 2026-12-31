using Jotunn.Entities;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class UsersBanList : ConsoleCommand
    {
        public override string Name => "WBTIBanList";

        public override string Help => "Show a list of banned Twitch users";

        public override void Run(string[] args)
        {
            if (args.Length > 0)
            {
                return;
            }

            Jotunn.Logger.LogWarning("[WBTI] Banned Twitch users:");

            foreach (ViewerEntry viewer in ViewerStore.GetCopies())
            {
                if (viewer.banned)
                    Jotunn.Logger.LogWarning($"[WBTI] - {viewer.name} ({(viewer.id == "" ? "not found yet" : "account found")})");
            }
        }
    }
}
