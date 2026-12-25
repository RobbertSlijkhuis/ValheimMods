using System.Collections.Generic;

namespace WizshBoneTwitchIntegration.Models
{
    /// <summary>
    /// profiles/&lt;name&gt;/profile.backups.yaml: the profile as it was before each of its last syncs or imports
    /// (see <see cref="Helpers.ProfileBackupHelper"/> and SYNC_ISSUES.md decision 8). Newest first.
    /// </summary>
    internal class ProfileBackupFile
    {
        public int version = 1;
        public List<ProfileBackupEntry> backups = new List<ProfileBackupEntry>();
    }

    internal class ProfileBackupEntry
    {
        /// <summary>When the profile was replaced, local time, "yyyy-MM-dd HH:mm".</summary>
        public string date;

        /// <summary>What replaced it: <see cref="Helpers.ProfileBackupHelper.SourceSync"/> or <see cref="Helpers.ProfileBackupHelper.SourceImport"/>.</summary>
        public string source;

        /// <summary>Who or what it came from: the sender's player name, or the imported file's name.</summary>
        public string from;

        /// <summary>How many redeems the backed up profile has, for the list (so it needn't be parsed to show it).</summary>
        public int redeemCount;

        /// <summary>The whole profile.yaml as it was.</summary>
        public string yaml;
    }
}
