using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// The ward's burn on a spawned creature: once it starts, it burns until the creature is dead.
    ///
    /// The creature's ZDO is the only place that says it burns. Whichever game owns the creature deals the damage, and
    /// every game shows its own flames, so nothing is handed over when the ownership changes, and it keeps burning after
    /// it was unloaded. Not a status effect: those only exist on the owner's game, and one with a fixed end leaves a
    /// creature alive that regenerated some health in the meantime.
    ///
    /// On every creature with a TwitchCreaturePersistentData, which adds it.
    /// </summary>
    internal class TwitchWardBurn : MonoBehaviour
    {
        private static readonly int s_burningHash = "WBTI_Creature_WardBurn".GetStableHashCode();

        private const float TickInterval = 1f;

        private ZNetView m_netView;
        private Character m_character;
        // A creature that burns never stops, so the ZDO isn't read again once it said so.
        private bool m_isBurning;
        private float m_tickTimer;

        public void Awake()
        {
            m_netView = GetComponent<ZNetView>();
            m_character = GetComponent<Character>();
        }

        // Only the owner starts it. A game that takes the creature over without having heard of the burn didn't hear of
        // the creature entering the zone either: the position and the burn are sent together (ZDOMan.SendZDOs).
        public void StartBurning()
        {
            if (m_isBurning || m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                return;

            m_netView.GetZDO().Set(s_burningHash, true);
        }

        public void FixedUpdate()
        {
            try
            {
                if (m_character == null || m_netView == null || !m_netView.IsValid())
                    return;

                if (!m_isBurning)
                {
                    if (!m_netView.GetZDO().GetBool(s_burningHash, false))
                        return;

                    m_isBurning = true;
                    SafeZoneBurnHelper.ShowFlames(m_character);
                }

                if (!m_netView.IsOwner() || m_character.IsDead())
                {
                    m_tickTimer = 0f;
                    return;
                }

                m_tickTimer += Time.fixedDeltaTime;

                if (m_tickTimer < TickInterval)
                    return;

                m_tickTimer -= TickInterval;
                SafeZoneBurnHelper.DealTick(m_character);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchWardBurn.FixedUpdate failed: " + e);
            }
        }
    }
}
