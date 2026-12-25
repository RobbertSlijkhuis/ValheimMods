using System.Runtime.CompilerServices;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Pauses vanilla destroy timers (TimedDestruction, Ragdoll) while a time stop freezes their object, and continues
    /// them with the time they had left, like TwitchPersistentDestruction does for a redeem's own timer.
    ///
    /// Both schedule their destroy with InvokeRepeating("DestroyNow", timeout, 1f), and Unity can't tell how much time
    /// an Invoke has left, so the due time is recorded when the timer starts (Harmony postfixes in TimeStopPatchesWBTI).
    /// Each game pauses its own copy with its own clock; on a networked object only the owner's DestroyNow acts.
    /// </summary>
    internal static class FrozenTimerHelper
    {
        private const string DestroyMethod = "DestroyNow";

        // DestroyNow repeats every second after its first call (InvokeRepeating), as vanilla does.
        private const float RepeatInterval = 1f;

        private class TimerState
        {
            public float DueAt;
            public float PausedLeft;
            public bool Paused;
        }

        // Weak keys: a destroyed timer's entry goes with it.
        private static readonly ConditionalWeakTable<MonoBehaviour, TimerState> s_timers = new ConditionalWeakTable<MonoBehaviour, TimerState>();

        /// <summary>A TimedDestruction or Ragdoll started its destroy timer. Paused at once if its object is already frozen.</summary>
        public static void OnTimerStarted(MonoBehaviour timer, float timeout)
        {
            if (timer == null)
                return;

            TimerState state = s_timers.GetOrCreateValue(timer);
            state.DueAt = Time.time + timeout;
            state.PausedLeft = 0f;
            state.Paused = false;

            // Cheap check first: this runs for every TimedDestruction in the game (sound effects included). Only whether
            // a zone runs, not the timer's position: zones hold an object by its root's position, so a timer on a child
            // can lie outside the zone while its object is frozen.
            if (!TwitchTimeStopZone.AnyRunning)
                return;

            if (IsFrozen(timer))
                Pause(timer);
        }

        /// <summary>Pauses the running timers on a frozen object: TimedDestructions under it, and the Ragdoll it is part of.</summary>
        public static void PauseUnder(GameObject root)
        {
            foreach (TimedDestruction timedDestruction in root.GetComponentsInChildren<TimedDestruction>(true))
                Pause(timedDestruction);

            Ragdoll ragdoll = root.GetComponentInParent<Ragdoll>();
            if (ragdoll != null)
                Pause(ragdoll);
        }

        /// <summary>
        /// Continues the paused timers on an object being unfrozen (its IsFrozen is already false). A timer under an
        /// object that is still frozen itself (another freeze component inside, or above) stays paused, and a ragdoll's
        /// timer only continues once no other part of it is still frozen.
        /// </summary>
        public static void ResumeUnder(GameObject root, TwitchPhysicsFreezeData releasing)
        {
            foreach (TimedDestruction timedDestruction in root.GetComponentsInChildren<TimedDestruction>(true))
            {
                if (!TwitchPhysicsFreezeData.IsFrozenObject(timedDestruction))
                    Resume(timedDestruction);
            }

            Ragdoll ragdoll = root.GetComponentInParent<Ragdoll>();
            if (ragdoll != null && !HasOtherFrozenPart(ragdoll, releasing))
                Resume(ragdoll);
        }

        private static void Pause(MonoBehaviour timer)
        {
            if (timer == null || !s_timers.TryGetValue(timer, out TimerState state) || state.Paused)
                return;

            // Never started (a TimedDestruction only some event triggers): nothing to pause, and nothing to start later.
            if (!timer.IsInvoking(DestroyMethod))
                return;

            timer.CancelInvoke(DestroyMethod);
            state.PausedLeft = Mathf.Max(0f, state.DueAt - Time.time);
            state.Paused = true;
        }

        private static void Resume(MonoBehaviour timer)
        {
            if (timer == null || !s_timers.TryGetValue(timer, out TimerState state) || !state.Paused)
                return;

            timer.InvokeRepeating(DestroyMethod, state.PausedLeft, RepeatInterval);
            state.DueAt = Time.time + state.PausedLeft;
            state.PausedLeft = 0f;
            state.Paused = false;
        }

        private static bool IsFrozen(MonoBehaviour timer)
        {
            if (timer is Ragdoll)
                return HasOtherFrozenPart(timer, null);

            return TwitchPhysicsFreezeData.IsFrozenObject(timer);
        }

        // Whether any part of the ragdoll (its root or a bone) other than "except" is frozen.
        private static bool HasOtherFrozenPart(MonoBehaviour ragdoll, TwitchPhysicsFreezeData except)
        {
            foreach (TwitchPhysicsFreezeData freezeData in ragdoll.GetComponentsInChildren<TwitchPhysicsFreezeData>(true))
            {
                if (freezeData != except && freezeData.IsFrozen)
                    return true;
            }

            return false;
        }
    }
}
