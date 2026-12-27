using System;
using System.Collections.Generic;
using Jotunn.Entities;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.TwitchApi.Models;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// Automated self-test of the redeem history's bookkeeping (helpers/RedeemHistory.cs): one entry per redemption id,
    /// statuses that only move out of UNFULFILLED, a removed reward's waiting redemptions, and which entry goes when the
    /// history is full. Works on a history of its own; the real one and Twitch are not touched. Safe to run repeatedly.
    /// </summary>
    internal class TestHistoryCommand : ConsoleCommand
    {
        public override string Name => "WBTITestHistory";
        public override string Help => "Runs an automated self-test of the redeem history's bookkeeping (merging, status changes, removed rewards, the size limit) and of which disabled rewards kept on Twitch go first. Touches nothing real.";

        private SelfTestReport m_report;

        public override void Run(string[] args)
        {
            m_report = new SelfTestReport("WBTI");
            m_report.LogHeader("History");

            try
            {
                TestAddOrGet();
                TestApplyStatus();
                TestVersion();
                TestMarkRewardRemoved();
                TestTrim();
                TestClear();
                TestSeed();
                TestKeptDropOrder();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] History self-test threw before finishing: {e}");
            }

            m_report.LogSummary("History");
        }

        private static CustomRewardEvent Redemption(string id, string rewardId = "reward-a",
            CustomRewardRedemptionState status = CustomRewardRedemptionState.Unfulfilled)
        {
            return new CustomRewardEvent
            {
                RedemptionId = id,
                CustomRewardId = rewardId,
                CustomRewardTitle = "Test " + rewardId,
                RedeemerName = "viewer",
                Status = status,
            };
        }

        private void TestAddOrGet()
        {
            RedeemHistory history = new RedeemHistory();

            CustomRewardEvent first = Redemption("r1");
            CustomRewardEvent entry = history.AddOrGet(first, out bool added);
            m_report.Check(added && entry == first && history.Count == 1, "AddOrGet: a new redemption is added as is");

            // The mod's own state on the entry must survive a second copy of the same redemption coming in.
            entry.RejectReason = "kept";
            CustomRewardEvent again = history.AddOrGet(Redemption("r1"), out bool addedAgain);
            m_report.Check(!addedAgain && again == first && history.Count == 1, "AddOrGet: the same id returns the instance already there");
            m_report.Check(again.RejectReason == "kept", "AddOrGet: the local state of the entry is kept");

            CustomRewardEvent resolvedCopy = Redemption("r1", status: CustomRewardRedemptionState.Canceled);
            history.AddOrGet(resolvedCopy, out _);
            m_report.Check(first.Status == CustomRewardRedemptionState.Canceled, "AddOrGet: a newer status from the copy is taken over");

            history.AddOrGet(Redemption("r1"), out _);
            m_report.Check(first.Status == CustomRewardRedemptionState.Canceled, "AddOrGet: an older (waiting) copy doesn't undo the status");

            m_report.Check(history.Find("r1") == first && history.Find("missing") == null && history.Find(null) == null, "Find: by id, null when not there");
        }

        private void TestApplyStatus()
        {
            RedeemHistory history = new RedeemHistory();
            CustomRewardEvent waiting = history.AddOrGet(Redemption("s1"), out _);
            waiting.ResolveFailed = true;

            m_report.Check(!history.ApplyStatus(waiting, CustomRewardRedemptionState.Unfulfilled), "ApplyStatus: waiting to waiting is no change");
            m_report.Check(history.ApplyStatus(waiting, CustomRewardRedemptionState.Fulfilled), "ApplyStatus: waiting to completed changes it");
            m_report.Check(!waiting.ResolveFailed, "ApplyStatus: a resolved entry no longer counts as failed");
            m_report.Check(!history.ApplyStatus(waiting, CustomRewardRedemptionState.Canceled) && waiting.Status == CustomRewardRedemptionState.Fulfilled,
                "ApplyStatus: completed doesn't become refunded");
            m_report.Check(!history.ApplyStatus(waiting, CustomRewardRedemptionState.Unfulfilled) && waiting.Status == CustomRewardRedemptionState.Fulfilled,
                "ApplyStatus: completed doesn't go back to waiting");

            CustomRewardEvent unknown = Redemption("s2", status: CustomRewardRedemptionState.Unknown);
            m_report.Check(history.ApplyStatus(unknown, CustomRewardRedemptionState.Canceled), "ApplyStatus: an unknown status can become refunded");
            m_report.Check(!history.ApplyStatus(null, CustomRewardRedemptionState.Fulfilled), "ApplyStatus: null is ignored");
        }

        private void TestVersion()
        {
            RedeemHistory history = new RedeemHistory();
            int start = history.Version;

            CustomRewardEvent entry = history.AddOrGet(Redemption("v1"), out _);
            int afterAdd = history.Version;
            m_report.Check(afterAdd != start, "Version: changes when an entry is added");

            history.AddOrGet(Redemption("v1"), out _);
            m_report.Check(history.Version == afterAdd, "Version: the same redemption again, unchanged, is no change");

            history.ApplyStatus(entry, CustomRewardRedemptionState.Unfulfilled);
            m_report.Check(history.Version == afterAdd, "Version: a status step that is ignored is no change");

            history.AddOrGet(Redemption("v1", status: CustomRewardRedemptionState.Fulfilled), out _);
            int afterStatus = history.Version;
            m_report.Check(afterStatus != afterAdd, "Version: changes when a copy brings a new status");

            history.AddOrGet(Redemption("v2"), out _);
            int beforeRemoved = history.Version;
            history.MarkRewardRemoved("reward-a");
            m_report.Check(history.Version != beforeRemoved, "Version: changes when a removed reward completes a waiting entry");

            int beforeClear = history.Version;
            history.Clear();
            m_report.Check(history.Version != beforeClear, "Version: changes on a clear");
        }

        private void TestMarkRewardRemoved()
        {
            RedeemHistory history = new RedeemHistory();
            CustomRewardEvent waitingA = history.AddOrGet(Redemption("m1", "reward-a"), out _);
            CustomRewardEvent refundedA = history.AddOrGet(Redemption("m2", "reward-a", CustomRewardRedemptionState.Canceled), out _);
            CustomRewardEvent waitingB = history.AddOrGet(Redemption("m3", "reward-b"), out _);

            history.MarkRewardRemoved("reward-a");

            m_report.Check(waitingA.Status == CustomRewardRedemptionState.Fulfilled, "MarkRewardRemoved: the reward's waiting redemption is completed");
            m_report.Check(refundedA.Status == CustomRewardRedemptionState.Canceled, "MarkRewardRemoved: the reward's refunded redemption stays refunded");
            m_report.Check(waitingB.Status == CustomRewardRedemptionState.Unfulfilled, "MarkRewardRemoved: another reward's redemption is untouched");
            m_report.Check(history.CountUnfulfilled() == 1, "CountUnfulfilled: counts the waiting ones");
        }

        private void TestTrim()
        {
            RedeemHistory history = new RedeemHistory();

            // Full of waiting redemptions, except one resolved entry in the middle.
            for (int i = 0; i < RedeemHistory.MaxSize; i++)
            {
                CustomRewardRedemptionState status = i == 10 ? CustomRewardRedemptionState.Fulfilled : CustomRewardRedemptionState.Unfulfilled;
                history.AddOrGet(Redemption("t" + i, status: status), out _);
            }

            m_report.Check(history.Count == RedeemHistory.MaxSize, "Trim: the history holds MaxSize entries");

            history.AddOrGet(Redemption("t-new"), out _);
            m_report.Check(history.Count == RedeemHistory.MaxSize, "Trim: an add past MaxSize drops one entry");
            m_report.Check(history.Find("t10") == null && history.Find("t0") != null, "Trim: the resolved entry goes first, not the oldest waiting one");
            m_report.Check(history.Find("t-new") != null, "Trim: the new entry is kept");

            history.AddOrGet(Redemption("t-new2"), out _);
            m_report.Check(history.Find("t0") == null && history.Find("t-new2") != null, "Trim: with only waiting entries left, the oldest goes");
            m_report.Check(history.Entries[history.Count - 1].RedemptionId == "t-new2", "Trim: entries stay oldest first");
        }

        private void TestClear()
        {
            RedeemHistory history = new RedeemHistory();
            history.AddOrGet(Redemption("c1"), out _);
            int generation = history.Generation;

            history.Clear();

            m_report.Check(history.Count == 0 && history.Find("c1") == null, "Clear: empties the history");
            m_report.Check(history.Generation != generation, "Clear: a new generation, so reads of the ended login are dropped");
        }

        // The fake redemptions of WBTIHistorySeed (TestRedeemEventHelper.CreateSeeds).
        private void TestSeed()
        {
            RedeemHistory history = new RedeemHistory();
            List<CustomRewardEvent> seeds = TestRedeemEventHelper.CreateSeeds(5, 0);

            foreach (CustomRewardEvent seed in seeds)
                history.AddOrGet(seed, out _);

            m_report.Check(seeds.Count == 5 && history.Count == 5 && history.CountUnfulfilled() == 5, "Seed: that many separate waiting redemptions");
            m_report.Check(seeds.TrueForAll(seed => seed.IsTest), "Seed: every one is a test redeem, so nothing is sent to Twitch for it");

            int max = TestRedeemEventHelper.MaxSeededHistory;
            m_report.Check(TestRedeemEventHelper.CreateSeeds(10, max - 3).Count == 3, "Seed: stops at MaxSeededHistory entries in the history");
            m_report.Check(TestRedeemEventHelper.CreateSeeds(10, max + 1).Count == 0, "Seed: none when the history already holds more");
        }

        // Which rewards kept disabled on Twitch go first when a sync needs their slots (helpers/KeptDisabledRewardHelper.cs).
        private void TestKeptDropOrder()
        {
            DateTime now = DateTime.UtcNow;

            List<KeptDisabledRewardHelper.KeptReward> kept = new List<KeptDisabledRewardHelper.KeptReward>
            {
                new KeptDisabledRewardHelper.KeptReward { RedeemId = "pending-old", DisabledAt = now.AddMinutes(-30), HasPending = true },
                new KeptDisabledRewardHelper.KeptReward { RedeemId = "empty-new", DisabledAt = now.AddMinutes(-5), HasPending = false },
                new KeptDisabledRewardHelper.KeptReward { RedeemId = "empty-old", DisabledAt = now.AddMinutes(-20), HasPending = false },
                new KeptDisabledRewardHelper.KeptReward { RedeemId = "pending-new", DisabledAt = now.AddMinutes(-1), HasPending = true },
            };

            List<string> one = KeptDisabledRewardHelper.PickToDrop(kept, 1);
            m_report.Check(one.Count == 1 && one[0] == "empty-old", "KeptDrop: one slot - the oldest one with nothing waiting");

            List<string> three = KeptDisabledRewardHelper.PickToDrop(kept, 3);
            m_report.Check(three.Count == 3 && three[0] == "empty-old" && three[1] == "empty-new" && three[2] == "pending-old",
                "KeptDrop: the ones with nothing waiting first, then the oldest with pending redeems");

            m_report.Check(KeptDisabledRewardHelper.PickToDrop(kept, 10).Count == 4, "KeptDrop: asking for more than there are returns all");
            m_report.Check(KeptDisabledRewardHelper.PickToDrop(kept, 0).Count == 0, "KeptDrop: zero returns none");
        }
    }
}
