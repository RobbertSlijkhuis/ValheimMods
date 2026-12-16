using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// The only owner of the viewers (viewers.yaml). The list in memory is the truth: recolors read it (<see cref="Find"/>),
    /// and the Viewers tab and the "!color" chat command edit copies of it (<see cref="GetCopies"/>) and save them back
    /// (<see cref="Save"/>). The file is re-read only when it changed outside this store (a hand edit), and written back from
    /// memory when it went missing, so a missing file never resets the viewers to the stock template.
    /// ExtraConfigHelper only knows the file format (ReadViewersConfig, WriteViewersConfig).
    /// </summary>
    internal static class ViewerStore
    {
        // Null until the first use.
        private static List<ViewerEntry> s_viewers;

        // The file's write time after this store last read or wrote it. MinValue: unknown, the next Sync re-reads it.
        private static DateTime s_knownWriteUtc = DateTime.MinValue;

        /// <summary>
        /// Raised after the viewers changed: a save, a restore or a reload (this tab, "!color", WBTIReloadViewers), so the
        /// Viewers tab can show it live. Not raised by a failed save, which changes nothing.
        /// </summary>
        public static event Action Changed;

        private static List<ViewerEntry> Viewers
        {
            get
            {
                if (s_viewers == null)
                    LoadFromDisk();

                return s_viewers;
            }
        }

        /// <summary>The viewer's entry, for reading only (recolors). Null when the viewer isn't in the list.</summary>
        public static ViewerEntry Find(string name)
        {
            // Either side can have capitals: the editor saves lowercase names, a hand-edited file may not.
            return Viewers.Find(item => string.Equals(item.name, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Copies of all viewers, to show or to edit and pass to <see cref="Save"/>. Picks up a hand edit of the file first.
        /// </summary>
        public static List<ViewerEntry> GetCopies()
        {
            Sync();

            return Copy(s_viewers);
        }

        /// <summary>
        /// Writes <paramref name="viewers"/> to the file and makes them the viewers. False when it failed: the file and the
        /// viewers in memory are then unchanged.
        /// </summary>
        public static bool Save(List<ViewerEntry> viewers)
        {
            try
            {
                // Also adds what EnsureRequiredViewers requires to the list.
                Write(viewers);
            }
            catch (Exception ex)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Failed to save viewers, the file is unchanged: {ex}");
                return false;
            }

            // A copy: the caller's list stays the caller's.
            s_viewers = Copy(viewers);

            RaiseChanged();
            return true;
        }

        // Written next to the file and swapped in, so a failed write or a crash mid-write never leaves a cut-off viewers
        // file (which could load with viewers missing). Records the new write time, so Sync doesn't read our own write back.
        private static void Write(List<ViewerEntry> viewers)
        {
            string path = WizshBoneTwitchIntegration.viewersPath;

            FileReplaceHelper.WriteThenSwap(path, p => ExtraConfigHelper.WriteViewersConfig(viewers, p));
            s_knownWriteUtc = File.GetLastWriteTimeUtc(path);
        }

        /// <summary>Re-reads the file (WBTIReloadViewers). Writes it back from memory instead when it is gone.</summary>
        public static void Reload()
        {
            if (!RestoreMissingFile())
                LoadFromDisk();

            RaiseChanged();
        }

        // Takes a hand edit of the file, or writes the file back when it is gone. Otherwise memory is already up to date.
        private static void Sync()
        {
            if (s_viewers == null)
            {
                LoadFromDisk();
                return;
            }

            if (RestoreMissingFile())
                return;

            if (File.GetLastWriteTimeUtc(WizshBoneTwitchIntegration.viewersPath) != s_knownWriteUtc)
                LoadFromDisk();
        }

        // The file went missing after the viewers were loaded: the list in memory is more trustworthy than the stock
        // template ReadViewersConfig would create, so it is written back instead. True when it did.
        private static bool RestoreMissingFile()
        {
            string path = WizshBoneTwitchIntegration.viewersPath;

            if (s_viewers == null || File.Exists(path))
                return false;

            Jotunn.Logger.LogWarning($"[WBTI] Viewers file at '{path}' is missing - restoring it from the loaded viewers instead of resetting to defaults.");
            Write(s_viewers);
            return true;
        }

        private static void LoadFromDisk()
        {
            string path = WizshBoneTwitchIntegration.viewersPath;

            // ReadViewersConfig creates the file from the stock template when it doesn't exist (only the first load gets here then).
            s_viewers = ExtraConfigHelper.ReadViewersConfig();
            s_knownWriteUtc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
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
