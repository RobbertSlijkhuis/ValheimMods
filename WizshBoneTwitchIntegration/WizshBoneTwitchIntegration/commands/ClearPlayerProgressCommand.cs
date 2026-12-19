using Jotunn.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// For testing the per-player progression conditions: removes every kill and material they count from the local
    /// character, like <see cref="ClearBossKeysCommand"/> does for the world keys. Changes the character's real data,
    /// which is saved with it at the next profile save. To get a kill or material back, kill the creature or pick up the
    /// item again. Known recipes stay known; achievement stats (the other m_playerStats slots) are not touched.
    /// </summary>
    internal class ClearPlayerProgressCommand : ConsoleCommand
    {
        public override string Name => "WBTIClearPlayerProgress";

        public override string Help => "Remove all boss/creature kills and materials the redeem conditions count from your character (test only)";

        public override void Run(string[] args)
        {
            try
            {
                Player player = Player.m_localPlayer;
                PlayerProfile profile = Game.instance?.GetPlayerProfile();

                if (player == null || profile == null)
                {
                    Jotunn.Logger.LogWarning("[WBTI] WBTIClearPlayerProgress needs a spawned player.");
                    return;
                }

                // Slot 0 holds the stats the conditions read (PlayerProfile.IncrementStatEnemy); each of its dictionaries
                // is one kill modifier, so the kill is removed from all of them.
                int kills = 0;
                List<string> enemyNames = ProgressionHelper.GetConditionEnemyNames().ToList();

                foreach (Dictionary<string, float> enemyStats in profile.m_playerStats[0].m_enemyStats)
                {
                    foreach (string enemyName in enemyNames)
                    {
                        if (enemyStats != null && enemyStats.Remove(enemyName))
                            kills++;
                    }
                }

                int materials = 0;

                foreach (string sharedName in ProgressionHelper.GetConditionMaterialNames())
                {
                    if (player.m_knownMaterial.Remove(sharedName))
                        materials++;
                }

                player.UpdateKnownRecipesList();
                ProgressionHelper.NotifyChanged();

                Jotunn.Logger.LogWarning($"[WBTI] WBTIClearPlayerProgress removed {kills} kill stat entries and {materials} known materials.");
            }
            catch (Exception error)
            {
                Jotunn.Logger.LogError(error);
            }
        }
    }
}
