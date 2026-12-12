using Jotunn.Entities;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class RemoveTimeStopCommand : ConsoleCommand
    {
        public override string Name => "WBTIRemoveTimeStop";

        public override string Help => "Remove time stop zones spawned in by Twitch integration";

        public override void Run(string[] args)
        {
            try
            {
                foreach (GameObject zone in RedeemSpawnHelper.Find(
                    (zdo, go) => TwitchBasePersistentData.HasRedeemSpawnMark(zdo) && go.GetComponent<TwitchTimeStopZone>() != null))
                {
                    ZNetViewHelper.Destroy(zone);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {Name}: {e}");
            }
        }
    }
}
