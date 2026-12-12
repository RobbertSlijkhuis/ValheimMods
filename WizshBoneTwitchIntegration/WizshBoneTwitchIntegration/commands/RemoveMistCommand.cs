using Jotunn.Entities;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class RemoveMistCommand : ConsoleCommand
    {
        public override string Name => "WBTIRemoveMist";

        public override string Help => "Remove nearby mist spawned in by Twitch integration";

        public override void Run(string[] args)
        {
            try
            {
                float scanRadius = 100f;

                if (args.Length > 0)
                {
                    if (!NumberHelper.TryParseFloat(args[0], out scanRadius))
                        throw new Exception("Invalid radius: " + args[0]);
                }

                if (Player.m_localPlayer == null)
                    throw new Exception("Player is null");

                foreach (GameObject mist in RedeemSpawnHelper.Find(Player.m_localPlayer.transform.position, scanRadius,
                    (zdo, go) => TwitchBasePersistentData.HasRedeemSpawnMark(zdo) && go.GetComponent<Mister>() != null))
                {
                    ZNetViewHelper.Destroy(mist);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {Name}: {e}");
            }
        }
    }
}
