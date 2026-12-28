using Jotunn.Entities;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class RemoveAllCommand : ConsoleCommand
    {
        public override string Name => "WBTIRemoveAll";

        public override string Help => "Remove everything nearby that was spawned in by Twitch integration, creatures included, and undo its terrain edits. Dropped items stay";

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

                foreach (GameObject spawned in RedeemSpawnHelper.Find(Player.m_localPlayer.transform.position, scanRadius, IsFromRedeem))
                {
                    TwitchTerrainReset terrainReset = spawned.GetComponent<TwitchTerrainReset>();

                    // A terrain edit's marker removes itself once the terrain is restored.
                    if (terrainReset != null)
                        terrainReset.RemoveNow();
                    else
                        ZNetViewHelper.Destroy(spawned);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {Name}: {e}");
            }
        }

        // The redeem's id is on what a redeem's object created itself (an explosion, for example), which has no redeem marker.
        // Creatures and terrain edits are found as in WBTIRemoveCreatures and WBTIRemoveTerrainEdit.
        // MIGRATION(1.0.3): IsOldMarker, see RemoveTerrainEditCommand.
        private static bool IsFromRedeem(ZDO zdo, GameObject gameObject)
        {
            // Loot of a redeem creature or surprise chest has the redeem marker too, but it is the player's to pick up.
            if (gameObject.GetComponent<ItemDrop>() != null)
                return false;

            return TwitchBasePersistentData.HasRedeemSpawnMark(zdo)
                || TwitchBasePersistentData.HasRedeemId(zdo)
                || (gameObject.GetComponent<Character>() != null && ClaimHelper.IsRedeemCreature(zdo))
                || (gameObject.GetComponent<TwitchTerrainReset>() != null && TwitchTerrainReset.IsOldMarker(zdo));
        }
    }
}
