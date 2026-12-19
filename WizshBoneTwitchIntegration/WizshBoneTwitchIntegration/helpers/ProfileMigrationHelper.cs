using System.Collections.Generic;
using System.IO;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.Types;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Upgrades a profile.yaml written by an older version of the mod to the current on-disk
    /// format. Each profile.yaml carries a top-level "version:" (<see cref="ModData.version"/>);
    /// a file without one reads as 0, i.e. legacy. Migration runs inside
    /// <see cref="ExtraConfigHelper.ReadRedeemsConfig(string)"/> (every load/import/sync path funnels
    /// through it), so in-memory data is always current - and <see cref="ExtraConfigHelper.WriteRedeemsConfig"/>
    /// stamps the version on every save (<see cref="VersionToSave"/>), which persists the upgrade. Profiles that
    /// never get opened are upgraded on disk at startup by <see cref="MigrateAllProfilesOnDisk"/>.
    ///
    /// Each step runs either at read or at spawn. A step at read only changes the file. A step at spawn
    /// needs the loaded game (the prefabs), so it runs from the first local player spawn on
    /// (<see cref="OnLocalPlayerSpawned"/>, which also runs it on every profile on disk). The version
    /// only goes up to the last step that has run: before the first spawn no further than
    /// <see cref="LastReadVersion"/>, and a save then never writes more than that, or what the file
    /// already had (<see cref="VersionToSave"/>). A later step at read still runs at read, but while an
    /// earlier step at spawn is open the version stays below both, so the step runs again on the next
    /// read: every step must do nothing when it was already applied.
    ///
    /// To add a future format change: bump <see cref="CurrentVersion"/> and add an
    /// "if (data.version &lt; N)" step to <see cref="Migrate"/>, saying whether it runs at read or at
    /// spawn (a step at spawn also needs <see cref="SpawnStepsCanRun"/>; bump <see cref="LastReadVersion"/>
    /// only for a step at read with no open step at spawn before it). Also update the "version:" line in
    /// the embedded resources/profile_*.yaml seeds, since they are copied verbatim for brand-new or
    /// restored profiles rather than going through <see cref="ExtraConfigHelper.WriteRedeemsConfig"/>;
    /// forgetting this makes every new profile look legacy and get needlessly migrated on first read.
    /// Mark every part of a step with "MIGRATION(&lt;release&gt;)", the release it converts data from
    /// before, so it can be found and removed once that data is no longer supported.
    /// </summary>
    internal static class ProfileMigrationHelper
    {
        public const int CurrentVersion = 3;

        // The highest version the steps at read reach; the step after it (3) runs at spawn.
        private const int LastReadVersion = 2;

        // Set at the first local player spawn: from then on the steps at spawn run on every read.
        private static bool s_localPlayerSpawned;

        // The game's prefabs are loaded (ZNetScene) and the player has spawned at least once this session.
        private static bool SpawnStepsCanRun => s_localPlayerSpawned && ZNetScene.instance != null;

        // MIGRATION(1.0.1): profile step 1 (boat safe zone).
        // Only the keys the migration needs from the raw file - ProfileSettingsData no longer has
        // allowRedeemsOnBoats, so it's silently dropped by the normal (IgnoreUnmatchedProperties)
        // load and has to be read separately.
        private class LegacyModData
        {
            public LegacySettings settings;
        }

        // MIGRATION(1.0.1): profile step 1 (boat safe zone).
        private class LegacySettings
        {
            public bool? allowRedeemsOnBoats;
        }

        /// <summary>
        /// Upgrades <paramref name="data"/> (just deserialized from <paramref name="yaml"/>) in
        /// place, as far as it can now: to <see cref="CurrentVersion"/> once the steps at spawn can
        /// run, otherwise to <see cref="LastReadVersion"/>. Returns true if the version went up. Idempotent.
        /// <paramref name="source"/> (a file path, or what the text is) is only for the log.
        /// </summary>
        public static bool Migrate(ModData data, string yaml, string source)
        {
            if (data == null || data.version >= CurrentVersion)
                return false;

            int from = data.version;
            int reachable = SpawnStepsCanRun ? CurrentVersion : LastReadVersion;

            // MIGRATION(1.0.1): profile step 1, at read. v0 -> v1: new-UI settings/title changes.
            if (data.version < 1)
            {
                MigrateBoatSafezone(data, yaml, source);
                StripBakedTitlePrefix(data);
            }

            // MIGRATION(1.0.2): profile step 2, at read. v1 -> v2: ItemData.stackSize renamed to amount.
            if (data.version < 2)
                MigrateItemStackSize(data);

            // MIGRATION(1.0.3): profile step 3, v2 -> v3. The conditions part runs at read: it needs no prefabs, and
            // the editor must never show (and save over) a condition that is still in the old field. It runs again on
            // every read until the part at spawn has run too, which it can: it does nothing once the old fields are gone.
            if (data.version < 3)
                MigrateConditions(data, source);

            // MIGRATION(1.0.3): profile step 3, at spawn. v2 -> v3: "commandable" as it worked in 1.0.2.
            if (data.version < 3 && SpawnStepsCanRun)
                MigrateCommandable(data, CreatureHelper.IsCommandablePrefab);

            // A step at spawn is still open: the steps at read ran, the version stays where it was.
            if (reachable <= from)
                return false;

            Jotunn.Logger.LogWarning($"[WBTI] Migrated profile '{source}' from format v{from} to v{reachable}.");
            data.version = reachable;
            return true;
        }

        /// <summary>
        /// Called at every local player spawn (harmony/HudPatchesWBTI.cs); only the first one in a
        /// session does anything. From then on the steps at spawn run on every read. Runs them now on
        /// every profile on disk, then re-reads the active profile so the redeems in memory have them too.
        /// </summary>
        public static void OnLocalPlayerSpawned()
        {
            if (s_localPlayerSpawned)
                return;

            s_localPlayerSpawned = true;

            MigrateAllProfilesOnDisk();
            RedeemHelper.Reload();
        }

        /// <summary>
        /// The version a save of <paramref name="path"/> writes. Once the steps at spawn can run, every
        /// profile in memory has had them (see <see cref="OnLocalPlayerSpawned"/>), so it is
        /// <see cref="CurrentVersion"/>. Before that it is what the steps at read reach, or what the file
        /// already has when that is more, so a save never marks a step at spawn done that hasn't run.
        /// </summary>
        public static int VersionToSave(string path)
        {
            if (SpawnStepsCanRun)
                return CurrentVersion;

            return System.Math.Max(ReadVersionOnDisk(path), LastReadVersion);
        }

        private class VersionOnly
        {
            public int version;
        }

        private static int ReadVersionOnDisk(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    return 0;

                IDeserializer deserializer = new DeserializerBuilder()
                    .WithNamingConvention(CamelCaseNamingConvention.Instance)
                    .IgnoreUnmatchedProperties()
                    .Build();

                using (StreamReader reader = new StreamReader(path))
                    return deserializer.Deserialize<VersionOnly>(reader)?.version ?? 0;
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not read the version of '{path}': {e.Message}");
                return 0;
            }
        }

        // MIGRATION(1.0.3): profile step 3, conditions. Remove with the other MIGRATION(1.0.3) parts.
        /// <summary>
        /// Redeems and creatures (in redeems, surprise chest items and creature groups) stored their conditions as
        /// globalKeyAdd/globalKeyRemove; they are now unlockCondition/lockCondition, ids from
        /// <see cref="ProgressionConditions"/>. Each old value moves to the new field as that condition's id; a value
        /// that is no condition is dropped with a warning. The old fields are cleared, so the next save no longer
        /// writes them. Returns how many values were moved or dropped.
        /// </summary>
        internal static int MigrateConditions(ModData data, string source)
        {
            int changed = 0;

            foreach (RedeemData redeem in data.redeems ?? new List<RedeemData>())
            {
                if (redeem == null)
                    continue;

                string owner = $"redeem '{redeem.title}'";
                changed += MoveCondition(ref redeem.globalKeyAdd, ref redeem.unlockCondition, source, owner);
                changed += MoveCondition(ref redeem.globalKeyRemove, ref redeem.lockCondition, source, owner);

                changed += MigrateConditions(redeem.creatureData?.list, source, owner);

                foreach (SurpriseChestSpawnData entry in redeem.chestData?.items ?? new List<SurpriseChestSpawnData>())
                    changed += MigrateConditions(entry?.creatureData, source, owner);
            }

            foreach (CreatureGroupData group in data.creatureGroups ?? new List<CreatureGroupData>())
                changed += MigrateConditions(group?.list, source, $"creature group '{group?.group}'");

            return changed;
        }

        // MIGRATION(1.0.3): profile step 3, conditions.
        private static int MigrateConditions(List<CreatureData> creatures, string source, string owner)
        {
            int changed = 0;

            foreach (CreatureData creature in creatures ?? new List<CreatureData>())
            {
                if (creature == null)
                    continue;

                string creatureOwner = $"{owner}, creature '{creature.prefabName}'";
                changed += MoveCondition(ref creature.globalKeyAdd, ref creature.unlockCondition, source, creatureOwner);
                changed += MoveCondition(ref creature.globalKeyRemove, ref creature.lockCondition, source, creatureOwner);
            }

            return changed;
        }

        // MIGRATION(1.0.3): profile step 3, conditions. Moves one old value (null = none was read) into its new field.
        private static int MoveCondition(ref string oldValue, ref string newValue, string source, string owner)
        {
            if (oldValue == null)
                return 0;

            string value = oldValue;
            oldValue = null;

            if (value == "")
                return 1;

            ProgressionCondition condition = ProgressionConditions.Find(value);

            if (condition == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Profile '{source}', {owner}: condition '{value}' is not a known condition, it was removed.");
                return 1;
            }

            newValue = condition.Id;
            return 1;
        }

        // MIGRATION(1.0.3): profile step 3, "commandable". Remove with the other MIGRATION(1.0.3) parts.
        /// <summary>
        /// Every creature in the profile gets the "commandable" it had in 1.0.2 (see
        /// <see cref="CreatureHelper.ApplyOldCommandable"/>). Returns how many changed.
        /// </summary>
        internal static int MigrateCommandable(ModData data, System.Func<string, bool> isCommandablePrefab)
        {
            int changed = 0;

            foreach (RedeemData redeem in data.redeems ?? new List<RedeemData>())
            {
                changed += ApplyOldCommandable(redeem?.creatureData?.list, isCommandablePrefab);

                foreach (SurpriseChestSpawnData entry in redeem?.chestData?.items ?? new List<SurpriseChestSpawnData>())
                    changed += ApplyOldCommandable(entry?.creatureData, isCommandablePrefab);
            }

            foreach (CreatureGroupData group in data.creatureGroups ?? new List<CreatureGroupData>())
                changed += ApplyOldCommandable(group?.list, isCommandablePrefab);

            return changed;
        }

        // MIGRATION(1.0.3): profile step 3, "commandable".
        private static int ApplyOldCommandable(List<CreatureData> creatures, System.Func<string, bool> isCommandablePrefab)
        {
            int changed = 0;

            foreach (CreatureData creature in creatures ?? new List<CreatureData>())
            {
                if (CreatureHelper.ApplyOldCommandable(creature, creature?.prefabName, isCommandablePrefab))
                    changed++;
            }

            return changed;
        }

        // MIGRATION(1.0.2): profile step 2.
        /// <summary>
        /// Surprise chest item entries used to store their count as "stackSize"; it is now "amount".
        /// ItemData still deserializes the old key into its legacy stackSize field, which is carried
        /// over here and cleared so the next save writes only the new key.
        /// </summary>
        private static void MigrateItemStackSize(ModData data)
        {
            if (data.redeems == null)
                return;

            foreach (RedeemData redeem in data.redeems)
            {
                if (redeem.chestData?.items == null)
                    continue;

                foreach (SurpriseChestSpawnData entry in redeem.chestData.items)
                {
                    ItemData item = entry?.itemData;
                    if (item?.stackSize == null)
                        continue;

                    item.amount = item.stackSize.Value;
                    item.stackSize = null;
                }
            }
        }

        // MIGRATION(1.0.1): profile step 1.
        /// <summary>
        /// allowRedeemsOnBoats (true = redeems work on boats) was replaced by safezoneBoats
        /// (true = boats act as a safezone), so the value is inverted. A profile that never set the
        /// old key already gets the equivalent default (allow = true, safezoneBoats = false).
        /// </summary>
        private static void MigrateBoatSafezone(ModData data, string yaml, string source)
        {
            if (data.settings == null)
                return;

            bool? allowOnBoats = ReadLegacySettings(yaml, source)?.allowRedeemsOnBoats;
            if (allowOnBoats.HasValue)
                data.settings.safezoneBoats = !allowOnBoats.Value;
        }

        // MIGRATION(1.0.1): profile step 1.
        /// <summary>
        /// Redeem titles used to be stored with the "WBTI " prefix baked in; RedeemData.title is now
        /// prefix-free and RedeemManager.GetFullTitle() re-adds the profile's prefix wherever the
        /// Twitch-facing title is needed, so the Twitch reward title stays identical. A title is left
        /// alone if stripping would empty it or collide with another redeem's title.
        /// </summary>
        private static void StripBakedTitlePrefix(ModData data)
        {
            string prefix = (data.settings ?? new ProfileSettingsData()).redeemTitlePrefix;
            if (string.IsNullOrEmpty(prefix) || data.redeems == null)
                return;

            string prefixWithSpace = prefix + " ";
            HashSet<string> titles = new HashSet<string>();
            foreach (RedeemData redeem in data.redeems)
                titles.Add(redeem.title);

            foreach (RedeemData redeem in data.redeems)
            {
                if (redeem.title == null || !redeem.title.StartsWith(prefixWithSpace))
                    continue;

                string stripped = redeem.title.Substring(prefixWithSpace.Length);
                if (string.IsNullOrWhiteSpace(stripped) || titles.Contains(stripped))
                    continue;

                titles.Remove(redeem.title);
                titles.Add(stripped);
                redeem.title = stripped;
            }
        }

        // MIGRATION(1.0.1): profile step 1 (boat safe zone).
        // Reads the keys the current model no longer has from the same text the profile was read from.
        private static LegacySettings ReadLegacySettings(string yaml, string source)
        {
            try
            {
                IDeserializer deserializer = new DeserializerBuilder()
                    .WithNamingConvention(CamelCaseNamingConvention.Instance)
                    .IgnoreUnmatchedProperties()
                    .Build();

                using (StringReader reader = new StringReader(yaml ?? ""))
                    return deserializer.Deserialize<LegacyModData>(reader)?.settings;
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not read legacy settings keys from '{source}': {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// Persists the migration for every profile on disk (one-time, at startup), so profiles
        /// that are never opened - and therefore never re-saved - still end up in the current
        /// format. The pre-migration file is kept next to it as profile.yaml.premigration.bak.
        /// Read-only (locked built-in) profiles are skipped: they are restored from stock before
        /// every read.
        /// </summary>
        public static void MigrateAllProfilesOnDisk()
        {
            foreach (string profileName in ProfileManager.GetProfiles())
            {
                if (ProfileManager.IsReadOnlyProfile(profileName))
                    continue;

                string path = ProfileManager.GetRedeemPath(profileName);

                try
                {
                    if (!File.Exists(path))
                        continue;

                    ModData data = ExtraConfigHelper.ReadRedeemsConfig(path, out bool migrated);
                    if (!migrated)
                        continue;

                    string backupPath = path + ".premigration.bak";
                    if (!File.Exists(backupPath))
                        File.Copy(path, backupPath);

                    ExtraConfigHelper.WriteRedeemsConfig(path, data.settings, data.creatureGroups, data.redeems);
                }
                catch (System.Exception e)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Failed to migrate profile '{profileName}' on disk: {e}");
                }
            }
        }
    }
}
