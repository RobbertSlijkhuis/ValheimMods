using System;
using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// The marker of a terrain edit. It carries the edit itself, and is the single source of truth for it: only the
    /// owner of a piece of terrain can save it (TerrainComp.Save), so every game applies, and later resets, the parts
    /// it owns itself (TerrainEditHelper.ApplyOwnedParts / ResetOwnedParts). No message to the owner can get lost:
    /// an owner that comes later (or gets the terrain later) still finds the marker.
    /// </summary>
    internal class TwitchTerrainReset : MonoBehaviour, IRedeemTimer
    {
        private const float DebugOutlineHeight = 6f;

        private ZNetView m_netView;

        private const float CheckInterval = 0.25f;

        // WBTIRemoveTerrainEdit from a game that doesn't own the marker asks the owner to end it now.
        private const string ResetNowRpc = "WBTI_TerrainEdit_ResetNow";

        private bool m_polling;

        // The area, kept for OnDestroy: the ZDO is gone by then. Radius 0: not set up.
        private Vector3 m_center;
        private float m_radius;
        private bool m_notedReset;

        // Whether this edit has a countdown. Read by RedeemTimerLabel through RemainingSeconds.
        private bool m_counting;

        // The edit, read once from the ZDO. Null for an edit from before the marker carried it: that one was already
        // applied the old way, only its reset is left.
        private TerrainOp.Settings m_editSettings;
        private List<Vector3> m_editStamps;

        // MIGRATION(1.0.3): 1.0.2 terrain edits.
        // An edit from 1.0.2, not converted yet: its reset time worked out from the old text on this game's clock.
        private bool m_isOld;
        private long m_oldResetAtMs;

        private static long NowMs => (long)(ZNet.instance.GetTimeSeconds() * 1000.0);

        public float RemainingSeconds => m_counting ? Mathf.Max(0f, (ResetAtMs() - NowMs) / 1000f) : -1f;

        public bool IsPaused => false;

        // World time in ms when the edit is reset, so every game counts down the same. 0: no reset planned.
        private const string KeyResetAt = "WBTI_TerrainReset_EndAt";

        // The edit itself (TerrainEditHelper's own format: settings and stamps).
        private static readonly int s_editDataHash = "WBTI_TerrainEdit_Data".GetStableHashCode();

        // MIGRATION(1.0.3): 1.0.2 terrain edits.
        // Saved by 1.0.2 (and the builds before this one) as the spawner's PC clock text. Only read, to convert those edits.
        private const string KeyStarted  = "TerrainReset_Started_WBTI";

        private const string KeyDuration = "TerrainReset_Duration_WBTI";
        private const string KeyPosX     = "TerrainReset_PosX_WBTI";
        private const string KeyPosY     = "TerrainReset_PosY_WBTI";
        private const string KeyPosZ     = "TerrainReset_PosZ_WBTI";
        private const string KeyRadius   = "TerrainReset_Radius_WBTI";

        public void Awake()
        {
            try
            {
                m_netView = gameObject.GetComponent<ZNetView>();

                if (m_netView == null || !m_netView.IsValid())
                    return;

                m_netView.Register(ResetNowRpc, RPC_ResetNow);

                ZDO zdo = m_netView.GetZDO();

                // Not set up yet: Initialize follows at spawn.
                if (!zdo.GetFloat(KeyRadius, out float radius))
                    return;

                LoadArea(zdo);
                LoadEdit(zdo);
                StartPolling();

                if (zdo.GetLong(KeyResetAt, 0L) != 0L)
                {
                    StartCountdown(radius);
                    return;
                }

                float duration = zdo.GetFloat(KeyDuration, 0f);

                // Permanent edit: nothing to count down, the marker just waits for WBTIRemoveTerrainEdit.
                if (duration <= 0f)
                {
                    RegisterDebugOutline(radius);
                    return;
                }

                // MIGRATION(1.0.3): 1.0.2 terrain edits, from here to the end of the try block.
                string started = zdo.GetString(KeyStarted, "");

                if (started == "")
                    return;

                m_isOld = true;
                m_oldResetAtMs = OldResetAtMs(started, duration);
                StartCountdown(radius);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTerrainReset.Awake failed: " + e);
            }
        }

        /// <summary>
        /// At spawn, by the spawning client (the marker's owner then). Applies the parts of the edit this game owns
        /// right away, so for the usual case (the streamer's game owns the terrain) nothing changes.
        /// </summary>
        public void Initialize(Vector3 targetPos, float radius, float duration, byte[] editData)
        {
            ZDO zdo = m_netView.GetZDO();

            zdo.Set(KeyDuration, duration);
            zdo.Set(KeyPosX,     targetPos.x);
            zdo.Set(KeyPosY,     targetPos.y);
            zdo.Set(KeyPosZ,     targetPos.z);
            zdo.Set(KeyRadius,   radius);
            zdo.Set(s_editDataHash, editData);

            if (duration > 0f)
            {
                zdo.Set(KeyResetAt, NowMs + (long)(duration * 1000.0));
                StartCountdown(radius);
            }
            else
                RegisterDebugOutline(radius);

            LoadArea(zdo);
            LoadEdit(zdo);
            StartPolling();

            // Only here, at the redeem, may a TerrainComp be created where there is none (as before). Creating one
            // later, from a poll, could make a second one for a spot whose existing TerrainComp hasn't reached this
            // game yet.
            if (m_editSettings != null)
                TerrainEditHelper.ApplyOwnedParts(zdo.m_uid, m_editSettings, m_editStamps, mayCreate: true);
        }

        private void LoadArea(ZDO zdo)
        {
            m_center = new Vector3(
                zdo.GetFloat(KeyPosX, transform.position.x),
                zdo.GetFloat(KeyPosY, transform.position.y),
                zdo.GetFloat(KeyPosZ, transform.position.z)
            );
            m_radius = zdo.GetFloat(KeyRadius, 8f);
        }

        private void LoadEdit(ZDO zdo)
        {
            if (TerrainEditHelper.TryDeserializeEdit(zdo.GetByteArray(s_editDataHash), out TerrainOp.Settings settings, out List<Vector3> stamps))
            {
                m_editSettings = settings;
                m_editStamps = stamps;
            }
        }

        // MIGRATION(1.0.3): 1.0.0 to 1.0.2 terrain edits.
        // A marker from 1.0.0 or 1.0.1 has no redeem marker (IsRedeemSpawn): it was spawned without
        // ZNetViewHelper.Instantiate, and converting it doesn't add one. Every marker up to 1.0.2 has the old start
        // text, which converting doesn't clear, so WBTIRemoveTerrainEdit still finds those by it.
        public static bool IsOldMarker(ZDO zdo)
        {
            return zdo != null && zdo.GetString(KeyStarted, "") != "";
        }

        // MIGRATION(1.0.3): 1.0.2 terrain edits.
        // The old start is the spawner's PC clock: the time left is worked out on this game's clock, between 0 and the
        // full duration. Text this game can't read (another date format) gives the full duration.
        private static long OldResetAtMs(string started, float duration)
        {
            double left = duration;

            if (DateTime.TryParse(started, out DateTime startTime))
                left = Math.Max(0.0, Math.Min(duration, duration - DateTime.Now.Subtract(startTime).TotalSeconds));

            return NowMs + (long)(left * 1000.0);
        }

        // The saved reset time, or for an old edit not converted yet the one worked out on this game.
        private long ResetAtMs()
        {
            long resetAt = m_netView != null && m_netView.IsValid() ? m_netView.GetZDO().GetLong(KeyResetAt, 0L) : 0L;
            return resetAt == 0L && m_isOld ? m_oldResetAtMs : resetAt; // MIGRATION(1.0.3): 1.0.2 terrain edits, the m_isOld part.
        }

        // Debug-mode visuals (client-local): the area that will be reset. The marker has no
        // collider, so the area is drawn as a cylinder standing on its position.
        private void RegisterDebugOutline(float radius)
        {
            ColliderBoundsHelper.RegisterCylinder(gameObject, ColliderBoundsHelper.TerrainEditColor, radius, DebugOutlineHeight);
        }

        private void StartCountdown(float radius)
        {
            m_counting = true;

            // ...and, for timed edits, the time left.
            RegisterDebugOutline(radius);
            RedeemTimerHelper.Register(this);
        }

        // Every marker polls, also a permanent one: an owner of a piece of terrain can come along at any time.
        private void StartPolling()
        {
            if (m_polling)
                return;

            m_polling = true;
            InvokeRepeating(nameof(Poll), UnityEngine.Random.value * CheckInterval, CheckInterval);
        }

        // Every game: before the reset time, applies the edit to the terrain it owns; after it, resets that terrain.
        // The marker's owner removes the marker once every part is reset. An old edit is converted by its owner first.
        private void Poll()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();
                bool isOwner = m_netView.IsOwner();

                // MIGRATION(1.0.3): 1.0.2 terrain edits.
                // An old edit is converted by its owner; until then other games only show its countdown, worked out on
                // their own PC clock, and don't reset by it. An old edit has no edit to apply.
                if (m_isOld && zdo.GetLong(KeyResetAt, 0L) == 0L)
                {
                    if (!isOwner)
                        return;

                    zdo.Set(KeyResetAt, Math.Max(1L, m_oldResetAtMs));
                }

                long resetAt = ResetAtMs();
                bool expired = resetAt != 0L && NowMs >= resetAt;

                if (!expired)
                {
                    if (m_editSettings != null)
                        TerrainEditHelper.ApplyOwnedParts(zdo.m_uid, m_editSettings, m_editStamps, mayCreate: false);

                    return;
                }

                // Undoing a raised edit can drop the streamer: a fall right after this credits the redeemer. Noted on
                // every game by itself, whoever owns the terrain.
                if (!m_notedReset)
                {
                    m_notedReset = true;
                    DeathCreditHelper.NoteTerrainReset(gameObject, m_center, m_radius);
                }

                TerrainEditHelper.ResetOwnedParts(zdo.m_uid, m_center, m_radius);

                // Only the owner removes the marker; other games get the removal through the ZDO's destroy. A
                // non-owner removing it would only remove its own copy, which the game then creates again.
                if (!isOwner || !TerrainEditHelper.IsResetDone(zdo.m_uid, m_center, m_radius))
                    return;

                CancelInvoke(nameof(Poll));
                m_polling = false;
                m_netView.Destroy();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTerrainReset.Poll failed: " + e);
            }
        }

        public void OnDestroy()
        {
            ColliderBoundsHelper.Unregister(gameObject);
            RedeemTimerHelper.Unregister(this);

            try
            {
                // Its owner only removes the marker once the terrain is reset, and otherwise it only unloads far away
                // from the player. So this is a reset, also when the removal arrives before this game's own clock got
                // there. Noted again when it did: the terrain another game reset can arrive a little later.
                if (m_radius > 0f)
                    DeathCreditHelper.NoteTerrainReset(gameObject, m_center, m_radius);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchTerrainReset.OnDestroy failed: " + e);
            }
        }

        /// <summary>
        /// Undoes the edit now, from any client. Used by WBTIRemoveTerrainEdit. The reset time is set to now (by the
        /// owner, asked by RPC when that's another game); the terrain is then reset and the marker removed as for a
        /// timed edit running out. Asked once: no game resets before the ZDO shows the new time, so a request lost to
        /// an owner that has just left changes nothing anywhere, and the command can be run again.
        /// </summary>
        public void RemoveNow()
        {
            if (m_netView == null || !m_netView.IsValid())
                return;

            if (m_netView.IsOwner())
            {
                SetResetNow();
                return;
            }

            m_netView.InvokeRPC(ResetNowRpc);
            StartPolling();
        }

        // Without an owner the request goes to everyone, hence the owner check.
        private void RPC_ResetNow(long sender)
        {
            try
            {
                if (m_netView.IsValid() && m_netView.IsOwner())
                    SetResetNow();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTerrainReset.RPC_ResetNow failed: " + e);
            }
        }

        private void SetResetNow()
        {
            ZDO zdo = m_netView.GetZDO();
            long now = Math.Max(1L, NowMs);
            long resetAt = zdo.GetLong(KeyResetAt, 0L);

            if (resetAt == 0L || resetAt > now)
                zdo.Set(KeyResetAt, now);
        }
    }
}
