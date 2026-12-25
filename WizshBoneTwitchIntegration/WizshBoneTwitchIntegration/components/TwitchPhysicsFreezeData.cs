using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// A hazard or prop frozen by time stop zones on this game. Every game freezes its own copy. Held by the zones on
    /// this game that cover it (Hold/Release), like TwitchFreezeData for creatures: it unfreezes only when the last one
    /// lets go, so overlapping zones don't unfreeze it while another still covers it.
    ///
    /// The component stays on the object after unfreezing (IsFrozen false), so a zone that picks the object up again
    /// never holds a component that Unity is about to destroy. Read IsFrozen (or IsFrozenObject), not whether the
    /// component exists.
    /// </summary>
    internal class TwitchPhysicsFreezeData : MonoBehaviour
    {
        private Rigidbody m_rigidbody;
        private Projectile m_projectile;
        private TwitchWindmillPersistentData m_windmillData;
        private ParticleSystem[] m_particleSystems;
        private Aoe[] m_aoes;
        private bool[] m_aoeInitRun;
        private bool m_frozeRigidbody;

        // The zones on this game that keep it frozen.
        private readonly HashSet<TwitchTimeStopZone> m_holdingZones = new HashSet<TwitchTimeStopZone>();

        // The m_initiateEffect copies FreezeDamage created and parented under this object. Taken out again on Unfreeze.
        private readonly List<GameObject> m_createdEffects = new List<GameObject>();

        // True while held by a zone: damage is blocked and vanilla destroy timers are paused (FreezeDamage).
        public bool IsFrozen { get; private set; }

        // Set once the particle/rigidbody/etc. half of the freeze has run (FreezeVisual) - lets TwitchTimeStopZone
        // tell a damage-only-frozen object (a hazard still in its grace delay) apart from one that's fully handled.
        public bool VisualFrozen { get; private set; }

        private static readonly FieldInfo s_aoeInitRunField = typeof(Aoe)
            .GetField("m_initRun", BindingFlags.NonPublic | BindingFlags.Instance);

        // Reused by IsFrozenObject, so the search creates no new list. Not reentrant: nothing in it calls back here.
        private static readonly List<TwitchPhysicsFreezeData> s_parentBuffer = new List<TwitchPhysicsFreezeData>();

        /// <summary>
        /// Whether the object a component belongs to, or any of its parents, is frozen right now. Every freeze component
        /// up the chain counts, not only the nearest: one can sit inside another (each frozen separately), and an
        /// unfrozen inner one (the component stays after unfreezing) must not hide a frozen outer one.
        /// </summary>
        public static bool IsFrozenObject(Component component)
        {
            component.GetComponentsInParent(true, s_parentBuffer);

            try
            {
                foreach (TwitchPhysicsFreezeData freezeData in s_parentBuffer)
                {
                    if (freezeData.IsFrozen)
                        return true;
                }

                return false;
            }
            finally
            {
                s_parentBuffer.Clear();
            }
        }

        /// <summary>
        /// Whether a frozen Aoe's trigger/collision damage must be blocked (the Aoe.CauseTriggerDamage prefix). Unity still
        /// sends trigger and collision events to a disabled component, so disabling the Aoe alone doesn't stop this path.
        /// The zone check first, so it costs next to nothing while no time stop zone runs.
        /// </summary>
        public static bool BlocksTriggerDamage(Aoe aoe)
        {
            return TwitchTimeStopZone.AnyRunning && IsFrozenObject(aoe);
        }

        /// <summary>
        /// Whether a Ship/Floating/ZSyncTransform update must be skipped (the prefixes in TimeStopPatchesWBTI), which run
        /// every physics step for nearly every moving networked object. The zone check first: an object is only frozen
        /// while a zone on the active list holds it (a zone joins the list before it first holds anything, and releases
        /// everything before it leaves), so with no zone running the parent search is skipped.
        /// </summary>
        public static bool BlocksPhysics(Component component)
        {
            return TwitchTimeStopZone.AnyRunning && IsFrozenObject(component);
        }

        /// <summary>A zone on this game covers the object: its damage is blocked at once. Safe to call every poll.</summary>
        public void Hold(TwitchTimeStopZone zone)
        {
            m_holdingZones.Add(zone);
            FreezeDamage();
        }

        /// <summary>A zone no longer covers the object (it left, or the zone ended). Unfrozen when the last zone lets go.</summary>
        public void Release(TwitchTimeStopZone zone)
        {
            if (!m_holdingZones.Remove(zone) || m_holdingZones.Count > 0)
                return;

            Unfreeze();
        }

        // Blocks damage immediately, independent of the particle/visual freeze below. A zone calls it through Hold the
        // instant an Aoe spawns inside it (TwitchTimeStopZone.HoldNewHazard, from the Aoe.Awake() Harmony postfix in
        // harmony/TimeStopPatchesWBTI.cs), and from its poll for anything that was there before the zone. Must be
        // reachable synchronously, in the same frame an Aoe spawns, to close the window before Unity's next physics step
        // could otherwise deliver an instant trigger hit - a zone's own poll (which only runs every ~0.1s) alone is too
        // slow to react in time.
        //
        // Disabling the Aoe blocks its non-trigger damage (Aoe.OnDisable removes it from Aoe.
        // Instances, which MonoUpdaters.FixedUpdate iterates via CustomFixedUpdate - the only path
        // that ever calls Initiate()/CheckHits()/OnHit() for a non-trigger Aoe like Smite's area
        // and Detonate's). Trigger/collision damage (Smite's rod) still arrives, because Unity
        // sends those events to a disabled component too: the Aoe.CauseTriggerDamage prefix blocks
        // it while frozen (BlocksTriggerDamage). No Aoe setting is changed for this: Aoe.Awake builds
        // its hit mask once from m_hitCharacters, and this can run before another Aoe on the same
        // object has woken, so changing m_hitCharacters here left that Aoe unable to hit characters
        // for good (Smite's area, after a time stop).
        //
        // Some hazards' entire visual effect is created by Aoe.Initiate() itself (m_initiateEffect
        // - a public EffectList), not an independent always-playing ParticleSystem already present
        // on the prefab. Confirmed for Detonate's explosion: fx_blobLava_explosion (what
        // m_initiateEffect spawns) carries only a ZNetView, a TimedDestruction and ParticleSystems,
        // no Aoe/ImpactEffect/damage component of its own, so creating it directly here is safe
        // regardless of freeze state.
        // Disabling the Aoe above means the real Initiate() never runs until unfreeze, so nothing
        // would be visible at all until then - trigger that EffectList ourselves instead, entirely
        // bypassing Initiate()'s own CheckHits()/OnHit(). Reparenting what it spawns under this
        // root lets FreezeVisual find and (after a grace period, for hazards in TwitchTimeStopZone's
        // s_aoeGraceDelayByRootName) pause those particle systems the same way it already does for
        // Smite's rod.
        //
        // This runs on every game, so the effect is created local-only (ZNetView.m_forceDisableInit,
        // which makes its ZNetView remove itself in Awake): each game shows its own copy, and none
        // is sent to the others. In vanilla only the owner creates it (Aoe.Initiate).
        private void FreezeDamage()
        {
            try
            {
                if (IsFrozen)
                    return;

                IsFrozen = true;

                // Aoe.CustomFixedUpdate() (which decides whether to fire Initiate()/deal damage) only
                // runs on the owner's game, and only the owner moves a Rigidbody prop for everyone. The
                // owner freezes it itself: the zone is a distant object, so the owner has it loaded too
                // (see FreezeSyncHelper).
                m_aoes = GetComponentsInChildren<Aoe>(true);
                m_aoeInitRun = new bool[m_aoes.Length];

                for (int i = 0; i < m_aoes.Length; i++)
                {
                    // Snapshot m_initRun first - Aoe.OnEnable() unconditionally resets it to true,
                    // which would re-fire Initiate() (a second hit) on unfreeze if this was a
                    // single-shot Aoe whose one hit had already resolved before we froze it.
                    m_aoeInitRun[i] = s_aoeInitRunField != null && (bool)s_aoeInitRunField.GetValue(m_aoes[i]);
                    m_aoes[i].enabled = false;

                    // The flag is global: every ZNetView that wakes while it is set stays local, so it is set only for
                    // this one Create call, and always cleared again.
                    GameObject[] effects;

                    ZNetView.m_forceDisableInit = true;
                    try
                    {
                        effects = m_aoes[i].m_initiateEffect.Create(m_aoes[i].transform.position, m_aoes[i].transform.rotation);
                    }
                    finally
                    {
                        ZNetView.m_forceDisableInit = false;
                    }

                    // Without a ZNetView it is harmless as a child. While frozen it goes along if this root is removed;
                    // its own TimedDestruction is paused below. Unfreeze takes it out again before vanilla removes the
                    // root (see Unfreeze).
                    foreach (GameObject fx in effects)
                    {
                        fx.transform.SetParent(transform, worldPositionStays: true);
                        m_createdEffects.Add(fx);
                    }

                    // The real Initiate() still needs to fire normally once unfrozen, to deal the
                    // postponed damage (same as Smite) - but it would also re-run m_initiateEffect.
                    // Create(), spawning a second copy of the same effect we just triggered above.
                    // Permanently clearing the list on this instance prevents that, without
                    // touching the shared prefab template (Instantiate() deep-copies this array
                    // per clone, so other/future explosions are unaffected).
                    m_aoes[i].m_initiateEffect.m_effectPrefabs = Array.Empty<EffectList.EffectData>();
                }

                // A redeem's own timer (TwitchPersistentDestruction) pauses itself: its owner sees the
                // object is inside a running time stop zone and saves the time left in the ZDO.

                // Vanilla destroy timers (TimedDestruction, Ragdoll) keep running while frozen: they pause here with the
                // time left and continue from there on Unfreeze. A timer started later while this is frozen (the Smite
                // rod's, added right after spawn) is paused when it starts (FrozenTimerHelper.OnTimerStarted).
                FrozenTimerHelper.PauseUnder(gameObject);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchPhysicsFreezeData.FreezeDamage failed: " + e);
            }
        }

        /// <summary>
        /// The particle/rigidbody/etc. half of the freeze, once a zone holds the object. A zone calls it after a hazard's
        /// grace delay, so its strike or explosion is visible first. Safe to call every poll.
        /// </summary>
        public void FreezeVisual()
        {
            try
            {
                if (!IsFrozen || VisualFrozen)
                    return;

                // Freezes the effect's own particle simulation (e.g. the Smite lightning rod, or a
                // frozen creature's own status-effect/weapon VFX) in place, rather than letting it
                // keep animating while everything else is frozen. Always runs, even for a creature
                // root also managed by TwitchFreezeData below - particles are independent of the
                // Rigidbody/Animator conflict that guards against.
                m_particleSystems = GetComponentsInChildren<ParticleSystem>(true);

                foreach (ParticleSystem particles in m_particleSystems)
                    particles.Pause(false);

                // A creature's own melee-attack Aoe is often parented under the creature itself,
                // so this can resolve to the same root TwitchFreezeData is already managing for a
                // frozen enemy. Its Rigidbody/Animator are already handled there (via
                // RigidbodyConstraints, not isKinematic) - touching the Rigidbody again here would
                // just have the two freeze mechanisms fight each other on unfreeze.
                if (GetComponent<TwitchFreezeData>() != null)
                {
                    VisualFrozen = true;
                    return;
                }

                m_rigidbody = GetComponent<Rigidbody>();
                m_projectile = GetComponent<Projectile>();
                m_windmillData = GetComponent<TwitchWindmillPersistentData>();

                // Projectiles (arrows, spears, thrown weapons) move by manually integrating
                // velocity into the transform every frame rather than via the physics engine,
                // so freezing their Rigidbody (if any) wouldn't stop them - the component itself
                // has to be disabled to halt its Update/FixedUpdate.
                if (m_projectile != null)
                    m_projectile.enabled = false;

                // TwitchWindmillPersistentData owns the windmill's rotation/AOE/audio directly via
                // its own LateUpdate() - disabling it stops that while frozen.
                if (m_windmillData != null)
                    m_windmillData.enabled = false;

                if (m_rigidbody != null && !m_rigidbody.isKinematic)
                {
                    m_rigidbody.velocity = Vector3.zero;
                    m_rigidbody.angularVelocity = Vector3.zero;
                    m_rigidbody.isKinematic = true;
                    m_frozeRigidbody = true;
                }

                VisualFrozen = true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchPhysicsFreezeData.FreezeVisual failed: " + e);
            }
        }

        // The last holding zone let go. Undoes both halves; the component stays, ready to be held again.
        private void Unfreeze()
        {
            try
            {
                IsFrozen = false;
                VisualFrozen = false;

                if (m_projectile != null)
                    m_projectile.enabled = true;

                if (m_windmillData != null)
                    m_windmillData.enabled = true;

                if (m_particleSystems != null)
                {
                    foreach (ParticleSystem particles in m_particleSystems)
                    {
                        if (particles != null)
                            particles.Play(false);
                    }
                }

                if (m_aoes != null)
                {
                    for (int i = 0; i < m_aoes.Length; i++)
                    {
                        if (m_aoes[i] == null)
                            continue;

                        m_aoes[i].enabled = true;
                        s_aoeInitRunField?.SetValue(m_aoes[i], m_aoeInitRun[i]);
                    }
                }

                // TwitchPersistentDestruction resumes itself once the time stop zone is gone; vanilla destroy timers
                // paused in FreezeDamage() continue with the time they had left.
                FrozenTimerHelper.ResumeUnder(gameObject, this);

                // A one-shot Aoe fires on its owner's first tick after this and is removed in that same tick (Detonate's
                // Ttl is 0.01: Aoe.CustomFixedUpdate fires it, then counts down m_ttl). Unity destroys children with their
                // parent, so the effect is taken out first: it plays on and its own TimedDestruction (resumed above,
                // Trigger On Awake on fx_blobLava_explosion) removes it.
                foreach (GameObject fx in m_createdEffects)
                {
                    if (fx != null)
                        fx.transform.SetParent(null, worldPositionStays: true);
                }

                m_createdEffects.Clear();

                if (m_frozeRigidbody && m_rigidbody != null)
                    m_rigidbody.isKinematic = false;

                m_projectile = null;
                m_windmillData = null;
                m_particleSystems = null;
                m_aoes = null;
                m_rigidbody = null;
                m_frozeRigidbody = false;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchPhysicsFreezeData.Unfreeze failed: " + e);
            }
        }
    }
}
