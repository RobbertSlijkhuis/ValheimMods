using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Configs;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// On the Game object: runs <see cref="LootCrateHelper"/>'s check at the configured interval. Holds whether items are
    /// being collected, so that starts over with every world.
    /// </summary>
    internal class LootCrateSpawner : MonoBehaviour
    {
        private float m_sinceLastCheck;
        private bool m_collecting;

        private void Update()
        {
            m_sinceLastCheck += Time.deltaTime;

            if (m_sinceLastCheck < PluginConfig.configLootCrateInterval.Value)
                return;

            m_sinceLastCheck = 0f;

            if (Player.m_localPlayer == null)
                return;

            try
            {
                LootCrateHelper.Tick(ref m_collecting);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] LootCrateSpawner.Update failed: " + e);
            }
        }
    }
}
