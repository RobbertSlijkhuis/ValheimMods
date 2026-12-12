using Jotunn.Entities;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class RemoveLogsCommand : ConsoleCommand
    {
        public override string Name => "WBTIRemoveLogs";

        public override string Help => "Remove nearby logs spawned in by Twitch integration";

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

                // Logs are falling debris from a shower: the ImpactEffect branch of SpawnAbilityExtension.
                // Boats have an ImpactEffect too but belong to WBTIRemoveBoats.
                foreach (GameObject log in RedeemSpawnHelper.Find(Player.m_localPlayer.transform.position, scanRadius,
                    (zdo, go) => TwitchBasePersistentData.HasRedeemSpawnMark(zdo)
                        && go.GetComponentInChildren<ImpactEffect>(true) != null
                        && go.GetComponent<Ship>() == null))
                {
                    ZNetViewHelper.Destroy(log);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {Name}: {e}");
            }
        }
    }
}
