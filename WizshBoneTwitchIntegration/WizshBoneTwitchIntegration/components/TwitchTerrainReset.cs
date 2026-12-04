using System;
using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    internal class TwitchTerrainReset : MonoBehaviour, IRedeemTimer
    {
        private const float DebugOutlineHeight = 6f;

        // Every loaded terrain-edit marker on this client, so WBTIRemoveTerrainEdit can find them (the
        // marker has no collider to overlap-query). Includes permanent edits (duration <= 0), which
        // never run a countdown but still need a marker to know what to undo.
        public static readonly HashSet<TwitchTerrainReset> Instances = new HashSet<TwitchTerrainReset>();

        private ZNetView m_netView;

        private const float CheckInterval = 0.25f;

        // Whether this edit has a countdown. Read by RedeemTimerLabel through RemainingSeconds.
        private bool m_counting;

        // An edit from 1.0.2, not converted yet: its reset time worked out from the old text on this game's clock.
        private bool m_isOld;
        private long m_oldResetAtMs;

        private static long NowMs => (long)(ZNet.instance.GetTimeSeconds() * 1000.0);

        public float RemainingSeconds => m_counting ? Mathf.Max(0f, (ResetAtMs() - NowMs) / 1000f) : -1f;

        public bool IsPaused => false;

        // World time in ms when the edit is reset, so every game counts down the same.
        private const string KeyResetAt = "WBTI_TerrainReset_EndAt";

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

                Instances.Add(this);

                ZDO zdo = m_netView.GetZDO();

                // Not set up yet: Initialize follows at spawn.
                if (!zdo.GetFloat(KeyRadius, out float radius))
                    return;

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

        public void Initialize(Vector3 targetPos, float radius, float duration)
        {
            ZDO zdo = m_netView.GetZDO();

            zdo.Set(KeyDuration, duration);
            zdo.Set(KeyPosX,     targetPos.x);
            zdo.Set(KeyPosY,     targetPos.y);
            zdo.Set(KeyPosZ,     targetPos.z);
            zdo.Set(KeyRadius,   radius);

            if (duration > 0f)
            {
                zdo.Set(KeyResetAt, NowMs + (long)(duration * 1000.0));
                StartCountdown(radius);
            }
            else
                RegisterDebugOutline(radius);
        }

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
            return resetAt == 0L && m_isOld ? m_oldResetAtMs : resetAt;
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

            InvokeRepeating(nameof(CheckReset), UnityEngine.Random.value * CheckInterval, CheckInterval);
        }

        // The owner resets the terrain when the time comes; every game shows the countdown. An old edit is converted by
        // its owner first.
        private void CheckReset()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

                if (zdo.GetLong(KeyResetAt, 0L) == 0L)
                {
                    if (!m_isOld || !m_netView.IsOwner())
                        return;

                    zdo.Set(KeyResetAt, Math.Max(1L, m_oldResetAtMs));
                }

                if (NowMs < zdo.GetLong(KeyResetAt, 0L))
                    return;

                // Only the owner resets and removes the marker. Other games get the terrain change through TerrainComp's
                // own sync (CheckLoad reloads, redraws and resets the grass) and the removal through the ZDO's destroy.
                // A non-owner removing it would only remove its own copy, which the game then creates again.
                if (!m_netView.IsOwner())
                    return;

                CancelInvoke(nameof(CheckReset));
                ApplyResetAndDestroy();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTerrainReset.CheckReset failed: " + e);
            }
        }

        public void OnDestroy()
        {
            Instances.Remove(this);
            ColliderBoundsHelper.Unregister(gameObject);
            RedeemTimerHelper.Unregister(this);
        }

        // Undoes the edit immediately and removes the marker, from any client (claims ownership of
        // the marker first so the destroy propagates). Used by WBTIRemoveTerrainEdit.
        public void RemoveNow()
        {
            ApplyReset();
            ZNetViewHelper.Destroy(gameObject);
        }

        private void ApplyResetAndDestroy()
        {
            ApplyReset();
            m_netView.Destroy();
        }

        private void ApplyReset()
        {
            try
            {
                ZDO zdo = m_netView.GetZDO();

                Vector3 pos = new Vector3(
                    zdo.GetFloat(KeyPosX,   transform.position.x),
                    zdo.GetFloat(KeyPosY,   transform.position.y),
                    zdo.GetFloat(KeyPosZ,   transform.position.z)
                );
                float radius = zdo.GetFloat(KeyRadius, 8f);

                TerrainComp terrainComp = TerrainComp.FindTerrainCompiler(pos);
                if (terrainComp == null)
                {
                    Jotunn.Logger.LogWarning("TwitchTerrainReset: No TerrainComp found when resetting terrain.");
                    return;
                }

                // Undoing a raised edit can drop the streamer: a fall right after this credits the redeemer.
                DeathCreditHelper.NoteTerrainReset(gameObject);

                TerrainEditHelper.ResetTerrainToSeed(pos, radius);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTerrainReset.ApplyReset failed: " + e);
            }
        }
    }
}