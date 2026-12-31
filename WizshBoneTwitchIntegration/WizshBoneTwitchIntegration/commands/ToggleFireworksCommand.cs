using System;
using Jotunn.Entities;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class ToggleFireworksCommand : ConsoleCommand
    {
        public override string Name => "WBTIToggleFireworks";
        public override string Help => "Turns the \"!fireworks\" chat command on or off, until the game is closed (it starts off). Usage: WBTIToggleFireworks [on|off], without a value it switches.";

        public override void Run(string[] args)
        {
            bool enabled = !FireworksChatHelper.ChatEnabled;

            if (args.Length > 0)
            {
                enabled = args[0].Equals("on", StringComparison.OrdinalIgnoreCase);

                if (!enabled && !args[0].Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    Jotunn.Logger.LogWarning($"[WBTI] '{args[0]}' is not on or off.");
                    return;
                }
            }

            FireworksChatHelper.ChatEnabled = enabled;

            string message = $"!fireworks is now {(enabled ? "on" : "off")}";
            Jotunn.Logger.LogWarning($"[WBTI] {message}.");

            if (Player.m_localPlayer != null)
                Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft, message);
        }
    }
}
