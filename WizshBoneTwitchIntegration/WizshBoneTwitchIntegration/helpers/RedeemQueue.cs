using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Exceptions;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Runs redeem effects that take a while one after the other, and completes or refunds each redeem. It knows nothing
    /// about the redeems themselves; get one from TwitchCustomRewards.GetQueue, where it lives as long as the game session.
    ///
    /// An effect is a coroutine that gets a <see cref="RedeemRun"/>:
    /// - it calls <see cref="RedeemRun.Started"/> once the viewer gets what they paid for, which completes the redeem;
    /// - it throws before that (<see cref="RedeemRun.Reject"/>) when it can't run, which refunds the redeem;
    /// - an error after that is only logged. An effect that ends without either counts as carried out.
    ///
    /// The queue steps the effect itself instead of waiting for it with StartCoroutine: Unity never resumes a coroutine that
    /// waits for one that threw, which would block the queue for the rest of the session. So an effect that waits for
    /// another coroutine must yield the IEnumerator itself, not StartCoroutine(...).
    /// </summary>
    internal class RedeemQueue
    {
        private class Entry
        {
            public Func<RedeemRun, IEnumerator> Effect;
            public RedeemRun Run;
        }

        private readonly MonoBehaviour m_host;
        private readonly string m_name;
        private readonly Action<CustomRewardEvent, RedeemData> m_onStarted;
        private readonly Action<Exception, CustomRewardEvent> m_onFailed;

        private readonly Queue<Entry> m_entries = new Queue<Entry>();
        private bool m_isRunning;

        /// <param name="host">Runs the queue's coroutine; the queue must not outlive it.</param>
        /// <param name="name">Only for the log.</param>
        /// <param name="onStarted">Completes the redeem.</param>
        /// <param name="onFailed">Refunds the redeem: its effect threw this before it started.</param>
        public RedeemQueue(MonoBehaviour host, string name, Action<CustomRewardEvent, RedeemData> onStarted, Action<Exception, CustomRewardEvent> onFailed)
        {
            m_host = host;
            m_name = name;
            m_onStarted = onStarted;
            m_onFailed = onFailed;
        }

        /// <summary>
        /// Without a <paramref name="customRewardEvent"/> there is nothing to complete or refund (another player's Flashbang):
        /// the effect just runs.
        /// </summary>
        public void Enqueue(Func<RedeemRun, IEnumerator> effect, CustomRewardEvent customRewardEvent = null, RedeemData redeem = null)
        {
            m_entries.Enqueue(new Entry { Effect = effect, Run = new RedeemRun(m_name, customRewardEvent, redeem, m_onStarted, m_onFailed) });

            if (!m_isRunning)
                m_host.StartCoroutine(Process());
        }

        // Nothing in here can throw: everything that isn't the queue's own runs in TryStep.
        private IEnumerator Process()
        {
            m_isRunning = true;

            while (m_entries.Count > 0)
            {
                Entry entry = m_entries.Dequeue();

                // Refunded by the streamer while it waited. Completed by hand is fine: the viewer still gets the effect.
                if (entry.Run.CustomRewardEvent != null && entry.Run.CustomRewardEvent.Status == CustomRewardRedemptionState.Canceled)
                    continue;

                // The effect, and on top of it the coroutines it waits for.
                Stack<IEnumerator> steps = new Stack<IEnumerator>();
                steps.Push(Begin(entry));

                while (TryStep(steps, entry.Run, out object wait))
                    yield return wait;
            }

            m_isRunning = false;
        }

        // Makes creating the effect the first step, so an error in that is caught like any other.
        private static IEnumerator Begin(Entry entry)
        {
            yield return entry.Effect(entry.Run);
        }

        // Runs the effect up to its next wait. False when it is done, or has failed.
        private bool TryStep(Stack<IEnumerator> steps, RedeemRun run, out object wait)
        {
            wait = null;

            try
            {
                while (steps.Count > 0)
                {
                    IEnumerator step = steps.Peek();

                    if (!step.MoveNext())
                    {
                        steps.Pop();
                        continue;
                    }

                    if (step.Current is IEnumerator nested)
                    {
                        steps.Push(nested);
                        continue;
                    }

                    wait = step.Current;
                    return true;
                }

                run.Started();
            }
            catch (Exception e)
            {
                DisposeAll(steps);
                run.Fail(e);
            }

            return false;
        }

        // The coroutines that were waiting for the one that threw never continue: this runs their finally blocks.
        private void DisposeAll(Stack<IEnumerator> steps)
        {
            while (steps.Count > 0)
            {
                try
                {
                    (steps.Pop() as IDisposable)?.Dispose();
                }
                catch (Exception e)
                {
                    Jotunn.Logger.LogError($"[WBTI] {m_name} queue: cleaning up after an error failed: {e}");
                }
            }
        }
    }

    /// <summary>One effect in a <see cref="RedeemQueue"/>, and how it tells the queue what became of its redeem.</summary>
    internal class RedeemRun
    {
        private readonly string m_queueName;
        private readonly RedeemData m_redeem;
        private readonly Action<CustomRewardEvent, RedeemData> m_onStarted;
        private readonly Action<Exception, CustomRewardEvent> m_onFailed;

        private bool m_hasStarted;

        /// <summary>Null when the effect doesn't come from a redeem of this player.</summary>
        public CustomRewardEvent CustomRewardEvent { get; }

        public RedeemRun(string queueName, CustomRewardEvent customRewardEvent, RedeemData redeem,
            Action<CustomRewardEvent, RedeemData> onStarted, Action<Exception, CustomRewardEvent> onFailed)
        {
            m_queueName = queueName;
            CustomRewardEvent = customRewardEvent;
            m_redeem = redeem;
            m_onStarted = onStarted;
            m_onFailed = onFailed;
        }

        /// <summary>The effect is really happening: completes the redeem. Never throws; only the first call counts.</summary>
        public void Started()
        {
            if (m_hasStarted)
                return;

            m_hasStarted = true;

            if (CustomRewardEvent == null)
                return;

            try
            {
                m_onStarted(CustomRewardEvent, m_redeem);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {m_queueName} queue: could not complete '{CustomRewardEvent.CustomRewardTitle}': {e}");
            }
        }

        /// <summary>
        /// For an effect that can't run: <c>throw run.Reject(...)</c>, before <see cref="Started"/>, refunds the redeem.
        /// </summary>
        /// <param name="rejectReason">For the viewer, see CustomRewardEvent.RejectReason.</param>
        /// <param name="message">For the log.</param>
        /// <param name="type">See <see cref="ExceptionType"/>; a warning by default.</param>
        public RedeemException Reject(string rejectReason, string message, string type = null)
        {
            if (CustomRewardEvent != null)
                CustomRewardEvent.RejectReason = rejectReason;

            return new RedeemException(message, type ?? ExceptionType.Warning);
        }

        /// <summary>The effect threw: refunds the redeem, unless it had started. Never throws.</summary>
        public void Fail(Exception exception)
        {
            if (CustomRewardEvent == null || m_hasStarted)
            {
                if (exception is RedeemException rejected && rejected.type == ExceptionType.Warning)
                    Jotunn.Logger.LogWarning($"[WBTI] {m_queueName} queue: effect skipped: {exception.Message}");
                else
                    Jotunn.Logger.LogError($"[WBTI] {m_queueName} queue: effect failed: {exception}");

                return;
            }

            try
            {
                m_onFailed(exception, CustomRewardEvent);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {m_queueName} queue: could not refund '{CustomRewardEvent.CustomRewardTitle}': {e}");
            }
        }
    }
}
