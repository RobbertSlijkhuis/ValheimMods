using Jotunn.Entities;
using System.Collections.Generic;
using System.Linq;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class UserUnbanCommand : ConsoleCommand
    {
        public override string Name => "WBTIUnbanUser";

        public override string Help => "Unban a Twitch user";

        public override List<string> CommandOptionList()
        {
            return ViewerStore.GetCopies().Where(viewer => viewer.banned).Select(viewer => viewer.name).ToList();
        }

        public override void Run(string[] args)
        {
            if (args.Length == 0)
            {
                return;
            }

            ViewerHelper.Unban(args[0]);
        }
    }
}
