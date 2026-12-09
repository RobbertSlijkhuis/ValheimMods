using Jotunn.Entities;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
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
                float scanRadius = 30f;

                if (args.Length > 0)
                {
                    scanRadius = float.Parse(args[0]);
                }

                if (Player.m_localPlayer == null)
                    throw new Exception("Player is null");

                Collider[] objects = Physics.OverlapSphere(Player.m_localPlayer.transform.position, scanRadius, LayerMask.GetMask("character"));

                foreach (Collider obj in objects)
                {
                    GameObject gameObject = obj.transform.root.gameObject;

                    // Only what a redeem spawned, not a creature or tame that was claimed by hand. The marker is
                    // missing on creatures from before 6 July 2026 that weren't converted yet; their settings say it.
                    // MIGRATION(1.0.3): the IsRedeemCreature part, for those unconverted creatures (MigrateOldCreature
                    // adds the marker when it converts one).
                    bool isRedeemSpawn = gameObject.GetComponent<TwitchBasePersistentData>()?.IsRedeemSpawn ?? false;
                    bool isCreature = gameObject.GetComponent<Character>() != null;

                    if (isCreature && (isRedeemSpawn || TwitchCreatureClaim.IsRedeemCreature(gameObject)))
                    {
                        ZNetView netView = gameObject.GetComponent<ZNetView>();

                        if (netView == null || !netView.IsValid())
                            continue;

                        ZNetViewHelper.Destroy(gameObject);
                    }
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError(e);
            }
        }
    }
}
