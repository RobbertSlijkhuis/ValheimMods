using Jotunn.Entities;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class RemoveChestsCommand : ConsoleCommand
    {
        public override string Name => "WBTIRemoveChests";

        public override string Help => "Remove nearby surprise chests";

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

                // TwitchSurpriseChest is on every iron/gold chest prefab, also ordinary ones never touched by a redeem,
                // so the redeem marker is what tells them apart.
                foreach (GameObject chest in RedeemSpawnHelper.Find(Player.m_localPlayer.transform.position, scanRadius,
                    (zdo, go) => TwitchBasePersistentData.HasRedeemSpawnMark(zdo) && go.GetComponent<TwitchSurpriseChest>() != null))
                {
                    ZNetViewHelper.Destroy(chest);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {Name}: {e}");
            }
        }
    }
}
