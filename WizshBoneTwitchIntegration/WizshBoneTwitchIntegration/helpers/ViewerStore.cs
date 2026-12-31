using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// The only owner of the viewers (viewers.yaml): their colors and whether they are banned. The list in memory is the
    /// truth for <see cref="Find"/> and <see cref="IsBanned"/>, which never read the file. Every change goes through
    /// <see cref="Change"/>: it picks up a hand edit of the file first and is saved at once.
    /// A viewer is a Twitch ID; one without an ID yet counts by name, and gets its ID when the viewer chats or redeems
    /// (<see cref="See"/>) or from a lookup (ViewerHelper).
    /// ExtraConfigHelper only knows the file format (ReadViewersConfig, WriteViewersConfig).
    /// </summary>
    internal static class ViewerStore
    {
        public enum ChangeResult
        {
            Saved,

            /// <summary>There was nothing to change.</summary>
            Nothing,

            /// <summary>The file could not be read or written: the file and the viewers in memory are unchanged.</summary>
            Failed
        }

        private static List<ViewerEntry> s_viewers = new List<ViewerEntry>();

        // Both built from s_viewers (Replace).
        private static readonly Dictionary<string, ViewerEntry> s_byId = new Dictionary<string, ViewerEntry>();
        private static readonly List<ViewerEntry> s_withoutId = new List<ViewerEntry>();

        // The file's write time after this store last read or wrote it. MinValue: unknown, the next Sync re-reads it.
        private static DateTime s_knownWriteUtc = DateTime.MinValue;

        // The write time of the file a read last failed on, so one broken file is logged once and not at every try.
        private static DateTime s_failedWriteUtc = DateTime.MinValue;

        /// <summary>False until the file was read once: there are no viewers and no bans then.</summary>
        public static bool IsLoaded { get; private set; }

        /// <summary>
        /// Raised after the viewers changed: the Viewers tab, "!color", a ban, a Twitch ID or name that was filled in, or
        /// WBTIReloadViewers. So the Viewers tab can show it live. Not raised by a failed save, which changes nothing.
        /// </summary>
        public static event Action Changed;

        /// <summary>
        /// The viewer's entry, for reading only. By ID; by name only where either side has no ID (the same rule as
        /// ViewerIdentity.Same). Null when the viewer isn't in the list.
        /// </summary>
        public static ViewerEntry Find(string id, string name)
        {
            if (string.IsNullOrEmpty(id))
                return s_viewers.Find(viewer => SameName(viewer.name, name));

            if (s_byId.TryGetValue(id, out ViewerEntry known))
                return known;

            return s_withoutId.Find(viewer => SameName(viewer.name, name));
        }

        /// <summary>Whether this viewer is banned. Never the logged-in streamer, also when the file says so.</summary>
        public static bool IsBanned(string id, string login, string displayName)
        {
            if (!string.IsNullOrEmpty(id) && id == TwitchAuth.GetLoggedInUser()?.channelId)
                return false;

            return Find(id, login)?.banned == true || Find(id, displayName)?.banned == true;
        }

        /// <summary>
        /// This viewer just chatted or redeemed: gives their entry its Twitch ID when it had none, and saves a changed login.
        /// Called for every chat message and redeem: one dictionary lookup, and names are only compared while there are
        /// viewers without an ID. Not for a test redeem, whose ID can be made up.
        /// </summary>
        public static void See(string id, string login, string displayName)
        {
            if (string.IsNullOrEmpty(id))
                return;

            bool renamed = s_byId.TryGetValue(id, out ViewerEntry known) && !string.IsNullOrEmpty(login) && !SameName(known.name, login);
            bool withoutId = s_withoutId.Exists(viewer => SameName(viewer.name, login) || SameName(viewer.name, displayName));

            if (renamed || withoutId)
                Change(viewers => Link(viewers, id, login, displayName));
        }

        /// <summary>Copies of all viewers, to show. Picks up a hand edit of the file first.</summary>
        public static List<ViewerEntry> GetCopies()
        {
            Sync();

            return Copy(s_viewers);
        }

        /// <summary>The names of the viewers that have no Twitch ID yet.</summary>
        public static List<string> NamesWithoutId()
        {
            return s_withoutId.Select(viewer => viewer.name).ToList();
        }

        /// <summary>Gives the viewers without an ID theirs, from a lookup at Twitch. One save for all of them.</summary>
        public static ChangeResult SetIds(IEnumerable<TwitchUserInfo> users)
        {
            return Change(viewers =>
            {
                bool changed = false;

                foreach (TwitchUserInfo user in users)
                    changed |= Link(viewers, user.channelId, user.loginName, user.displayName);

                return changed;
            });
        }

        /// <summary>
        /// Runs <paramref name="change"/> on a copy of the viewers, after picking up a hand edit of the file, and saves the
        /// result. <paramref name="change"/> returns false when there was nothing to change.
        /// </summary>
        public static ChangeResult Change(Func<List<ViewerEntry>, bool> change)
        {
            if (!Sync())
                return ChangeResult.Failed;

            List<ViewerEntry> viewers = Copy(s_viewers);

            if (!change(viewers))
                return ChangeResult.Nothing;

            try
            {
                // Also adds what EnsureRequiredViewers requires to the list.
                Write(viewers);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Failed to save the viewers, the file is unchanged: {e}");
                return ChangeResult.Failed;
            }

            Replace(viewers);
            RaiseChanged();
            return ChangeResult.Saved;
        }

        /// <summary>
        /// Re-reads the file (WBTIReloadViewers), or writes it back from memory when it is gone. False when that failed.
        /// </summary>
        public static bool Reload()
        {
            s_knownWriteUtc = DateTime.MinValue;
            s_failedWriteUtc = DateTime.MinValue;

            bool synced = Sync();
            RaiseChanged();
            return synced;
        }

        /// <summary>
        /// Reads the file when it is new or changed outside this store, and writes it back from memory when it went missing,
        /// so a missing file never resets the viewers to the stock template. False when that failed: the viewers in memory
        /// stay, and nothing is written until the file can be read again, so a typo in a hand edit never costs the bans.
        /// </summary>
        public static bool Sync()
        {
            string path = WizshBoneTwitchIntegration.viewersPath;
            DateTime writeUtc = DateTime.MinValue;

            try
            {
                if (!File.Exists(path))
                {
                    if (IsLoaded)
                    {
                        Jotunn.Logger.LogWarning($"[WBTI] Viewers file at '{path}' is missing - restoring it from the loaded viewers instead of resetting to defaults.");
                        Write(s_viewers);
                        return true;
                    }

                    ExtraConfigHelper.EnsureViewersFileExists();
                }

                // Taken before the read: a write during it is then seen as a change by the next Sync.
                writeUtc = File.GetLastWriteTimeUtc(path);

                if (IsLoaded && writeUtc == s_knownWriteUtc)
                    return true;

                Replace(ExtraConfigHelper.ReadViewersConfig());
                s_knownWriteUtc = writeUtc;
            }
            catch (Exception e)
            {
                if (writeUtc == DateTime.MinValue || writeUtc != s_failedWriteUtc)
                    Jotunn.Logger.LogWarning($"[WBTI] Could not read or restore the viewers file, what was already loaded stays active: {e}");

                s_failedWriteUtc = writeUtc;
                return false;
            }

            if (!IsLoaded)
            {
                IsLoaded = true;
                MigrateOldBans();
            }

            return true;
        }

        // MIGRATION(1.0.3): banned.txt (one name per line) -> "banned" on the viewer in viewers.yaml.
        // The old file is only renamed once the viewers are saved; when that fails, the next start tries again.
        private static void MigrateOldBans()
        {
            string oldPath = WizshBoneTwitchIntegration.oldBannedPath;

            try
            {
                if (!File.Exists(oldPath))
                    return;

                List<string> names = File.ReadAllLines(oldPath).Select(Normalize).Where(name => name != "").Distinct().ToList();

                if (names.Count > 0)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Migrating {names.Count} ban(s) from banned.txt to viewers.yaml.");

                    List<ViewerEntry> viewers = Copy(s_viewers);

                    foreach (string name in names)
                        FindOrAdd(viewers, "", name).banned = true;

                    // In memory first: the bans count, also when the save fails.
                    Replace(viewers);
                    Write(s_viewers);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not migrate the bans in '{oldPath}', the next start tries again: {e}");
                return;
            }

            try
            {
                string backupPath = oldPath + ".premigration.bak";

                if (File.Exists(backupPath))
                    File.Delete(backupPath);

                File.Move(oldPath, backupPath);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not rename the old '{oldPath}'. Its bans are in viewers.yaml now: delete it yourself, or they are added again at every start: {e.Message}");
            }
        }

        // Written next to the file and swapped in, so a failed write or a crash mid-write never leaves a cut-off viewers
        // file (which could load with viewers missing). Records the new write time, so Sync doesn't read our own write back.
        private static void Write(List<ViewerEntry> viewers)
        {
            string path = WizshBoneTwitchIntegration.viewersPath;

            FileReplaceHelper.WriteThenSwap(path, p => ExtraConfigHelper.WriteViewersConfig(viewers, p));
            s_knownWriteUtc = File.GetLastWriteTimeUtc(path);
        }

        private static void Replace(List<ViewerEntry> viewers)
        {
            s_viewers = Clean(viewers);
            s_byId.Clear();
            s_withoutId.Clear();

            foreach (ViewerEntry viewer in s_viewers)
            {
                if (viewer.id == "")
                    s_withoutId.Add(viewer);
                else
                    s_byId[viewer.id] = viewer;
            }
        }

        // ---- Pure, also for TestViewerColorsCommand ----

        /// <summary>
        /// The viewer's entry in <paramref name="viewers"/> (by the rule of <see cref="Find"/>), added with a lowercase name
        /// when they aren't in it. An entry found by name gets the ID, when there is one.
        /// </summary>
        public static ViewerEntry FindOrAdd(List<ViewerEntry> viewers, string id, string name)
        {
            id = id ?? "";

            ViewerEntry entry = (id != "" ? viewers.Find(viewer => viewer.id == id) : null)
                ?? viewers.Find(viewer => (id == "" || viewer.id == "") && SameName(viewer.name, name));

            if (entry == null)
            {
                entry = new ViewerEntry { name = Normalize(name) };
                viewers.Add(entry);
            }

            if (entry.id == "")
                entry.id = id;

            return entry;
        }

        /// <summary>
        /// Puts a Twitch account on its entry: an entry without an ID under this login or display name gets the ID (or is
        /// merged into the entry that has it already), and the name becomes the login. Never adds a viewer. False when
        /// nothing changed.
        /// </summary>
        public static bool Link(List<ViewerEntry> viewers, string id, string login, string displayName)
        {
            if (string.IsNullOrEmpty(id))
                return false;

            bool changed = false;
            ViewerEntry known = viewers.Find(viewer => viewer.id == id);

            foreach (ViewerEntry entry in viewers.FindAll(viewer => viewer.id == "" && (SameName(viewer.name, login) || SameName(viewer.name, displayName))))
            {
                if (known == null)
                {
                    entry.id = id;
                    known = entry;
                }
                else
                {
                    Merge(known, entry);
                    viewers.Remove(entry);
                }

                changed = true;
            }

            if (known != null && !string.IsNullOrEmpty(login) && !SameName(known.name, login))
            {
                known.name = Normalize(login);
                changed = true;
            }

            return changed;
        }

        /// <summary>
        /// What a hand-edited file can hold: empty entries, capitals, spaces and the same viewer twice (merged into the
        /// first one). Changes and returns the entries of <paramref name="viewers"/>.
        /// </summary>
        public static List<ViewerEntry> Clean(List<ViewerEntry> viewers)
        {
            List<ViewerEntry> clean = new List<ViewerEntry>();

            foreach (ViewerEntry viewer in viewers)
            {
                if (viewer == null)
                    continue;

                viewer.id = (viewer.id ?? "").Trim();
                viewer.name = Normalize(viewer.name);

                if (viewer.id == "" && viewer.name == "")
                    continue;

                ViewerEntry same = clean.Find(other => other.id == viewer.id && (viewer.id != "" || other.name == viewer.name));

                if (same != null)
                    Merge(same, viewer);
                else
                    clean.Add(viewer);
            }

            return clean;
        }

        // The same viewer twice: a ban on either counts, and target keeps its own colors when it has any.
        private static void Merge(ViewerEntry target, ViewerEntry other)
        {
            target.banned |= other.banned;

            if (string.IsNullOrEmpty(target.color))
            {
                target.color = other.color;
                target.emissionColor = other.emissionColor;
            }

            if (target.effects == null || target.effects.Count == 0)
                target.effects = other.effects;
        }

        /// <summary>Whether two names are the same, any capitals. An empty name is nobody's.</summary>
        public static bool SameName(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A name as it is saved: lowercase, like a Twitch login.</summary>
        public static string Normalize(string name)
        {
            return (name ?? "").Trim().ToLowerInvariant();
        }

        private static List<ViewerEntry> Copy(List<ViewerEntry> viewers)
        {
            return viewers.Select(v => v.DeepClone<ViewerEntry>()).ToList();
        }

        // Its own try/catch: a GUI problem must not turn a save into an error for the caller.
        private static void RaiseChanged()
        {
            try
            {
                Changed?.Invoke();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning("[WBTI] ViewerStore.Changed handler failed: " + e);
            }
        }
    }
}
