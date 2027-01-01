using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// A character frozen by a time stop zone. Every game freezes its own copy (the Animator, AI and particles are local
    /// Unity state), held by the zones on that game that cover it (Hold/Release).
    ///
    /// The freeze is also saved in the creature's ZDO (the record): the zone that froze it, that zone's end time and the
    /// pose. Only the owner writes or removes it. The owner runs the AI and moves the creature for everyone, so it must
    /// freeze the creature itself: the zone is a distant object, so the owner has it loaded too (FreezeSyncHelper). On load, Awake freezes the creature at once from the record, in its saved pose, so its AI never
    /// gets a moment to run. Its zone then takes it over (TwitchTimeStopZone.HandleCharacterEnter); until then the
    /// record decides, the same on every game: unfrozen once the zone's end time has passed, or once the owner removed
    /// the record (it asks the server whether the zone still exists and covers the creature).
    ///
    /// Players never get a record: their own game freezes them (TimeStopHelper.FreezePlayer); this only mirrors the
    /// look on the other games.
    /// </summary>
    internal class TwitchFreezeData : MonoBehaviour
    {
        private ZNetView m_netView;
        private MonsterAI m_monsterAI;
        private Animator m_animator;
        private Rigidbody m_rigidbody;
        private RigidbodyConstraints m_originalConstraints;
        private ParticleSystem[] m_particleSystems;
        private bool m_isPlayer;

        // The record. Started marks that there is one (a 1.0.x save holds only that, with the pose).
        private static readonly int s_startedHash    = "WBTI_Freeze_Started".GetStableHashCode();
        private static readonly int s_animHashHash   = "WBTI_Freeze_AnimHash".GetStableHashCode();
        private static readonly int s_animTimeHash   = "WBTI_Freeze_AnimTime".GetStableHashCode();
        private static readonly int s_zoneUserHash   = "WBTI_Freeze_ZoneUser".GetStableHashCode();
        private static readonly int s_zoneIdHash     = "WBTI_Freeze_ZoneId".GetStableHashCode();
        private static readonly int s_zoneEndAtHash  = "WBTI_Freeze_ZoneEndAt".GetStableHashCode();

        private const float PollInterval = 0.25f;
        private const float ZoneQueryInterval = 5f;

        // The zones on this game that keep it frozen. Empty while only the record holds it.
        private readonly HashSet<TwitchTimeStopZone> m_holdingZones = new HashSet<TwitchTimeStopZone>();

        private bool m_frozen;

        public bool IsFrozen => m_frozen;

        // The freeze this game knows of: its zone and that zone's end time (world time in ms, 0 when unknown).
        private ZDOID m_zoneId = ZDOID.None;
        private long m_zoneEndAt;

        // The pose: this game's own snapshot for a freeze made here, or the saved one after a restore.
        private bool m_hasPose;
        private int m_poseHash;
        private float m_poseTime;

        // Whether the record holds this freeze (this game wrote it, or it was restored from it).
        private bool m_recordWritten;

        private float m_nextZoneQuery;

        private static long NowMs => (long)(ZNet.instance.GetTimeSeconds() * 1000.0);

        public void Awake()
        {
            try
            {
                m_netView   = gameObject.GetComponent<ZNetView>();
                m_monsterAI = gameObject.GetComponent<MonsterAI>();
                m_animator  = gameObject.GetComponentInChildren<Animator>();
                m_rigidbody = gameObject.GetComponent<Rigidbody>();
                m_isPlayer  = gameObject.GetComponent<Character>()?.IsPlayer() ?? false;

                if (m_netView == null || !m_netView.IsValid())
                    return;

                InvokeRepeating(nameof(Poll), UnityEngine.Random.value * PollInterval, PollInterval);

                ZDO zdo = m_netView.GetZDO();

                // A freeze from before the record named its zone can't be matched to one: it isn't restored, and its
                // owner removes it (FreezeSyncHelper.ClearStaleRecord). Nor is one whose zone has run out meanwhile.
                if (!HasCurrentRecord(zdo))
                    return;

                m_zoneId    = ReadZone(zdo);
                m_zoneEndAt = zdo.GetLong(s_zoneEndAtHash, 0L);

                if (m_zoneEndAt != 0L && NowMs >= m_zoneEndAt)
                    return;

                m_poseHash = zdo.GetInt(s_animHashHash, 0);
                m_poseTime = zdo.GetFloat(s_animTimeHash, 0f);
                m_hasPose = true;
                m_recordWritten = true;
                m_frozen = true;

                StartCoroutine(RestoreAnimAndFreeze());
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchFreezeData.Awake failed: " + e);
            }
        }

        // Added for a record that isn't restored (see Awake), or for the Freeze flag without a record: not needed. A zone
        // that adds this calls Hold in the same frame, before Start.
        public void Start()
        {
            if (!m_frozen)
                Destroy(this);
        }

        /// <summary>
        /// A zone on this game covers the character. A new freeze takes the pose now; a creature already frozen (restored
        /// on load, or frozen by another zone) keeps its pose, and the zone takes it over.
        /// </summary>
        public void Hold(TwitchTimeStopZone zone, ZDOID zoneId, long zoneEndAt)
        {
            try
            {
                bool heldBefore = m_holdingZones.Count > 0;
                m_holdingZones.Add(zone);

                if (m_frozen)
                {
                    // Already held by another zone here: that freeze goes on.
                    if (heldBefore)
                        return;

                    // Restored on load, and this is its own zone: the same freeze goes on, with the saved pose.
                    if (zoneId == m_zoneId)
                        return;

                    // Restored from another zone's freeze, or its zone left this game: now this zone's freeze, in the pose
                    // it is in. The owner saves it.
                    m_zoneId = zoneId;
                    m_zoneEndAt = zoneEndAt;
                    m_recordWritten = false;
                    return;
                }

                if (m_animator != null)
                {
                    AnimatorStateInfo info = m_animator.GetCurrentAnimatorStateInfo(0);
                    m_poseHash = info.fullPathHash;
                    m_poseTime = info.normalizedTime;
                    m_hasPose = true;
                }

                m_zoneId = zoneId;
                m_zoneEndAt = zoneEndAt;
                m_recordWritten = false;
                m_frozen = true;

                ApplyFreeze();
                Poll();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchFreezeData.Hold failed: " + e);
            }
        }

        /// <summary>
        /// A zone on this game no longer covers the character: it left the zone (unfrozen), or the zone ended or only left
        /// this game's area, which look the same here. Then the record decides (Poll), the same on every game.
        /// </summary>
        public void Release(TwitchTimeStopZone zone, bool leftZone)
        {
            try
            {
                if (!m_holdingZones.Remove(zone) || m_holdingZones.Count > 0)
                    return;

                // Nothing saved to go on: a player, or a freeze whose owner hasn't saved it (yet).
                bool hasRecord = m_netView != null && m_netView.IsValid() && HasCurrentRecord(m_netView.GetZDO());

                if (leftZone || m_isPlayer || !hasRecord)
                {
                    Unfreeze();
                    return;
                }

                m_nextZoneQuery = 0f;
                Poll();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchFreezeData.Release failed: " + e);
            }
        }

        // Wait one frame so ZSyncAnimation finishes its initial restore, then re-apply our saved
        // animation snapshot and freeze on top of it.
        private IEnumerator RestoreAnimAndFreeze()
        {
            yield return null;

            try
            {
                if (!m_frozen)
                    yield break;

                if (m_animator != null && m_poseHash != 0)
                    m_animator.Play(m_poseHash, 0, m_poseTime);

                ApplyFreeze();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchFreezeData.RestoreAnimAndFreeze failed: " + e);
            }
        }

        private void ApplyFreeze()
        {
            if (m_monsterAI != null)
                m_monsterAI.enabled = false;

            if (m_rigidbody != null)
            {
                m_originalConstraints       = m_rigidbody.constraints;
                m_rigidbody.velocity        = Vector3.zero;
                m_rigidbody.angularVelocity = Vector3.zero;
                m_rigidbody.constraints     = RigidbodyConstraints.FreezeAll;
            }

            // Disabling the Animator (rather than just zeroing speed) is required: with speed = 0
            // the state machine still evaluates zero-duration transitions on Update(), snapping
            // creatures/player to their Idle state pose instead of holding the current frame.
            if (m_animator != null)
                m_animator.enabled = false;

            // Pauses any ongoing particle effects on the creature itself (status effects, weapon
            // trails, auras) so a frozen enemy looks fully frozen, not just AI/physics-wise.
            m_particleSystems = gameObject.GetComponentsInChildren<ParticleSystem>(true);

            foreach (ParticleSystem particles in m_particleSystems)
                particles.Pause(false);
        }

        private void Poll()
        {
            try
            {
                if (!m_frozen || m_isPlayer || m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();
                bool isOwner = m_netView.IsOwner();

                if (m_holdingZones.Count > 0)
                {
                    // Frozen by a zone here: the owner saves the freeze (also a game that becomes the owner later).
                    if (isOwner && !m_recordWritten)
                        WriteRecord(zdo);

                    return;
                }

                // Held by the record only. Removed by the owner: the freeze is over.
                if (!HasCurrentRecord(zdo))
                {
                    Unfreeze();
                    return;
                }

                // Another game's zone froze it again meanwhile: that freeze goes on.
                ZDOID zone = ReadZone(zdo);

                if (zone != m_zoneId)
                {
                    m_zoneId = zone;
                    m_zoneEndAt = zdo.GetLong(s_zoneEndAtHash, 0L);
                }

                // Its zone has run out: the same moment on every game.
                if (m_zoneEndAt != 0L && NowMs >= m_zoneEndAt)
                {
                    Unfreeze();
                    return;
                }

                // Gone early (removed), moved away, or only not here yet: the server can tell.
                if (isOwner && Time.time >= m_nextZoneQuery)
                {
                    m_nextZoneQuery = Time.time + ZoneQueryInterval;
                    FreezeSyncHelper.AskZone(zdo.m_uid, m_zoneId);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchFreezeData.Poll failed: " + e);
            }
        }

        /// <summary>The server's answer to AskZone. Only the owner acts: it removes the record, and every game follows.</summary>
        public void OnZoneAnswer(ZDOID zone, bool covers)
        {
            if (covers || !m_frozen || m_holdingZones.Count > 0 || zone != m_zoneId)
                return;

            if (m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                return;

            Unfreeze();
        }

        public void Unfreeze()
        {
            try
            {
                if (m_frozen)
                {
                    if (m_monsterAI != null)
                        m_monsterAI.enabled = true;

                    if (m_rigidbody != null)
                        m_rigidbody.constraints = m_originalConstraints;

                    if (m_animator != null)
                        m_animator.enabled = true;

                    if (m_particleSystems != null)
                    {
                        foreach (ParticleSystem particles in m_particleSystems)
                        {
                            if (particles != null)
                                particles.Play(false);
                        }
                    }
                }

                m_frozen = false;
                m_holdingZones.Clear();

                // Only the owner removes the record. Another owner's game removes it itself when it unfreezes, or
                // before its AI acts next (FreezeSyncHelper.ClearStaleRecord).
                if (m_netView != null && m_netView.IsValid() && m_netView.IsOwner() && !m_isPlayer)
                    ClearRecord(m_netView.GetZDO());

                Destroy(this);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchFreezeData.Unfreeze failed: " + e);
            }
        }

        // Owner only.
        private void WriteRecord(ZDO zdo)
        {
            zdo.Set(s_zoneUserHash, m_zoneId.UserID);
            zdo.Set(s_zoneIdHash, (int)m_zoneId.ID);
            zdo.Set(s_zoneEndAtHash, m_zoneEndAt);

            if (m_hasPose)
            {
                zdo.Set(s_animHashHash, m_poseHash);
                zdo.Set(s_animTimeHash, m_poseTime);
            }

            zdo.Set(s_startedHash, DateTime.Now.ToString());
            TwitchBasePersistentData.SetFlag(zdo, PersistentComponentFlags.Freeze, true);
            m_recordWritten = true;
        }

        /// <summary>Whether the ZDO holds a record (also one from 1.0.x, which names no zone).</summary>
        public static bool HasRecord(ZDO zdo)
        {
            return zdo.GetString(s_startedHash, "") != "";
        }

        // A record that names its zone.
        private static bool HasCurrentRecord(ZDO zdo)
        {
            return HasRecord(zdo) && ReadZone(zdo) != ZDOID.None;
        }

        private static ZDOID ReadZone(ZDO zdo)
        {
            return new ZDOID(zdo.GetLong(s_zoneUserHash, 0L), (uint)zdo.GetInt(s_zoneIdHash, 0));
        }

        /// <summary>Removes the record and the Freeze flag. Owner only.</summary>
        public static void ClearRecord(ZDO zdo)
        {
            if (zdo == null || !zdo.IsOwner())
                return;

            zdo.Set(s_startedHash,   "");
            zdo.Set(s_animHashHash,  0);
            zdo.Set(s_animTimeHash,  0f);
            zdo.Set(s_zoneUserHash,  0L);
            zdo.Set(s_zoneIdHash,    0);
            zdo.Set(s_zoneEndAtHash, 0L);

            TwitchBasePersistentData.SetFlag(zdo, PersistentComponentFlags.Freeze, false);
        }
    }
}
