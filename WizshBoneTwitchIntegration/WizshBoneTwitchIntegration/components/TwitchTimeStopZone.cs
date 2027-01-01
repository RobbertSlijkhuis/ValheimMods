using System;
using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Components
{
    internal class TwitchTimeStopZone : MonoBehaviour
    {
        private bool m_freezeEnemies;
        private bool m_freezePlayer;
        private bool m_freezeProjectiles;
        private bool m_localPlayerRegistered;
        private float m_radius;
        private float m_physicsPollTimer;
        private ZNetView m_netView;
        private ZDOID m_attachTargetZdoid = ZDOID.None;
        private Transform m_attachTarget;
        private readonly HashSet<ZDOID> m_registeredCreatures = new HashSet<ZDOID>();
        private readonly HashSet<GameObject> m_registeredPhysicsObjects = new HashSet<GameObject>();
        private readonly List<GameObject> m_departedPhysicsObjects = new List<GameObject>();
        private readonly Dictionary<GameObject, float> m_pendingAoeFreezeTimers = new Dictionary<GameObject, float>();

        // Reused by every poll (RefreshPhysicsObjectFreezes), so a poll creates no new objects. The overlap buffer grows
        // when a query fills it, and is shared by all zones so it only grows once per session: polls never run at the
        // same time, and a poll is done with it before it returns.
        private readonly HashSet<GameObject> m_stillPresent = new HashSet<GameObject>();
        private static Collider[] s_overlapBuffer = new Collider[128];

        // Gives a hazard's particle effect time to actually play before it gets paused - without
        // this, the zone's poll can catch (and pause) it on the very first tick after it appears,
        // before anything is visible, which looks wrong. Applies both to effects already present
        // on the prefab from spawn (Smite's rod) and ones TwitchPhysicsFreezeData.FreezeDamage
        // creates and reparents under the root itself (Detonate's explosion, via m_initiateEffect).
        // Tuned per hazard since a slow-developing effect (a rod descending) and a near-instant
        // one (an explosion burst) don't need the same amount of time to "show" before pausing.
        private static readonly Dictionary<string, float> s_aoeGraceDelayByRootName = new Dictionary<string, float>
        {
            { "lightningAOE(Clone)", 0.3f },       // Smite - lightning rod striking the ground
            { "BlobLava_explosion(Clone)", 0.2f }, // Detonate - vanilla Blob death explosion burst
        };

        // Unity only raises OnTriggerEnter/Exit for a collider pair if at least one side has a
        // Rigidbody. Projectiles (arrows, spears) move by manually integrating a velocity field
        // rather than via physics and carry no Rigidbody at all, so they'd never raise a trigger
        // event no matter how the zone's collider is set up. Fast-moving hazards (log rain,
        // meteors) can also tunnel through a thin trigger volume within a single physics step.
        // Polling OverlapSphere sidesteps both problems.
        private const float PhysicsPollInterval = 0.1f;

        // Tracks how many active zones currently have the local player frozen, so overlapping
        // zones don't unfreeze the player while still standing in another one.
        private static int s_localPlayerFreezeCount = 0;

        // Lets code outside any particular zone instance (e.g. a hazard that just spawned) reach the
        // active zones synchronously, rather than waiting for a zone's own poll to discover it later -
        // see HoldNewHazard and IsInsideAnyZone.
        private static readonly List<TwitchTimeStopZone> s_activeZones = new List<TwitchTimeStopZone>();

        private static readonly int s_configuredHash        = "WBTI_TimeStopZone_Configured".GetStableHashCode();
        private static readonly int s_radiusHash             = "WBTI_TimeStopZone_Radius".GetStableHashCode();
        private static readonly int s_freezeEnemiesHash      = "WBTI_TimeStopZone_FreezeEnemies".GetStableHashCode();
        private static readonly int s_freezePlayerHash       = "WBTI_TimeStopZone_FreezePlayer".GetStableHashCode();
        private static readonly int s_freezeProjectilesHash  = "WBTI_TimeStopZone_FreezeProjectiles".GetStableHashCode();
        private static readonly int s_durationHash           = "WBTI_TimeStopZone_Duration".GetStableHashCode();
        private static readonly int s_attachUserIdHash       = "WBTI_TimeStopZone_AttachUserID".GetStableHashCode();
        private static readonly int s_attachObjIdHash        = "WBTI_TimeStopZone_AttachObjID".GetStableHashCode();

        // Only the client that triggers the redeem calls Initialize() directly. Every other client
        // gets its own replicated copy of this networked zone via ZNetView, so it must read the same
        // config back out of the ZDO here to configure itself identically.
        public void Awake()
        {
            try
            {
                m_netView = GetComponent<ZNetView>();

                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

                if (!zdo.GetBool(s_configuredHash, false))
                    return;

                ZDOID attachZdoid = new ZDOID(zdo.GetLong(s_attachUserIdHash, 0L), (uint)zdo.GetInt(s_attachObjIdHash, 0));

                ApplyConfig(
                    zdo.GetFloat(s_radiusHash, 0f),
                    zdo.GetBool(s_freezeEnemiesHash, false),
                    zdo.GetBool(s_freezePlayerHash, false),
                    zdo.GetBool(s_freezeProjectilesHash, false),
                    zdo.GetFloat(s_durationHash, 0f),
                    attachZdoid);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTimeStopZone.Awake failed: " + e);
            }
        }

        public void Initialize(float radius, bool freezeEnemies, bool freezePlayer, bool freezeProjectiles, float duration, ZDOID attachTarget)
        {
            try
            {
                radius = ClampRadius(radius);

                if (m_netView != null && m_netView.IsValid())
                {
                    ZDO zdo = m_netView.GetZDO();
                    zdo.Set(s_radiusHash, radius);
                    zdo.Set(s_freezeEnemiesHash, freezeEnemies);
                    zdo.Set(s_freezePlayerHash, freezePlayer);
                    zdo.Set(s_freezeProjectilesHash, freezeProjectiles);
                    zdo.Set(s_durationHash, duration);
                    zdo.Set(s_attachUserIdHash, attachTarget.UserID);
                    zdo.Set(s_attachObjIdHash, (int)attachTarget.ID);
                    zdo.Set(s_configuredHash, true);
                }

                ApplyConfig(radius, freezeEnemies, freezePlayer, freezeProjectiles, duration, attachTarget);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTimeStopZone.Initialize failed: " + e);
            }
        }

        // Also applied to zones saved with another radius, and in Covers, so every game uses the same radius.
        private static float ClampRadius(float radius)
        {
            return Mathf.Clamp(radius, TimeStopData.MinRadius, TimeStopData.MaxRadius);
        }

        private void ApplyConfig(float radius, bool freezeEnemies, bool freezePlayer, bool freezeProjectiles, float duration, ZDOID attachTarget)
        {
            radius = ClampRadius(radius);

            m_freezeEnemies      = freezeEnemies;
            m_freezePlayer       = freezePlayer;
            m_freezeProjectiles  = freezeProjectiles;
            m_radius             = radius;
            m_attachTargetZdoid  = attachTarget;

            SphereCollider sphereCollider = GetComponentInChildren<SphereCollider>();
            if (sphereCollider != null)
                sphereCollider.radius = radius;

            ParticleSystem particles = GetComponentInChildren<ParticleSystem>();
            if (particles != null)
                particles.gameObject.SetActive(false);

            ShieldDomeHelper.ShowDome(this, transform.position, radius, ShieldColors.TimeStop);

            if (!s_activeZones.Contains(this))
                s_activeZones.Add(this);

            if (m_freezeProjectiles || m_freezeEnemies || m_freezePlayer)
                RefreshPhysicsObjectFreezes();
        }

        // Every zone covering a hazard that just spawned holds it at once (from the Aoe.Awake() postfix), instead of
        // waiting for its own poll - Aoe's trigger-based hits can fire within the same physics step the hazard is
        // created, faster than any poll interval could react. Registered at once too, so the zone's end always releases
        // it, even when it spawned just before. Only the particle pause waits (s_aoeGraceDelayByRootName). Uses the
        // root's position, the same as the poll, so the poll doesn't see it as departed right away.
        public static void HoldNewHazard(Aoe aoe)
        {
            GameObject root = aoe.transform.root.gameObject;

            foreach (TwitchTimeStopZone zone in s_activeZones)
            {
                if (zone == null || !zone.m_freezeProjectiles)
                    continue;

                if (Vector3.Distance(zone.transform.position, root.transform.position) > zone.m_radius)
                    continue;

                if (s_aoeGraceDelayByRootName.ContainsKey(root.name) && !zone.m_pendingAoeFreezeTimers.ContainsKey(root))
                    zone.m_pendingAoeFreezeTimers[root] = Time.time;

                zone.HoldPhysicsObject(root);
            }
        }

        /// <summary>Whether the zone with this ZDO covers the position, from the ZDO alone (FreezeSyncHelper asks the server this).</summary>
        public static bool Covers(ZDO zoneZdo, Vector3 position)
        {
            return zoneZdo.GetBool(s_configuredHash, false)
                && Vector3.Distance(zoneZdo.GetPosition(), position) <= ClampRadius(zoneZdo.GetFloat(s_radiusHash, 0f));
        }

        // Whether any zone runs on this game. A cheap first check for code that runs very often (BlocksTriggerDamage).
        public static bool AnyRunning => s_activeZones.Count > 0;

        // Whether a position is inside any running zone, whatever its settings. Timers pause there
        // (TwitchPersistentDestruction) and traps don't fire (TwitchTrapTimeStopHold).
        public static bool IsInsideAnyZone(Vector3 position)
        {
            foreach (TwitchTimeStopZone zone in s_activeZones)
            {
                if (zone != null && Vector3.Distance(zone.transform.position, position) <= zone.m_radius)
                    return true;
            }

            return false;
        }

        public void FixedUpdate()
        {
            if (!m_freezeProjectiles && !m_freezeEnemies && !m_freezePlayer)
                return;

            m_physicsPollTimer -= Time.fixedDeltaTime;
            if (m_physicsPollTimer > 0f)
                return;

            m_physicsPollTimer = PhysicsPollInterval;
            RefreshPhysicsObjectFreezes();
        }

        // Keeps the zone (and its dome) centered on the boat/tame it was cast on top of, so it
        // follows along instead of being left behind. Only position is copied - not rotation -
        // so the spherical zone doesn't tilt with a rocking boat. If the target is ever destroyed
        // mid-duration, this just stops updating and the zone freezes in place for the rest of
        // its lifetime.
        public void LateUpdate()
        {
            if (m_attachTargetZdoid == ZDOID.None)
                return;

            if (m_attachTarget == null)
            {
                GameObject target = ZNetScene.instance?.FindInstance(m_attachTargetZdoid);
                if (target == null)
                    return;

                m_attachTarget = target.transform;
            }

            transform.position = m_attachTarget.position;
            ShieldDomeHelper.ShowDome(this, transform.position, m_radius, ShieldColors.TimeStop);

            // The zone's own ZDO otherwise never moves from its spawn point (ZNetView only sets a
            // ZDO's position once, at creation) - and ZDOMan uses that stored position to decide
            // which sector the zone belongs to, and therefore which peers it even gets sent to.
            // Without this, only the owner (who always keeps their own ZDOs loaded) and any peer
            // who happened to be near the original cast spot would ever see this zone once the
            // boat/tame sails off - everyone else would never receive it at all. Mirrors how
            // ZSyncTransform.OwnerSync() keeps a moving networked object's ZDO position current.
            if (m_netView != null && m_netView.IsValid() && m_netView.IsOwner())
                m_netView.GetZDO().SetPosition(transform.position);
        }

        // Polls for physics props (logs, debris, arrows, spears, etc.) and characters currently
        // inside the zone and freezes/unfreezes them as they enter/leave, since we can't rely on
        // OnTriggerEnter/Exit alone for these (see the PhysicsPollInterval comment above, and the
        // character-catching block below).
        private void RefreshPhysicsObjectFreezes()
        {
            try
            {
                HashSet<GameObject> stillPresent = m_stillPresent;
                stillPresent.Clear();

                // Windmills, doors, and Rigidbody-driven hazards (log rain/meteor debris once it
                // has landed, etc.) are all found via physical overlap, since they all carry a
                // Collider. Same query as Physics.OverlapSphere (same default layer mask and trigger
                // setting), into a reused buffer; a full buffer may have missed colliders, so it is
                // doubled and the query run again.
                int overlapCount = Physics.OverlapSphereNonAlloc(transform.position, m_radius, s_overlapBuffer);

                while (overlapCount == s_overlapBuffer.Length)
                {
                    s_overlapBuffer = new Collider[s_overlapBuffer.Length * 2];
                    overlapCount = Physics.OverlapSphereNonAlloc(transform.position, m_radius, s_overlapBuffer);
                }

                for (int i = 0; i < overlapCount; i++)
                {
                    Collider collider = s_overlapBuffer[i];
                    Character character = collider.GetComponentInParent<Character>();

                    if (character != null)
                    {
                        // OnTriggerEnter only fires for a collider pair's first transition into
                        // overlap - a character already standing inside the zone's radius the
                        // moment it (or the character) first loads on this client (a newly-joined
                        // player, or someone just walking into render range of an already-active
                        // zone with a creature already inside it) never raises that event at all,
                        // since there's no "not touching -> touching" transition to detect.
                        // HandleCharacterEnter already dedupes (m_registeredCreatures /
                        // m_localPlayerRegistered), so calling it every poll tick is safe.
                        if (m_freezeEnemies || m_freezePlayer)
                            HandleCharacterEnter(character);

                        continue;
                    }

                    if (!m_freezeProjectiles)
                        continue;

                    GameObject target = ResolvePhysicsTarget(collider);
                    if (target == null)
                        continue;

                    // Physics.OverlapSphere only guarantees the collider that matched touches the
                    // sphere - not that the resolved target's own root position does. For a large
                    // structure like a windmill (whose propeller/blades extend well past its base),
                    // that collider can reach into the zone from well beyond m_radius. Re-check
                    // against the root position explicitly, same as the Projectile/Aoe scans below,
                    // so "in range" means the same thing across every detection path.
                    if (Vector3.Distance(target.transform.position, transform.position) > m_radius)
                        continue;

                    RegisterPhysicsObject(target, stillPresent);
                }

                // Clean LiveHazardHelper's lists now, while nothing walks them - also when this zone doesn't freeze
                // projectiles and returns below.
                LiveHazardHelper.RemoveDestroyed(LiveHazardHelper.Projectiles);
                LiveHazardHelper.RemoveDestroyed(LiveHazardHelper.Aoes);

                if (!m_freezeProjectiles)
                    return;

                // While walking the lists, LiveHazardHelper.Add doesn't clean them (that would shift the entries not
                // reached yet). Always cleared again, also when something below throws.
                LiveHazardHelper.Walking = true;

                try
                {
                    // Projectile (arrows, spears, thrown weapons, meteors while in flight) uses
                    // raycasts for hit detection (see m_rayRadius) rather than a Collider, so it can
                    // be entirely invisible to OverlapSphere. Scan live instances directly by distance
                    // instead of going through a collider hierarchy. LiveHazardHelper's lists hold every
                    // live one; by index, and destroyed/inactive ones skipped (as FindObjectsByType did).
                    List<Projectile> projectiles = LiveHazardHelper.Projectiles;

                    for (int i = 0; i < projectiles.Count; i++)
                    {
                        Projectile projectile = projectiles[i];

                        if (projectile == null || !projectile.gameObject.activeInHierarchy)
                            continue;

                        if (Vector3.Distance(projectile.transform.position, transform.position) > m_radius)
                            continue;

                        RegisterPhysicsObject(projectile.gameObject, stillPresent);
                    }

                    // Any Aoe (Twitch-spawned hazard or vanilla attack - monster claws, thorns, etc.)
                    // carries no physics Collider of its own on the root, so - like Projectile above -
                    // it's invisible to the OverlapSphere pass. Damage is already blocked synchronously
                    // the instant an Aoe spawns inside an already-active zone (HoldNewHazard, from the
                    // Aoe.Awake() postfix in harmony/TimeStopPatchesWBTI.cs) - this poll keeps holding it,
                    // (eventually) pauses the particle effect too, and catches the case where the zone
                    // appears only after the Aoe already spawned.
                    // Disabled Aoes stay in (a frozen Aoe is disabled); only inactive ones are skipped.
                    List<Aoe> aoes = LiveHazardHelper.Aoes;

                    for (int i = 0; i < aoes.Count; i++)
                    {
                        Aoe aoe = aoes[i];

                        if (aoe == null || !aoe.gameObject.activeInHierarchy)
                            continue;

                        GameObject aoeRoot = aoe.transform.root.gameObject;

                        if (Vector3.Distance(aoeRoot.transform.position, transform.position) > m_radius)
                            continue;

                        // The damage is held at once. Only hazards in s_aoeGraceDelayByRootName need a moment
                        // to visually develop before their particles are paused - other Aoe hazards have no
                        // such animation and are paused the instant they're seen instead.
                        bool freezeVisual = true;
                        TwitchPhysicsFreezeData existing = aoeRoot.GetComponent<TwitchPhysicsFreezeData>();

                        if ((existing == null || !existing.VisualFrozen) && s_aoeGraceDelayByRootName.TryGetValue(aoeRoot.name, out float graceDelay))
                        {
                            if (!m_pendingAoeFreezeTimers.TryGetValue(aoeRoot, out float firstSeen))
                            {
                                firstSeen = Time.time;
                                m_pendingAoeFreezeTimers[aoeRoot] = firstSeen;
                            }

                            freezeVisual = Time.time - firstSeen >= graceDelay;
                        }

                        RegisterPhysicsObject(aoeRoot, stillPresent, freezeVisual);
                    }
                }
                finally
                {
                    LiveHazardHelper.Walking = false;
                }

                m_departedPhysicsObjects.Clear();
                foreach (GameObject registered in m_registeredPhysicsObjects)
                {
                    if (registered == null || !stillPresent.Contains(registered))
                        m_departedPhysicsObjects.Add(registered);
                }

                foreach (GameObject departed in m_departedPhysicsObjects)
                {
                    m_registeredPhysicsObjects.Remove(departed);
                    m_pendingAoeFreezeTimers.Remove(departed);

                    // "?." bypasses Unity's overloaded == and doesn't detect a destroyed-but-not-
                    // yet-GC'd GameObject, so it would still try (and throw) on one - use a proper
                    // null check instead. Nothing to release if the object is already gone anyway.
                    if (departed == null)
                        continue;

                    TwitchPhysicsFreezeData freezeData = departed.GetComponent<TwitchPhysicsFreezeData>();
                    if (freezeData != null)
                        freezeData.Release(this);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTimeStopZone.RefreshPhysicsObjectFreezes failed: " + e);
            }
        }

        // Every poll, for every object inside: this zone holds it (also when another overlapping zone froze it first, so
        // it stays frozen until the last zone lets go), and pauses its visuals once freezeVisual allows. Hold and
        // FreezeVisual do nothing when already done.
        private void RegisterPhysicsObject(GameObject target, HashSet<GameObject> stillPresent, bool freezeVisual = true)
        {
            stillPresent.Add(target);

            TwitchPhysicsFreezeData freezeData = HoldPhysicsObject(target);

            if (freezeVisual)
            {
                freezeData.FreezeVisual();
                m_pendingAoeFreezeTimers.Remove(target);
            }
        }

        // Registers the object with this zone and holds it. A component may already exist here - a hazard like the
        // Smite lightning strike is held at spawn (HoldNewHazard), another zone may hold it, or an earlier freeze left
        // it - so it is reused rather than a second one added.
        private TwitchPhysicsFreezeData HoldPhysicsObject(GameObject target)
        {
            TwitchPhysicsFreezeData freezeData = target.GetComponent<TwitchPhysicsFreezeData>();
            if (freezeData == null)
                freezeData = target.AddComponent<TwitchPhysicsFreezeData>();

            m_registeredPhysicsObjects.Add(target);
            freezeData.Hold(this);
            return freezeData;
        }

        // Windmill/door pieces are checked first since they're placed structures with no moving
        // Rigidbody of their own - their marker has to land on the exact piece root that their
        // own LateUpdate/coroutine checks for.
        private GameObject ResolvePhysicsTarget(Collider collider)
        {
            TwitchWindmillPersistentData windmill = collider.GetComponentInParent<TwitchWindmillPersistentData>();
            if (windmill != null)
                return windmill.gameObject;

            TwitchDoorPersistentData door = collider.GetComponentInParent<TwitchDoorPersistentData>();
            if (door != null)
                return door.gameObject;

            Rigidbody rigidbody = collider.GetComponentInParent<Rigidbody>();
            if (rigidbody == null)
                return null;

            // The boat/tame the zone is anchored to (if any) is exempt from freezing - it's
            // always sitting at distance 0 from the zone center and would otherwise get frozen
            // like any other prop.
            if (m_attachTarget != null && rigidbody.gameObject == m_attachTarget.gameObject)
                return null;

            // Already frozen by us - keep recognizing it as present regardless of the kinematic
            // flag, since that flag is our own doing. Without this, freezing a rigidbody makes it
            // stop matching "!isKinematic" below, so the very next poll would see it as departed,
            // unfreeze it (undoing our own freeze), then immediately re-detect and re-freeze it -
            // a self-inflicted thrash that let gravity nudge it down a little every cycle.
            // Checks IsFrozen: the component stays after an unfreeze.
            TwitchPhysicsFreezeData freezeData = rigidbody.GetComponent<TwitchPhysicsFreezeData>();
            if (freezeData != null && freezeData.IsFrozen)
                return rigidbody.gameObject;

            // Otherwise, only a currently-moving (non-kinematic) rigidbody is a new freeze candidate.
            if (!rigidbody.isKinematic)
                return rigidbody.gameObject;

            return null;
        }

        public void OnTriggerEnter(Collider collider)
        {
            try
            {
                Character character = collider.GetComponentInParent<Character>();
                if (character != null)
                    HandleCharacterEnter(character);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTimeStopZone.OnTriggerEnter failed: " + e);
            }
        }

        public void OnTriggerExit(Collider collider)
        {
            try
            {
                Character character = collider.GetComponentInParent<Character>();
                if (character != null)
                    HandleCharacterExit(character);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTimeStopZone.OnTriggerExit failed: " + e);
            }
        }

        // True only on the one client that actually owns/controls this specific character - the
        // local player. Every other Player instance seen here (including other real players) is
        // just a networked puppet on this client, same as any creature.
        private bool IsLocalPlayer(Character character)
        {
            return character.IsPlayer()
                && Player.m_localPlayer != null
                && (character as Player)?.GetPlayerID() == Player.m_localPlayer.GetPlayerID();
        }

        private void HandleCharacterEnter(Character character)
        {
            if (IsLocalPlayer(character))
            {
                // Local-only input/physics freeze (see TimeStopHelper.FreezePlayer) - only
                // meaningful on the client that actually owns and simulates this player.
                if (!m_freezePlayer || m_localPlayerRegistered)
                    return;

                // The dead body stays the local player until the respawn: freezing it again would undo
                // ReleaseLocalPlayer.
                if (character.IsDead())
                    return;

                m_localPlayerRegistered = true;
                s_localPlayerFreezeCount++;

                if (s_localPlayerFreezeCount == 1)
                    TimeStopHelper.FreezePlayer();

                return;
            }

            // Covers both enemies and other (non-local) players. TwitchTimeStopZone itself is
            // networked, so every client independently detects this same character entering the
            // zone and independently freezes its own local copy via TwitchFreezeData - that's what
            // makes Animator.enabled (per-client Unity state, never synced by the ZDO position
            // update) actually take effect for everyone watching, not just whichever client
            // triggered the redeem. Without this, a frozen remote player stops moving (position IS
            // synced) but every other client keeps playing their idle/look animations forever.
            bool shouldFreeze = character.IsPlayer() ? m_freezePlayer : m_freezeEnemies;
            if (!shouldFreeze)
                return;

            // The tame the zone is anchored to (if any) is exempt from freezing - it's
            // always sitting at distance 0 from the zone center and would otherwise get
            // frozen like any other creature.
            if (m_attachTarget != null && character.gameObject == m_attachTarget.gameObject)
                return;

            ZNetView netView = character.GetComponent<ZNetView>();
            if (netView == null || !netView.IsValid() || m_netView == null || !m_netView.IsValid())
                return;

            ZDOID zdoid = netView.GetZDO().m_uid;
            if (!m_registeredCreatures.Add(zdoid))
                return;

            // Also a creature that is already frozen: one restored on load from its saved freeze (this zone takes it
            // over, so its leaving and this zone's end unfreeze it too), or one another overlapping zone froze. Each
            // zone holding it keeps it frozen until the last one lets go.
            TwitchFreezeData freeze = character.GetComponent<TwitchFreezeData>() ?? character.gameObject.AddComponent<TwitchFreezeData>();
            ZDO zdo = m_netView.GetZDO();
            freeze.Hold(this, zdo.m_uid, TwitchPersistentDestruction.ReadEndAtMs(zdo));
        }

        private void HandleCharacterExit(Character character)
        {
            if (IsLocalPlayer(character))
            {
                UnregisterLocalPlayer();
                return;
            }

            ZNetView netView = character.GetComponent<ZNetView>();
            if (netView == null || !netView.IsValid())
                return;

            ZDOID zdoid = netView.GetZDO().m_uid;
            if (!m_registeredCreatures.Remove(zdoid))
                return;

            character.GetComponent<TwitchFreezeData>()?.Release(this, leftZone: true);
        }

        public void OnDestroy()
        {
            try
            {
                if (m_registeredCreatures.Count > 0)
                {
                    // The zone ended, or only left this game's area (an unload looks the same here): the creature
                    // decides from its saved freeze (TwitchFreezeData.Release).
                    foreach (ZDOID zdoid in m_registeredCreatures)
                    {
                        GameObject go = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(zdoid) : null;

                        if (go != null)
                            go.GetComponent<TwitchFreezeData>()?.Release(this, leftZone: false);
                    }

                    m_registeredCreatures.Clear();
                }

                if (m_registeredPhysicsObjects.Count > 0)
                {
                    // Released, not unfrozen: another zone that still covers it keeps it frozen.
                    foreach (GameObject physicsObject in m_registeredPhysicsObjects)
                    {
                        if (physicsObject == null)
                            continue;

                        TwitchPhysicsFreezeData freezeData = physicsObject.GetComponent<TwitchPhysicsFreezeData>();
                        if (freezeData != null)
                            freezeData.Release(this);
                    }

                    m_registeredPhysicsObjects.Clear();
                }

                m_pendingAoeFreezeTimers.Clear();

                UnregisterLocalPlayer();

                s_activeZones.Remove(this);

                ShieldDomeHelper.BreakDome(this);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTimeStopZone.OnDestroy failed: " + e);
            }
        }

        /// <summary>
        /// The local player dies: every zone lets go of them. Destroying the body raises no OnTriggerExit, so otherwise
        /// the respawned player would stay frozen until the zones end. Respawning inside a zone freezes them again.
        /// </summary>
        public static void ReleaseLocalPlayer()
        {
            foreach (TwitchTimeStopZone zone in s_activeZones)
            {
                if (zone != null)
                    zone.UnregisterLocalPlayer();
            }
        }

        private void UnregisterLocalPlayer()
        {
            if (!m_localPlayerRegistered)
                return;

            m_localPlayerRegistered = false;

            if (s_localPlayerFreezeCount > 0)
                s_localPlayerFreezeCount--;

            if (s_localPlayerFreezeCount == 0)
                TimeStopHelper.UnfreezePlayer();
        }
    }
}
