using System;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// The redeem history: Twitch's request queue for the rewards this app created, plus the redemptions that were
    /// completed or refunded during this login. Filled from Twitch only (the queue read, the redemption and status
    /// change notifications); test redeems are never in it, except the fake ones the WBTIHistorySeed command adds.
    ///
    /// Holds one <see cref="CustomRewardEvent"/> per redemption id. A redemption that comes in again (from a read and
    /// from a notification) is merged into the instance that is already here, so everything that works with an entry
    /// by reference (a resolve that is running, the bulk queue, a history row) keeps seeing the same one, with the
    /// state only the mod knows (ResolveFailed, RejectReason...).
    ///
    /// A status only ever moves out of UNFULFILLED (Twitch allows no other change), so the reads and notifications can
    /// arrive in any order and the history ends up the same.
    ///
    /// Owned by <see cref="TwitchIntegration.TwitchCustomRewards"/>; main thread only.
    /// </summary>
    internal class RedeemHistory
    {
        public const int MaxSize = 1000;

        // Warns when this many redeems in the history are still unfulfilled. The history drops its oldest entry once
        // it passes the max size, and a dropped unresolved entry can no longer be completed or refunded from it.
        public const int WarnSize = 750;

        // Oldest first.
        private readonly List<CustomRewardEvent> m_entries = new List<CustomRewardEvent>();
        private readonly Dictionary<string, CustomRewardEvent> m_byId = new Dictionary<string, CustomRewardEvent>();

        /// <summary>
        /// Goes up on every <see cref="Clear"/>. Work that outlives a call (a queue read) takes the value when it starts
        /// and drops its result when it has changed: it belongs to a login that is over.
        /// </summary>
        public int Generation { get; private set; }

        /// <summary>
        /// Goes up on every change that shows in the list: an entry added or dropped, a status changed, a clear. An open
        /// history list compares it with the value it was built from and rebuilds when it differs
        /// (<see cref="Gui.RedeemHistorySection.RefreshIfChanged"/>), so a burst of changes in one frame costs one rebuild.
        /// </summary>
        public int Version { get; private set; }

        /// <summary>Oldest first.</summary>
        public IReadOnlyList<CustomRewardEvent> Entries => m_entries;

        public int Count => m_entries.Count;

        /// <summary>
        /// The history's own instance for this redemption: the one already here (its status brought up to date with
        /// <paramref name="redemption"/>'s), or <paramref name="redemption"/> itself, newly added. Past
        /// <see cref="MaxSize"/> the oldest resolved entry is dropped first, so a pending one is only lost when every
        /// entry is pending.
        /// </summary>
        public CustomRewardEvent AddOrGet(CustomRewardEvent redemption, out bool added)
        {
            string id = redemption.RedemptionId ?? "";

            if (id.Length > 0 && m_byId.TryGetValue(id, out CustomRewardEvent existing))
            {
                ApplyStatus(existing, redemption.Status);
                added = false;
                return existing;
            }

            m_entries.Add(redemption);
            Version++;

            if (id.Length > 0)
                m_byId[id] = redemption;

            if (m_entries.Count > MaxSize)
            {
                // The search skips the entry just added.
                int dropIndex = m_entries.FindIndex(0, m_entries.Count - 1, item => IsResolved(item.Status));

                if (dropIndex < 0)
                    dropIndex = 0;

                Remove(dropIndex);
            }

            added = true;
            return redemption;
        }

        /// <summary>The entry for this redemption id, or null.</summary>
        public CustomRewardEvent Find(string redemptionId)
        {
            if (string.IsNullOrEmpty(redemptionId))
                return null;

            m_byId.TryGetValue(redemptionId, out CustomRewardEvent entry);
            return entry;
        }

        /// <summary>
        /// Sets <paramref name="state"/> on <paramref name="entry"/> when that is a step Twitch allows: from waiting to
        /// completed or refunded. Anything else (back to waiting, or from one end state to the other) is ignored.
        /// Returns whether the status changed. Every status change goes through here, so <see cref="Version"/> follows it;
        /// an entry that is not in the history (a test redeem) can be passed too.
        /// </summary>
        public bool ApplyStatus(CustomRewardEvent entry, CustomRewardRedemptionState state)
        {
            if (entry == null || IsResolved(entry.Status) || !IsResolved(state))
                return false;

            entry.Status = state;
            entry.ResolveFailed = false;
            Version++;
            return true;
        }

        /// <summary>
        /// The reward was deleted: Twitch marks its waiting redemptions FULFILLED (its docs: "Deleting the reward
        /// starts an asynchronous update that marks the reward's UNFULFILLED redemptions as FULFILLED"). Done here
        /// as well, since the history can't wait for that update to be reported.
        /// </summary>
        public void MarkRewardRemoved(string rewardId)
        {
            if (string.IsNullOrEmpty(rewardId))
                return;

            foreach (CustomRewardEvent entry in m_entries)
            {
                if (entry.CustomRewardId == rewardId)
                    ApplyStatus(entry, CustomRewardRedemptionState.Fulfilled);
            }
        }

        public bool Exists(Predicate<CustomRewardEvent> match) => m_entries.Exists(match);

        public int CountUnfulfilled()
        {
            int count = 0;

            foreach (CustomRewardEvent entry in m_entries)
            {
                if (entry.Status == CustomRewardRedemptionState.Unfulfilled)
                    count++;
            }

            return count;
        }

        /// <summary>The login is over: what is here belongs to it.</summary>
        public void Clear()
        {
            m_entries.Clear();
            m_byId.Clear();
            Generation++;
            Version++;
        }

        public static bool IsResolved(CustomRewardRedemptionState state)
        {
            return state == CustomRewardRedemptionState.Fulfilled || state == CustomRewardRedemptionState.Canceled;
        }

        private void Remove(int index)
        {
            CustomRewardEvent entry = m_entries[index];
            m_entries.RemoveAt(index);
            Version++;

            if (!string.IsNullOrEmpty(entry.RedemptionId) && m_byId.TryGetValue(entry.RedemptionId, out CustomRewardEvent byId) && byId == entry)
                m_byId.Remove(entry.RedemptionId);
        }
    }
}
