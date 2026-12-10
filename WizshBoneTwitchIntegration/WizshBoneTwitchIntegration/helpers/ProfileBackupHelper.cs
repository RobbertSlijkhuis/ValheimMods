using System;
using System.Collections.Generic;
using System.IO;
using WizshBoneTwitchIntegration.Gui;
using WizshBoneTwitchIntegration.Models;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// The backups of a profile (SYNC_ISSUES.md decision 8): profiles/&lt;name&gt;/profile.backups.yaml keeps the profile
    /// as it was before each of its last <see cref="MaxBackups"/> syncs or imports, newest first. Own edits and restores
    /// don't add one. Only profile.yaml is ever synced, exported or copied, so the backups stay on this PC; rename moves
    /// them with the folder and delete removes them.
    ///
    /// Not to be confused with profile.yaml.bak: the safety copy every save makes and overwrites (RedeemManager.SaveActive,
    /// ProfileSettingsHelper.Save), so a failed write can be undone.
    /// </summary>
    internal static class ProfileBackupHelper
    {
        public const int MaxBackups = 5;

        public const string SourceSync = "Sync";
        public const string SourceImport = "Import";

        private const string FileName = "profile.backups.yaml";

        private static readonly ISerializer s_serializer = new SerializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        private static readonly IDeserializer s_deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();

        internal static string GetPath(string profileName)
        {
            return $"{ProfileManager.GetProfileFolder(profileName)}/{FileName}";
        }

        /// <summary>The profile's backups, newest first. Empty when it has none or the file can't be read.</summary>
        public static List<ProfileBackupEntry> Read(string profileName)
        {
            string path = GetPath(profileName);

            try
            {
                return File.Exists(path) ? ReadFile(path) : new List<ProfileBackupEntry>();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not read the backups of profile '{profileName}': {e.Message}");
                return new List<ProfileBackupEntry>();
            }
        }

        // Throws when the file can't be read.
        private static List<ProfileBackupEntry> ReadFile(string path)
        {
            using (StreamReader reader = new StreamReader(path))
                return s_deserializer.Deserialize<ProfileBackupFile>(reader)?.backups ?? new List<ProfileBackupEntry>();
        }

        /// <summary>
        /// The backups <see cref="Add"/> adds to. A file that can't be read is not overwritten (that would lose every
        /// backup in it): it is renamed to profile.backups.yaml.unreadable-&lt;date&gt; and the list starts empty. If even
        /// the rename fails this throws, so the caller doesn't replace the profile.
        /// </summary>
        private static List<ProfileBackupEntry> ReadForAdd(string profileName)
        {
            string path = GetPath(profileName);

            if (!File.Exists(path))
                return new List<ProfileBackupEntry>();

            try
            {
                return ReadFile(path);
            }
            catch (Exception e)
            {
                string asidePath = $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Move(path, asidePath);

                Jotunn.Logger.LogWarning($"[WBTI] The backups of profile '{profileName}' can't be read ({e.Message}); the file was kept as '{asidePath}'.");
                ToastNotifications.Show($"The backups of '{profileName}' couldn't be read. The old file was kept as {Path.GetFileName(asidePath)}.", ToastType.Warning);
                return new List<ProfileBackupEntry>();
            }
        }

        // Only checks the file: it is only ever written with at least one entry, and the Profiles tab asks for every row.
        public static bool HasBackups(string profileName)
        {
            return File.Exists(GetPath(profileName));
        }

        /// <summary>
        /// Saves the profile's current profile.yaml as the newest backup, before a sync or import replaces it, and drops
        /// the oldest beyond <see cref="MaxBackups"/>. Does nothing for a profile that doesn't exist yet. Throws when the
        /// backup can't be written, so the caller doesn't go on to replace the profile without one.
        /// Returns an undo that puts the backups file back as it was before this call, for when replacing the profile
        /// fails after all: a backup of a profile that was never replaced would push out a real one.
        /// </summary>
        public static Action Add(string profileName, string source, string from)
        {
            string profilePath = ProfileManager.GetRedeemPath(profileName);

            if (!File.Exists(profilePath))
                return () => { };

            string backupsPath = GetPath(profileName);
            string backupsBefore = File.Exists(backupsPath) ? File.ReadAllText(backupsPath) : null;

            string yaml = File.ReadAllText(profilePath);

            int redeemCount = 0;

            try
            {
                redeemCount = ExtraConfigHelper.ReadRedeemsConfigFromText(yaml)?.redeems?.Count ?? 0;
            }
            catch (Exception e)
            {
                // Still backed up: a profile that doesn't read is exactly one worth keeping.
                Jotunn.Logger.LogWarning($"[WBTI] Could not count the redeems of profile '{profileName}' for its backup: {e.Message}");
            }

            List<ProfileBackupEntry> backups = ReadForAdd(profileName);

            backups.Insert(0, new ProfileBackupEntry
            {
                date = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                source = source,
                from = from ?? "",
                redeemCount = redeemCount,
                yaml = yaml,
            });

            if (backups.Count > MaxBackups)
                backups.RemoveRange(MaxBackups, backups.Count - MaxBackups);

            WriteText(backupsPath, s_serializer.Serialize(new ProfileBackupFile { backups = backups }));

            return () =>
            {
                try
                {
                    if (backupsBefore != null)
                        WriteText(backupsPath, backupsBefore);
                    else if (File.Exists(backupsPath))
                        File.Delete(backupsPath);
                }
                catch (Exception e)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Could not take back the backup of profile '{profileName}': {e.Message}");
                }
            };
        }

        /// <summary>
        /// Puts <paramref name="backup"/> back as the profile's profile.yaml and, if it is the active profile, reloads
        /// it. Takes the backup itself, as the Backups dialog showed it, not its place in the list: a sync or import
        /// while the dialog is open adds a backup at the top and moves every other one down. Doesn't add a backup
        /// itself (decision 8) and keeps the list as it is. The caller turns redeems off first when needed (see
        /// ProfilesTab).
        /// </summary>
        public static bool Restore(string profileName, ProfileBackupEntry backup, out string error)
        {
            error = null;

            if (backup == null)
            {
                error = "No backup was given.";
                return false;
            }

            if (ProfileManager.IsReadOnlyProfile(profileName))
            {
                error = $"Cannot restore into '{profileName}' - it is a read-only profile.";
                return false;
            }

            string yaml = backup.yaml;

            if (ExtraConfigHelper.ReadRedeemsConfigFromText(yaml) == null)
            {
                error = "That backup can't be read.";
                return false;
            }

            FileReplaceHelper.WriteThenSwap(ProfileManager.GetRedeemPath(profileName), p => File.WriteAllText(p, yaml));

            if (profileName == ProfileManager.ActiveProfile
                && !ProfileManager.ReloadActiveProfile(ProfileManager.ActiveProfileChange.Restore))
            {
                error = "The backup was put back, but reloading the profile failed.";
                return false;
            }

            return true;
        }

        // Written next to the file first and then swapped in, so a failed write leaves the old list intact.
        private static void WriteText(string path, string text)
        {
            FileReplaceHelper.WriteThenSwap(path, p => File.WriteAllText(p, text));
        }
    }
}
