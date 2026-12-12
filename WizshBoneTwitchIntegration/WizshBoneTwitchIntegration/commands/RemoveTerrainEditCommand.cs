using Jotunn.Entities;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class RemoveTerrainEditCommand : ConsoleCommand
    {
        public override string Name => "WBTIRemoveTerrainEdit";

        public override string Help => "Undo nearby terrain edits made by Twitch integration (including permanent ones) and restore the original terrain";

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

                // Every terrain edit spawns a marker, permanent or timed. MIGRATION(1.0.3): IsOldMarker, for markers
                // from 1.0.0 and 1.0.1, which have no redeem marker (see TwitchTerrainReset.IsOldMarker).
                foreach (GameObject marker in RedeemSpawnHelper.Find(Player.m_localPlayer.transform.position, scanRadius,
                    (zdo, go) => go.GetComponent<TwitchTerrainReset>() != null
                        && (TwitchBasePersistentData.HasRedeemSpawnMark(zdo) || TwitchTerrainReset.IsOldMarker(zdo))))
                {
                    marker.GetComponent<TwitchTerrainReset>().RemoveNow();
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {Name}: {e}");
            }
        }
    }
}
