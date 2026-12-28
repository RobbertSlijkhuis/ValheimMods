using System;
using System.Reflection;
using UnityEngine;
using WizshBoneTwitchIntegration.Configs;

namespace WizshBoneTwitchIntegration.Components
{
    // Attached only to redeem-spawned Ships (see SpawnAbilityExtension.cs / PersistentComponentFlags.ShipIdlePhysics)
    // - never to player-built boats, which have no such component so ShipPatchesWBTI's Harmony prefix
    // is a no-op for them. Throttles Ship.CustomFixedUpdate to every Nth physics tick while nobody is
    // actively steering, since vanilla runs its full buoyancy simulation (5-point water sampling, up to
    // 6 AddForceAtPosition impulses, unconditional Rigidbody.WakeUp()) every tick regardless of
    // occupancy - expensive with many boats piled up at once (e.g. Boatpocalypse). High above the water or
    // over dry land it doesn't run at all, and the sail and ropes stop too (UpdateRigging).
    //
    // Purely local, per-client bookkeeping - no ZDO state. Every client decides its own cadence
    // independently; the only cross-client-sensitive input (ShipControlls.HaveValidUser()) is already
    // ZDO-backed by vanilla, so every client reaches the same "controlled?" answer regardless.
    internal class TwitchShipIdlePhysicsData : MonoBehaviour
    {
        // How far above the water Ship's own buoyancy force block considers "no need to apply force"
        // (Ship.m_disableLevel) plus a margin - past this, fully skip rather than throttle, since
        // nothing useful happens yet (still falling, or resting on land/another hull in the pile) and
        // letting an occasional large-dt tick through here would corrupt Ship's own
        // m_lastDepth/m_lastUpdateWaterForceTime water-impact-damage bookkeeping with a false reading.
        private const float FarAboveWaterMargin = 3f;

        // The distance check is itself cheap (Floating.GetWaterLevel has a cached fast path) but
        // there's no reason to re-sample every tick while nothing's changing quickly.
        private const float DistanceCheckInterval = 0.25f;

        private Ship m_ship;
        private WaterVolume m_waterVolumeCache;
        private float m_distanceCheckTimer;
        private bool m_nearWater;

        private float m_accumulatedDeltaTime;
        private int m_skippedTicks;

        // How long a boat must be out of the water before its sail and ropes stop: so waves at the waterline don't keep
        // switching them, and the ropes of a new boat have reached their position first.
        private const float RiggingOffDelay = 2f;

        // Read as a Behaviour: the project doesn't reference the game's cloth library.
        private static readonly FieldInfo s_sailClothField = typeof(Ship).GetField("m_sailCloth");

        private Behaviour m_sailCloth;
        private LineAttach[] m_ropes;
        private bool m_riggingOn = true;
        private float m_lastRiggingNeeded;

        public void Awake()
        {
            m_ship = GetComponent<Ship>();
            m_sailCloth = s_sailClothField?.GetValue(m_ship) as Behaviour;
            m_ropes = GetComponentsInChildren<LineAttach>(true);
            m_lastRiggingNeeded = Time.time;
        }

        // Called from ShipPatchesWBTI.Ship_CustomFixedUpdate_Prefix. Returns true to let the original
        // Ship.CustomFixedUpdate run this tick, false to skip it entirely. On a throttled "catch-up"
        // tick, fixedDeltaTime is rewritten to the accumulated elapsed time across the skipped ticks so
        // the force integration still accounts for the real elapsed time instead of under-correcting.
        public bool ShouldRunTick(ref float fixedDeltaTime)
        {
            try
            {
                if (m_ship == null)
                    return true;

                ShipControlls controlls = m_ship.m_shipControlls;

                // HaveValidUser() only becomes true via an explicit, successful helm interaction
                // (RequestControl/RequestRespons -> ZDOVars.s_user) - unlike HasPlayerOnboard(), it
                // doesn't churn from players getting shoved between hulls during the landing pile-up,
                // so it's safe to snap on/off immediately without waiting for a scheduled tick.
                if (controlls != null && controlls.HaveValidUser())
                {
                    m_accumulatedDeltaTime = 0f;
                    m_skippedTicks = 0;
                    UpdateRigging(needed: true);
                    return true;
                }

                m_distanceCheckTimer -= fixedDeltaTime;
                if (m_distanceCheckTimer <= 0f)
                {
                    m_distanceCheckTimer = DistanceCheckInterval;

                    // The center of mass, as in Ship.CustomFixedUpdate.
                    Vector3 center = m_ship.m_body.worldCenterOfMass;
                    float waterLevel = Floating.GetWaterLevel(center, ref m_waterVolumeCache);
                    float heightAboveWater = center.y - waterLevel - m_ship.m_waterLevelOffset;

                    // Low above the water, but over dry land (a beach): it can't float there either.
                    m_nearWater = heightAboveWater <= m_ship.m_disableLevel + FarAboveWaterMargin
                        && !(Heightmap.GetHeight(center, out float groundHeight) && groundHeight > waterLevel);
                }

                UpdateRigging(needed: m_nearWater);

                if (!m_nearWater)
                {
                    TakeUpsideDownDamage(fixedDeltaTime);
                    return false;
                }

                int throttle = Mathf.Max(1, PluginConfig.configShipIdlePhysicsThrottle.Value);

                m_accumulatedDeltaTime += fixedDeltaTime;

                if (++m_skippedTicks < throttle)
                    return false;

                fixedDeltaTime = m_accumulatedDeltaTime;
                m_accumulatedDeltaTime = 0f;
                m_skippedTicks = 0;
                return true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchShipIdlePhysicsData.ShouldRunTick failed: " + e);
                return true;
            }
        }

        // The game damages a boat that lies upside down inside Ship.CustomFixedUpdate, so a skipped tick has to do it here,
        // or such a boat on land never breaks. Only the owner, as in the game. Not in a time stop: its own prefix skips the
        // tick too, but this one still runs then (HarmonyX runs every prefix).
        private void TakeUpsideDownDamage(float fixedDeltaTime)
        {
            if (m_ship.IsOwner() && !TwitchPhysicsFreezeData.BlocksPhysics(m_ship))
                m_ship.UpdateUpsideDmg(fixedDeltaTime);
        }

        // The sail's cloth simulation and the ropes run every frame for every boat. Out of the water with nobody at the helm
        // nothing moves them (the sail only changes in the ticks skipped above), so they stop. Every game decides this for its
        // own copy. The cloth can be switched like this at any time, also while it is still being built (MagicaCloth keeps
        // track of it itself), and the ropes keep their last position on the boat.
        private void UpdateRigging(bool needed)
        {
            if (needed)
                m_lastRiggingNeeded = Time.time;

            bool on = needed || Time.time - m_lastRiggingNeeded < RiggingOffDelay;

            if (on == m_riggingOn)
                return;

            m_riggingOn = on;

            if (m_sailCloth != null)
                m_sailCloth.enabled = on;

            foreach (LineAttach rope in m_ropes)
            {
                if (rope != null)
                    rope.enabled = on;
            }
        }
    }
}
