using System;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.Gui;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// This session's messages, for the Messages list in the window's top bar (SYNC_ISSUES.md decision 14): every toast,
    /// every sync sent (with its live answers, <see cref="ProfileSyncHelper.SentSync"/>) and every sync received (with
    /// this player's answer, <see cref="ProfileSyncHelper.SyncOffer"/>). In memory only, cleared when a new game session
    /// starts (<see cref="Clear"/>).
    /// </summary>
    internal static class MessageLog
    {
        public enum Kind { Toast, SyncSent, SyncReceived }

        internal class Entry
        {
            public DateTime Time;
            public Kind Kind;
            public string Text;
            public ToastType ToastType;
            public ProfileSyncHelper.SentSync Sent;
            public ProfileSyncHelper.SyncOffer Received;
        }

        // Enough for a session; the oldest go first.
        private const int MaxEntries = 200;

        private static readonly List<Entry> s_entries = new List<Entry>();

        /// <summary>Raised when an entry was added or one of the syncs it shows changed.</summary>
        public static event Action Changed;

        /// <summary>Oldest first.</summary>
        public static IReadOnlyList<Entry> Entries => s_entries;

        public static void AddToast(string text, ToastType type)
        {
            Add(new Entry { Kind = Kind.Toast, Text = text, ToastType = type });
        }

        public static void AddSentSync(ProfileSyncHelper.SentSync sent)
        {
            Add(new Entry { Kind = Kind.SyncSent, Sent = sent });
        }

        public static void AddReceivedSync(ProfileSyncHelper.SyncOffer offer)
        {
            Add(new Entry { Kind = Kind.SyncReceived, Received = offer });
        }

        /// <summary>A sync an entry shows has changed (its text is made when shown).</summary>
        public static void NotifyChanged()
        {
            RaiseChanged();
        }

        public static void Clear()
        {
            s_entries.Clear();
            RaiseChanged();
        }

        /// <summary>The line an entry shows, e.g. "Sent 'Normal' to 3 players: 2 accepted, 1 waiting".</summary>
        public static string Describe(Entry entry)
        {
            switch (entry.Kind)
            {
                case Kind.SyncSent:
                    return DescribeSent(entry.Sent);

                case Kind.SyncReceived:
                    ProfileSyncHelper.SyncOffer offer = entry.Received;
                    return $"Profile '{offer.ProfileName}' from {offer.SenderName}: {ProfileSyncHelper.Describe(offer.Answer)}";

                default:
                    return entry.Text;
            }
        }

        private static string DescribeSent(ProfileSyncHelper.SentSync sent)
        {
            if (!sent.ReceiversKnown)
                return $"Sent profile '{sent.ProfileName}': waiting for the server";

            if (sent.Error != null)
                return $"Sent profile '{sent.ProfileName}': failed ({sent.Error})";

            if (sent.Receivers.Count == 0)
                return $"Sent profile '{sent.ProfileName}': no other players online";

            var counts = new SortedDictionary<ProfileSyncHelper.SyncAnswer, int>();
            foreach (ProfileSyncHelper.SentSyncReceiver receiver in sent.Receivers)
                counts[receiver.Answer] = counts.TryGetValue(receiver.Answer, out int n) ? n + 1 : 1;

            var parts = new List<string>();
            foreach (KeyValuePair<ProfileSyncHelper.SyncAnswer, int> count in counts)
                parts.Add($"{count.Value} {ProfileSyncHelper.Describe(count.Key)}");

            string players = sent.Receivers.Count == 1 ? "1 player" : $"{sent.Receivers.Count} players";
            return $"Sent profile '{sent.ProfileName}' to {players}: {string.Join(", ", parts)}";
        }

        private static void Add(Entry entry)
        {
            entry.Time = DateTime.Now;
            s_entries.Add(entry);

            if (s_entries.Count > MaxEntries)
                s_entries.RemoveAt(0);

            RaiseChanged();
        }

        private static void RaiseChanged()
        {
            try
            {
                Changed?.Invoke();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning("[WBTI] MessageLog.Changed handler failed: " + e);
            }
        }
    }
}
