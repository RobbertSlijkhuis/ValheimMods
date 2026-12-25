using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>The effect played when a timed redeem object runs out. Saved as a number: append, never renumber.</summary>
    internal enum DestructionEffect
    {
        None   = 0,
        Small  = 1,
        Medium = 2,
    }

    /// <summary>
    /// The timer of a redeem object (boat, trap, piece, falling object, weather zone, mist, time stop zone). The end time
    /// is kept in its ZDO in world time (ZNet.GetTimeSeconds, sent by the server to everyone), so every game shows the
    /// same countdown. Only the owner pauses, resumes and ends it; without an owner the game gives the object to a player
    /// in range. Sleeping skips world time to the morning (EnvMan.SkipToMorning), so a timer loses that time and can run
    /// out during the sleep; accepted on purpose, like the game's own world-time processes (a fermenter, for example).
    /// </summary>
    internal class TwitchPersistentDestruction : MonoBehaviour, IRedeemTimer
    {
        // World time in ms when it runs out, 0 when there is no timer (or while paused).
        private static readonly int s_endAtHash = "WBTI_Destruction_EndAt".GetStableHashCode();

        // Ms left while a time stop holds the object, 0 when not paused.
        private static readonly int s_pausedLeftHash = "WBTI_Destruction_PausedLeft".GetStableHashCode();

        private static readonly int s_effectHash = "WBTI_Destruction_Effect".GetStableHashCode();
        private static readonly int s_breakOnDestroyHash = "PersistentBreakOnDestroy_WBTI".GetStableHashCode();

        // MIGRATION(1.0.3): 1.0.2 timed objects.
        // Saved by the released 1.0.0 to 1.0.2: the duration, and the start as the spawner's PC clock text. Only read.
        private static readonly int s_oldDurationHash = "PersistentDuration_WBTI".GetStableHashCode();
        private static readonly int s_oldStartedHash = "PersistentStarted_WBTI".GetStableHashCode();

        private const float TickInterval = 0.25f;

        // After a time stop lets go, the owner waits this long before the countdown continues, so a time stop zone that
        // is still loading can freeze the object again first.
        private const float ResumeGrace = 2f;

        // Every game notes a boat this close to running out, so the streamer's game has it before the owner removes it.
        private const long ExpiringNoticeMs = 1000L;

        private ZNetView m_netView;
        private bool m_ticking;
        private bool m_registered;
        private bool m_notedExpiring;
        private float m_unfrozenSince = -1f;

        // MIGRATION(1.0.3): 1.0.2 timed objects.
        // An object from 1.0.2, not converted yet: its end time worked out from the old text on this game's clock.
        private bool m_isOld;
        private long m_oldEndAtMs;

        private static long NowMs => (long)(ZNet.instance.GetTimeSeconds() * 1000.0);

        /// <summary>The saved end time (world time in ms), 0 without one or while paused. A time stop zone never pauses.</summary>
        public static long ReadEndAtMs(ZDO zdo)
        {
            return zdo != null ? zdo.GetLong(s_endAtHash, 0L) : 0L;
        }

        public void Awake()
        {
            try
            {
                m_netView = gameObject.GetComponent<ZNetView>();

                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

                // MIGRATION(1.0.3): 1.0.2 timed objects. Once removed: no saved timer means return here.
                if (zdo.GetLong(s_endAtHash, 0L) == 0L && zdo.GetLong(s_pausedLeftHash, 0L) == 0L)
                {
                    string oldStarted = zdo.GetString(s_oldStartedHash, "");

                    // No timer (yet): SetStarted follows at spawn, or the object has none.
                    if (oldStarted == "")
                        return;

                    m_isOld = true;
                    m_oldEndAtMs = OldEndAtMs(oldStarted, zdo.GetInt(s_oldDurationHash, 60));
                }

                StartTicking();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchPersistentDestruction.Awake failed: " + e);
            }
        }

        public void OnDestroy()
        {
            try
            {
                RedeemTimerHelper.Unregister(this);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchPersistentDestruction.OnDestroy failed: " + e);
            }
        }

        /// <summary>
        /// At spawn, by the spawning client (the owner then). A second call (an object that is both a falling object and
        /// a piece, say) keeps the timer and only sets its effect, as before.
        /// </summary>
        public void SetStarted(int duration, DestructionEffect effect = DestructionEffect.None, bool breakOnDestroy = false)
        {
            if (m_netView == null || !m_netView.IsValid())
                return;

            ZDO zdo = m_netView.GetZDO();

            if (zdo.GetLong(s_endAtHash, 0L) != 0L || zdo.GetLong(s_pausedLeftHash, 0L) != 0L)
            {
                if (effect != DestructionEffect.None)
                    zdo.Set(s_effectHash, (int)effect);

                return;
            }

            zdo.Set(s_endAtHash, NowMs + duration * 1000L);
            zdo.Set(s_effectHash, (int)effect);
            zdo.Set(s_breakOnDestroyHash, breakOnDestroy);

            gameObject.GetComponent<TwitchBasePersistentData>()?.SetFlag(PersistentComponentFlags.Destruction, true);

            StartTicking();
        }

        // Seconds left, or -1 without a timer. Read by RedeemTimerLabel; the same on every game.
        public float RemainingSeconds
        {
            get
            {
                if (m_netView == null || !m_netView.IsValid())
                    return -1f;

                ZDO zdo = m_netView.GetZDO();
                long pausedLeft = zdo.GetLong(s_pausedLeftHash, 0L);

                if (pausedLeft > 0L)
                    return pausedLeft / 1000f;

                long endAt = EndAtMs(zdo);
                return endAt == 0L ? -1f : Mathf.Max(0f, (endAt - NowMs) / 1000f);
            }
        }

        public bool IsPaused => m_netView != null && m_netView.IsValid() && m_netView.GetZDO().GetLong(s_pausedLeftHash, 0L) > 0L;

        private void StartTicking()
        {
            if (!m_registered)
            {
                m_registered = true;
                RedeemTimerHelper.Register(this);
            }

            if (m_ticking)
                return;

            m_ticking = true;
            InvokeRepeating(nameof(Tick), UnityEngine.Random.value * TickInterval, TickInterval);
        }

        // The saved end time, or for an old object not converted yet the one worked out on this game.
        private long EndAtMs(ZDO zdo)
        {
            long endAt = zdo.GetLong(s_endAtHash, 0L);
            return endAt == 0L && m_isOld ? m_oldEndAtMs : endAt; // MIGRATION(1.0.3): 1.0.2 timed objects, the m_isOld part.
        }

        private void Tick()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();
                bool isOwner = m_netView.IsOwner();
                long pausedLeft = zdo.GetLong(s_pausedLeftHash, 0L);

                // MIGRATION(1.0.3): 1.0.2 timed objects.
                // An old object is converted by its owner; until then other games only show its countdown.
                if (m_isOld && pausedLeft == 0L && zdo.GetLong(s_endAtHash, 0L) == 0L)
                {
                    if (!isOwner)
                        return;

                    zdo.Set(s_endAtHash, Math.Max(1L, m_oldEndAtMs));
                }

                // Paused while inside any running time stop zone, also when the zone doesn't freeze the object itself (the
                // boat it is anchored to, weather, mist, traps, pieces). The owner checks the zones loaded in its own game.
                // A time stop zone never pauses its own timer.
                bool frozen = gameObject.GetComponent<TwitchTimeStopZone>() == null && TwitchTimeStopZone.IsInsideAnyZone(transform.position);

                if (pausedLeft > 0L)
                {
                    if (isOwner)
                        TryResume(zdo, pausedLeft, frozen);

                    return;
                }

                long left = zdo.GetLong(s_endAtHash, 0L) - NowMs;

                if (isOwner && frozen)
                {
                    zdo.Set(s_pausedLeftHash, Math.Max(1L, left));
                    m_unfrozenSince = -1f;
                    return;
                }

                // A redeem boat running out under the streamer: if they end up swimming, its redeemer is the cause.
                if (left <= ExpiringNoticeMs && !m_notedExpiring)
                {
                    m_notedExpiring = true;
                    DeathCreditHelper.NoteBoatExpiring(gameObject);
                }

                if (left <= 0L && isOwner)
                    Expire(zdo);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchPersistentDestruction.Tick failed: " + e);
            }
        }

        private void TryResume(ZDO zdo, long pausedLeft, bool frozen)
        {
            if (frozen)
            {
                m_unfrozenSince = -1f;
                return;
            }

            if (m_unfrozenSince < 0f)
                m_unfrozenSince = Time.time;

            if (Time.time - m_unfrozenSince < ResumeGrace)
                return;

            m_unfrozenSince = -1f;
            m_notedExpiring = false;
            zdo.Set(s_endAtHash, NowMs + pausedLeft);
            zdo.Set(s_pausedLeftHash, 0L);
        }

        // Owner only: the effect, then the object is broken (a piece set to break) or removed, for everyone.
        private void Expire(ZDO zdo)
        {
            CancelInvoke(nameof(Tick));
            m_ticking = false;

            WearNTear wearNTear = zdo.GetBool(s_breakOnDestroyHash, false) ? gameObject.GetComponent<WearNTear>() : null;

            if (wearNTear != null)
            {
                // A breaking piece shows its own break effect.
                wearNTear.Destroy();
                return;
            }

            GetEffect((DestructionEffect)zdo.GetInt(s_effectHash, 0))?.Create(transform.position, transform.rotation);
            ZNetViewHelper.Destroy(gameObject);
        }

        private static EffectList GetEffect(DestructionEffect effect)
        {
            switch (effect)
            {
                case DestructionEffect.Small:
                    return WizshBoneTwitchIntegration.Instance.effectLists.SpawnEffectSmall;
                case DestructionEffect.Medium:
                    return WizshBoneTwitchIntegration.Instance.effectLists.SpawnEffectMedium;
                default:
                    return null;
            }
        }

        // MIGRATION(1.0.3): 1.0.2 timed objects.
        // The old start is the spawner's PC clock: the time left is worked out on this game's clock, between 0 and the
        // full duration. Text this game can't read (another date format) gives the full duration.
        private static long OldEndAtMs(string oldStarted, int duration)
        {
            double left = duration;

            if (DateTime.TryParse(oldStarted, out DateTime started))
                left = Math.Max(0.0, Math.Min(duration, duration - DateTime.Now.Subtract(started).TotalSeconds));

            return NowMs + (long)(left * 1000.0);
        }
    }
}
