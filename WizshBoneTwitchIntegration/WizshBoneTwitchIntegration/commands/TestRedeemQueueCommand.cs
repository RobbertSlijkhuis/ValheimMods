using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Jotunn.Entities;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.TwitchApi.Models;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// Automated self-test of the redeem queue (helpers/RedeemQueue.cs) with made-up effects on queues of its own: it runs
    /// no real redeem and sends nothing to Twitch. Takes a few frames, so the summary follows a moment later. Safe to run
    /// repeatedly.
    /// </summary>
    internal class TestRedeemQueueCommand : ConsoleCommand
    {
        public override string Name => "WBTITestRedeemQueue";
        public override string Help => "Runs an automated self-test of the redeem queue with made-up effects. The errors named 'Self-test queue' in the log are part of the test; only [FAIL] lines are problems.";

        private const float TimeoutSeconds = 5f;

        // What happened, in order: the reports of the queue and the marks of the effects themselves.
        private readonly List<string> m_log = new List<string>();
        private bool m_isRunning;

        public override void Run(string[] args)
        {
            if (m_isRunning)
            {
                Jotunn.Logger.LogWarning("[WBTI] The redeem queue self-test is already running.");
                return;
            }

            m_isRunning = true;
            WizshBoneTwitchIntegration.Instance.StartCoroutine(RunScenarios());
        }

        private IEnumerator RunScenarios()
        {
            SelfTestReport report = new SelfTestReport("WBTI");
            report.LogHeader("Redeem queue");
            m_log.Clear();

            bool nestedCleanedUp = false;
            bool outerCleanedUp = false;
            CustomRewardEvent rejected = MakeEvent("rejected");
            CustomRewardEvent canceled = MakeEvent("canceled");

            RedeemQueue queue = MakeQueue("Self-test");

            queue.Enqueue(Normal, MakeEvent("normal"));
            queue.Enqueue(Rejected, rejected);
            queue.Enqueue(ErrorBeforeStart, MakeEvent("error before start"));
            queue.Enqueue(ErrorAfterStart, MakeEvent("error after start"));
            queue.Enqueue(run => Outer(() => nestedCleanedUp = true, () => outerCleanedUp = true), MakeEvent("nested error"));
            queue.Enqueue(NeverStarted, MakeEvent("never started"));
            queue.Enqueue(run => throw new InvalidOperationException("Self-test: no coroutine"), MakeEvent("no coroutine"));
            queue.Enqueue(run => Mark("ran without event", fail: true));
            queue.Enqueue(run => Mark("ran canceled", fail: false), canceled);
            queue.Enqueue(NeverStarted, MakeEvent("callback error"));
            queue.Enqueue(run => Mark("ran last", fail: false), MakeEvent("last"));

            // Refunded by the streamer while it waits.
            canceled.Status = CustomRewardRedemptionState.Canceled;

            // The first effect waits for the second, which only works when the two queues run at the same time.
            bool otherQueueRan = false;
            MakeQueue("Self-test A").Enqueue(run => WaitFor(() => otherQueueRan, "waited for the other queue"));
            MakeQueue("Self-test B").Enqueue(run => Do(() => otherQueueRan = true));

            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;

            while (Time.realtimeSinceStartup < deadline && !(m_log.Contains("completed last") && m_log.Contains("waited for the other queue")))
                yield return null;

            report.Check(m_log.Contains("completed last"), "Queue: gets to the last effect, past every error before it");
            report.Check(m_log.Contains("waited for the other queue"), "Two queues: run at the same time");

            string[] expected =
            {
                "completed normal", "end of normal",
                "refunded rejected",
                "refunded error before start",
                "completed error after start",
                "refunded nested error",
                "completed never started",
                "refunded no coroutine",
                "ran without event",
                "completed callback error",
                "ran last", "completed last",
            };

            List<string> actual = m_log.Where(item => item != "waited for the other queue").ToList();
            bool isExpected = actual.SequenceEqual(expected);
            report.Check(isExpected, "Queue: every effect runs in order and is completed or refunded once");

            if (!isExpected)
                Jotunn.Logger.LogError($"[WBTI] Expected: {string.Join(", ", expected)}\nActual: {string.Join(", ", actual)}");

            report.Check(rejected.RejectReason == "self-test reason", "Reject: sets the reason for the viewer");
            report.Check(!m_log.Contains("ran canceled"), "Canceled while waiting: skipped");
            report.Check(nestedCleanedUp, "Nested error: the finally block of the coroutine that threw runs");
            report.Check(outerCleanedUp, "Nested error: the finally block of the effect waiting for it runs");

            report.LogSummary("Redeem queue");
            m_isRunning = false;
        }

        private RedeemQueue MakeQueue(string name)
        {
            return new RedeemQueue(WizshBoneTwitchIntegration.Instance, name,
                (customRewardEvent, redeem) =>
                {
                    m_log.Add("completed " + customRewardEvent.CustomRewardTitle);

                    if (customRewardEvent.CustomRewardTitle == "callback error")
                        throw new InvalidOperationException("Self-test: error while completing");
                },
                (exception, customRewardEvent) => m_log.Add("refunded " + customRewardEvent.CustomRewardTitle));
        }

        private static CustomRewardEvent MakeEvent(string title)
        {
            return new CustomRewardEvent { CustomRewardTitle = title, Status = CustomRewardRedemptionState.Unfulfilled, IsTest = true };
        }

        private IEnumerator Normal(RedeemRun run)
        {
            yield return null;
            run.Started();
            run.Started();
            yield return null;
            m_log.Add("end of normal");
        }

        private static IEnumerator Rejected(RedeemRun run)
        {
            yield return null;
            throw run.Reject("self-test reason", "Self-test: rejected");
        }

        private static IEnumerator ErrorBeforeStart(RedeemRun run)
        {
            yield return null;
            throw new InvalidOperationException("Self-test: error before start");
        }

        private static IEnumerator ErrorAfterStart(RedeemRun run)
        {
            run.Started();
            yield return null;
            throw new InvalidOperationException("Self-test: error after start");
        }

        private static IEnumerator NeverStarted(RedeemRun run)
        {
            yield return null;
        }

        private static IEnumerator Outer(Action onNestedCleanup, Action onOuterCleanup)
        {
            try
            {
                yield return Nested(onNestedCleanup);
            }
            finally
            {
                onOuterCleanup();
            }
        }

        private static IEnumerator Nested(Action onCleanup)
        {
            try
            {
                yield return null;
                throw new InvalidOperationException("Self-test: error in a nested coroutine");
            }
            finally
            {
                onCleanup();
            }
        }

        private IEnumerator Mark(string mark, bool fail)
        {
            m_log.Add(mark);
            yield return null;

            if (fail)
                throw new InvalidOperationException("Self-test: error without an event");
        }

        private IEnumerator WaitFor(Func<bool> condition, string mark)
        {
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;

            while (!condition())
            {
                if (Time.realtimeSinceStartup > deadline)
                    yield break;

                yield return null;
            }

            m_log.Add(mark);
        }

        private static IEnumerator Do(Action action)
        {
            yield return null;
            action();
        }
    }
}
