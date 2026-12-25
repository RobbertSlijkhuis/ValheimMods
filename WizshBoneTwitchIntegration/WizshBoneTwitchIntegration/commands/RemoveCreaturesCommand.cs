using Jotunn.Entities;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class RemoveCreaturesCommand : ConsoleCommand
    {
        public override string Name => "WBTIRemoveCreatures";

        public override string Help => "Remove nearby creatures spawned in by Twitch integration";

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

                // Only what a redeem spawned, not a creature or tame that was claimed by hand. ClaimHelper.IsRedeemCreature
                // checks the redeem marker, and for creatures from before 6 July 2026 that weren't converted yet (no
                // marker) their settings. MIGRATION(1.0.3): that second part (MigrateOldCreature adds the marker).
                foreach (GameObject creature in RedeemSpawnHelper.Find(Player.m_localPlayer.transform.position, scanRadius,
                    (zdo, go) => go.GetComponent<Character>() != null && ClaimHelper.IsRedeemCreature(zdo)))
                {
                    ZNetViewHelper.Destroy(creature);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {Name}: {e}");
            }
        }
    }
}
