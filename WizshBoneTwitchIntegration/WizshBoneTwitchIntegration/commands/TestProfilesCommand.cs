using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jotunn.Entities;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// Automated self-test of every Profiles-tab flow (create/select/copy/export/import/
    /// rename/delete + guard rails), run entirely against disposable "__wbti_p_*" profiles
    /// created by the test itself. Never reads, writes, or assumes anything about the player's
    /// real profiles - the only real-world value touched is the active profile's *name*,
    /// captured once at the start and restored at the end. Safe to run repeatedly.
    /// </summary>
    internal class TestProfilesCommand : ConsoleCommand
    {
        public override string Name => "WBTITestProfiles";
        public override string Help => "Runs an automated self-test of profile create/select/copy/export/import/rename/delete flows against disposable test profiles only. Usage: WBTITestProfiles [--keep] - pass --keep to leave the test profiles on disk afterward for inspection instead of deleting them.";

        // Not just "__wbti_" - that would also match (and get cleaned up by) other WBTITest*
        // commands' own "__wbti_<letter>_..." profiles, e.g. TestRedeemsCommand's "__wbti_r_*".
        // Every self-test command should use its own non-overlapping "__wbti_<letter>_" prefix so
        // none of them can ever sweep up another's profiles. Kept this short on purpose: profile
        // names are capped at ProfileManager.MaxProfileNameLength (21) including the prefix.
        private const string Prefix = "__wbti_p_";

        private static readonly List<string> m_testProfiles = new List<string>();
        private static SelfTestReport m_report;

        public override void Run(string[] args)
        {
            m_report = new SelfTestReport("WBTI");
            m_report.LogHeader("Profile");

            if (m_report.RefuseWhileRedeemsLive("Profile"))
                return;
            m_testProfiles.Clear();

            bool keepProfiles = args.Any(a => a.Equals("--keep", StringComparison.OrdinalIgnoreCase));

            string originalActive = ProfileManager.ActiveProfile;
            CleanupLeftoverTestProfiles(originalActive);

            try
            {
                RunScenarios(originalActive, keepProfiles);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] Profile self-test threw before finishing: {e}");
            }
            finally
            {
                // Safety net only - the Delete scenario (last in RunScenarios) already restores
                // the active profile and deletes every test profile on a normal pass. This only
                // does anything if an earlier scenario threw before Delete got to run.
                ProfileManager.SelectProfile(originalActive);
                if (!keepProfiles)
                {
                    foreach (string name in m_testProfiles.ToList())
                    {
                        if (ProfileManager.ProfileExists(name))
                            ProfileManager.DeleteProfile(name);
                    }
                }
            }

            m_report.LogSummary("Profile");
        }

        private void RunScenarios(string originalActive, bool keepProfiles)
        {
            // 1. Create
            string createName = NewTestName("create");
            m_report.Check(ProfileManager.CreateProfile(createName, out _), "Create: fresh name succeeds");
            Track(createName);
            m_report.Check(!ProfileManager.CreateProfile(createName, out _), "Create: duplicate name rejected");
            m_report.Check(File.Exists(ProfileManager.GetRedeemPath(createName)), "Create: profile.yaml written");
            m_report.Check(
                ExtraConfigHelper.ReadRedeemsConfig(ProfileManager.GetRedeemPath(createName))?.settings == null,
                "Create: no settings block written (ProfileSettingsHelper falls back to defaults)");
            string invalidCreateName = Prefix + "invalid_" + Path.GetInvalidFileNameChars()[0];
            m_report.Check(!ProfileManager.CreateProfile(invalidCreateName, out _), "Create: invalid name rejected");

            // 2. GetUniqueProfileName
            string uniqueBase = NewTestName("uq");
            string firstSuggestion = ProfileManager.GetUniqueProfileName(uniqueBase);
            m_report.Check(firstSuggestion == $"{uniqueBase} - copy 1", "GetUniqueProfileName: first suggestion is '- copy 1'");
            m_report.Check(ProfileManager.CreateProfile(firstSuggestion, out _), "GetUniqueProfileName: create suggested copy");
            Track(firstSuggestion);
            string secondSuggestion = ProfileManager.GetUniqueProfileName(uniqueBase);
            m_report.Check(secondSuggestion == $"{uniqueBase} - copy 2", "GetUniqueProfileName: second suggestion increments");

            // 3. Select a dedicated test profile as active - every "active profile" scenario
            // below operates on this (or another test profile), never a real one.
            string source = NewTestName("src");
            m_report.Check(ProfileManager.CreateProfile(source, out _), "Select: create source profile");
            Track(source);
            m_report.Check(ProfileManager.SelectProfile(source), "Select: source profile becomes active");
            m_report.Check(ProfileManager.ActiveProfile == source, "Select: ActiveProfile reflects source");

            // Give this profile a distinguishing, non-default setting so later copy/export/
            // import checks can verify settings actually travel with profile.yaml instead of
            // just being structurally present.
            const int SourceClaimDuration = 12345;
            ProfileSettingsHelper.Current.chattingClaimDuration = SourceClaimDuration;
            ProfileSettingsHelper.Save();

            // 4. Copy
            string copyTarget = NewTestName("copy_target");
            m_report.Check(ProfileManager.CopyProfileTo(copyTarget, out _), "Copy: creates new profile");
            Track(copyTarget);
            m_report.Check(
                File.ReadAllText(ProfileManager.GetRedeemPath(copyTarget)) == File.ReadAllText(ProfileManager.GetActiveRedeemPath()),
                "Copy: file (redeems + settings) matches source");
            m_report.Check(!ProfileManager.CopyProfileTo(copyTarget, out _), "Copy: existing target name rejected");

            // 5. Export
            string exportPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.yaml");
            m_report.Check(ProfileManager.ExportProfile(exportPath), "Export: writes to temp path");
            m_report.Check(
                File.Exists(exportPath) && File.ReadAllText(exportPath) == File.ReadAllText(ProfileManager.GetActiveRedeemPath()),
                "Export: content matches active profile");
            m_report.Check(
                ExtraConfigHelper.ReadRedeemsConfig(exportPath)?.settings?.chattingClaimDuration == SourceClaimDuration,
                "Export: settings travel with the file");

            // 5b. Copy/Export of a profile that is NOT active - the row actions act on their own
            // profile, never the active one. The profile gets its own distinguishing setting so a
            // wrongly-picked active source would show up as a content mismatch.
            const int OtherClaimDuration = 54321;
            string otherSource = NewTestName("other_src");
            m_report.Check(ProfileManager.CreateProfile(otherSource, out _), "Non-active source: create profile");
            Track(otherSource);
            ExtraConfigHelper.WriteRedeemsConfig(
                ProfileManager.GetRedeemPath(otherSource),
                new ProfileSettingsData { chattingClaimDuration = OtherClaimDuration },
                null,
                new List<RedeemData>());

            string otherCopy = NewTestName("other_copy");
            m_report.Check(ProfileManager.CopyProfileTo(otherCopy, out _, otherSource), "Non-active source: copy succeeds");
            Track(otherCopy);
            m_report.Check(
                File.ReadAllText(ProfileManager.GetRedeemPath(otherCopy)) == File.ReadAllText(ProfileManager.GetRedeemPath(otherSource))
                    && File.ReadAllText(ProfileManager.GetRedeemPath(otherCopy)) != File.ReadAllText(ProfileManager.GetActiveRedeemPath()),
                "Non-active source: copy matches the given profile, not the active one");
            m_report.Check(!ProfileManager.CopyProfileTo(otherCopy, out _, otherSource), "Non-active source: existing target name rejected");
            m_report.Check(!ProfileManager.CopyProfileTo(NewTestName("other_nope"), out _, NewTestName("nope")), "Non-active source: missing source profile rejected");

            string otherExportPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.yaml");
            m_report.Check(ProfileManager.ExportProfile(otherExportPath, otherSource), "Non-active source: export succeeds");
            m_report.Check(
                ExtraConfigHelper.ReadRedeemsConfig(otherExportPath)?.settings?.chattingClaimDuration == OtherClaimDuration,
                "Non-active source: export holds the given profile's data, not the active one's");
            File.Delete(otherExportPath);

            // 6. Import - brand-new profile
            string importNewName = NewTestName("import_new");
            bool importedNew = ProfileManager.ImportProfileTo(exportPath, importNewName, out bool createdNew, out _);
            m_report.Check(importedNew && createdNew, "Import (new): creates a new profile");
            Track(importNewName);
            m_report.Check(
                ExtraConfigHelper.ReadRedeemsConfig(ProfileManager.GetRedeemPath(importNewName))?.settings?.chattingClaimDuration == SourceClaimDuration,
                "Import (new): settings carried over from imported file");

            // 7. Import - overwrite an existing, non-active profile
            string overwriteTarget = NewTestName("import_over");
            m_report.Check(ProfileManager.CreateProfile(overwriteTarget, out _), "Import (overwrite): create target profile");
            Track(overwriteTarget);
            bool importedOver = ProfileManager.ImportProfileTo(exportPath, overwriteTarget, out bool createdOver, out _);
            m_report.Check(importedOver && !createdOver, "Import (overwrite): updates existing profile, not created");
            m_report.Check(
                File.ReadAllText(ProfileManager.GetRedeemPath(overwriteTarget)) == File.ReadAllText(exportPath),
                "Import (overwrite): profile.yaml replaced with imported file");
            m_report.Check(
                ExtraConfigHelper.ReadRedeemsConfig(ProfileManager.GetRedeemPath(overwriteTarget))?.settings?.chattingClaimDuration == SourceClaimDuration,
                "Import (overwrite): settings replaced with imported file's settings");

            // 7b. Import into the currently-active test profile triggers a reload
            bool importedActive = ProfileManager.ImportProfileTo(exportPath, source, out _, out _);
            ModData reloadedActive = ExtraConfigHelper.ReadRedeemsConfig(ProfileManager.GetRedeemPath(source));
            m_report.Check(importedActive, "Import (overwrite, active): reports success");
            m_report.Check(
                RedeemHelper.redeems?.Count == (reloadedActive?.redeems?.Count ?? -1),
                "Import (overwrite, active): RedeemHelper reflects the reload");

            // 8. Backups (SYNC_ISSUES.md decision 8): an import over a profile backs up the version it replaced, a new
            // profile gets none.
            List<ProfileBackupEntry> overBackups = ProfileBackupHelper.Read(overwriteTarget);
            m_report.Check(
                overBackups.Count == 1 && overBackups[0].source == ProfileBackupHelper.SourceImport && overBackups[0].from == Path.GetFileName(exportPath),
                "Backups: import over a profile adds one, with source Import and the file name");
            m_report.Check(!ProfileBackupHelper.HasBackups(importNewName), "Backups: import as a new profile adds none");
            TestBackups();
            TestCompareRedeems();

            // 9. ResolveImportProfileName (pure string logic, no filesystem involved)
            m_report.Check(ProfileManager.ResolveImportProfileName("myprofile (1).yaml") == "myprofile", "ResolveImportProfileName: strips '(1)' suffix");
            m_report.Check(ProfileManager.ResolveImportProfileName("myprofile_redeems.yaml") == "myprofile", "ResolveImportProfileName: strips '_redeems' stem");
            m_report.Check(ProfileManager.ResolveImportProfileName("myprofile_redeems (2).yaml") == "myprofile", "ResolveImportProfileName: strips both");

            // 10. Select/Reload between test profiles
            m_report.Check(ProfileManager.SelectProfile(copyTarget), "Select/Reload: switch to copyTarget");
            ModData copyRedeems = ExtraConfigHelper.ReadRedeemsConfig(ProfileManager.GetRedeemPath(copyTarget));
            m_report.Check(
                RedeemHelper.redeems?.Count == (copyRedeems?.redeems?.Count ?? -1),
                "Select/Reload: RedeemHelper reflects copyTarget");
            m_report.Check(
                ProfileSettingsHelper.Current.chattingClaimDuration == SourceClaimDuration,
                "Select/Reload: ProfileSettingsHelper reflects copyTarget's settings");
            m_report.Check(ProfileManager.SelectProfile(source), "Select/Reload: switch back to source");

            // 10b. ActiveProfileDataReplaced fires exactly when the active profile's data is replaced
            // (it is what closes an open redeem editor) and never for a non-active profile.
            var replacements = new List<ProfileManager.ActiveProfileChange>();
            Action<ProfileManager.ActiveProfileChange> recordReplacement = replacements.Add;
            ProfileManager.ActiveProfileDataReplaced += recordReplacement;
            try
            {
                ProfileManager.SelectProfile(copyTarget);
                m_report.Check(replacements.SequenceEqual(new[] { ProfileManager.ActiveProfileChange.Switch }), "Event: switching profile raises Switch");

                ProfileManager.ImportProfileTo(exportPath, overwriteTarget, out _, out _);
                m_report.Check(replacements.Count == 1, "Event: importing into a non-active profile raises nothing");

                ProfileManager.ImportProfileTo(exportPath, copyTarget, out _, out _);
                m_report.Check(
                    replacements.Count == 2 && replacements[1] == ProfileManager.ActiveProfileChange.Import,
                    "Event: importing over the active profile raises Import");

                // Windows ignores capitals in folder names: the same profile typed in other capitals is still the active one.
                ProfileManager.ImportProfileTo(exportPath, copyTarget.ToUpperInvariant(), out bool createdUpper, out _);
                m_report.Check(
                    !createdUpper && replacements.Count == 3 && replacements[2] == ProfileManager.ActiveProfileChange.Import,
                    "Event: importing over the active profile in other capitals raises Import too");
                m_report.Check(
                    ProfileManager.GetExistingProfileName(copyTarget.ToUpperInvariant()) == copyTarget,
                    "GetExistingProfileName: other capitals give the existing folder's name");
            }
            finally
            {
                ProfileManager.ActiveProfileDataReplaced -= recordReplacement;
            }
            m_report.Check(ProfileManager.SelectProfile(source), "Event: switch back to source");

            // MIGRATION(1.0.0): redeems.yaml -> profile.yaml.
            // 11. Legacy redeems.yaml -> profile.yaml filename migration - a profile still on the
            // old filename should have it renamed transparently the first time its path is
            // resolved, no matter which caller triggers the resolve.
            string filenameLegacyName = NewTestName("fname_legacy");
            m_report.Check(ProfileManager.CreateProfile(filenameLegacyName, out _), "Filename migration: create profile");
            Track(filenameLegacyName);
            string newPath = ProfileManager.GetRedeemPath(filenameLegacyName);
            string oldPath = newPath.Replace("profile.yaml", "redeems.yaml");
            File.Move(newPath, oldPath);
            m_report.Check(
                !File.Exists(newPath) && File.Exists(oldPath),
                "Filename migration: simulated legacy redeems.yaml in place");
            string resolvedPath = ProfileManager.GetRedeemPath(filenameLegacyName);
            m_report.Check(
                resolvedPath == newPath && File.Exists(newPath) && !File.Exists(oldPath),
                "Filename migration: GetRedeemPath renames redeems.yaml to profile.yaml on resolve");

            // MIGRATION(1.0.0): settings.yaml into profile.yaml.
            // 12. Legacy settings.yaml migration - a profile from the old two-file scheme
            // (profile.yaml with no "settings:" key + a standalone settings.yaml) should adopt
            // the standalone file's values on first Reload, then fold them into profile.yaml so
            // every later Reload takes the merged-file fast path.
            string legacyName = NewTestName("legacy");
            m_report.Check(ProfileManager.CreateProfile(legacyName, out _), "Legacy: create profile");
            Track(legacyName);
            const float LegacyCullingRange = 999f;
            var legacySettings = new ProfileSettingsData { chattingCullingRange = LegacyCullingRange };
            ExtraConfigHelper.WriteSettingsConfig(ProfileManager.GetSettingsPath(legacyName), legacySettings);
            m_report.Check(
                ExtraConfigHelper.ReadRedeemsConfig(ProfileManager.GetRedeemPath(legacyName))?.settings == null,
                "Legacy: profile.yaml has no settings block yet");
            m_report.Check(ProfileManager.SelectProfile(legacyName), "Legacy: select migrates on Reload");
            m_report.Check(
                ProfileSettingsHelper.Current.chattingCullingRange == LegacyCullingRange,
                "Legacy: adopted values from standalone settings.yaml");
            m_report.Check(
                ExtraConfigHelper.ReadRedeemsConfig(ProfileManager.GetRedeemPath(legacyName))?.settings?.chattingCullingRange == LegacyCullingRange,
                "Legacy: values folded into profile.yaml after migration");
            m_report.Check(ProfileManager.SelectProfile(source), "Legacy: switch back to source");

            // MIGRATION(1.0.3): 12b. Profile step 3, "commandable" as it worked in 1.0.2.
            TestCommandableMigration();

            // MIGRATION(1.0.3): 12c. Profile step 3, globalKeyAdd/globalKeyRemove into unlockCondition/lockCondition.
            TestConditionsMigration();

            // 13. Rename
            string renameTarget = NewTestName("ren");
            m_report.Check(ProfileManager.CreateProfile(renameTarget, out _), "Rename: create target profile");
            Track(renameTarget);
            string renameTargetNew = renameTarget + "_renamed";
            m_report.Check(ProfileManager.RenameProfile(renameTarget, renameTargetNew, out _), "Rename: non-active rename succeeds");
            Replace(renameTarget, renameTargetNew);
            m_report.Check(
                !ProfileManager.ProfileExists(renameTarget) && ProfileManager.ProfileExists(renameTargetNew),
                "Rename: folder actually renamed on disk");

            m_report.Check(!ProfileManager.RenameProfile(renameTargetNew, copyTarget, out _), "Rename: colliding name rejected");

            string sourceRenamed = source + "_renamed";
            m_report.Check(ProfileManager.RenameProfile(source, sourceRenamed, out _), "Rename: active profile rename succeeds");
            m_report.Check(ProfileManager.ActiveProfile == sourceRenamed, "Rename: ActiveProfile updated after renaming the active profile");
            Replace(source, sourceRenamed);
            source = sourceRenamed;

            // 14. Delete - last on purpose: doubles as the run's actual teardown (unless --keep).
            TestDelete(originalActive, keepProfiles);
        }

        /// <summary>
        /// At most <see cref="ProfileBackupHelper.MaxBackups"/>, newest first; a restore puts the version back and adds
        /// no backup itself. Each version has one redeem titled with its number, so they can be told apart.
        /// </summary>
        private void TestBackups()
        {
            string name = NewTestName("bk");
            m_report.Check(ProfileManager.CreateProfile(name, out _), "Backups: create profile");
            Track(name);
            string path = ProfileManager.GetRedeemPath(name);

            const int Versions = ProfileBackupHelper.MaxBackups + 2;
            for (int i = 1; i <= Versions; i++)
            {
                ExtraConfigHelper.WriteRedeemsConfig(path, null, null, new List<RedeemData> { new RedeemData { title = "Version " + i } });
                ProfileBackupHelper.Add(name, ProfileBackupHelper.SourceSync, "Sender " + i);
            }

            List<ProfileBackupEntry> backups = ProfileBackupHelper.Read(name);
            m_report.Check(backups.Count == ProfileBackupHelper.MaxBackups, $"Backups: at most {ProfileBackupHelper.MaxBackups} are kept");
            m_report.Check(
                backups.Count > 0 && backups[0].from == "Sender " + Versions && backups[backups.Count - 1].from == "Sender " + (Versions - ProfileBackupHelper.MaxBackups + 1),
                "Backups: newest first, the oldest dropped");
            m_report.Check(backups.Count > 0 && backups[0].redeemCount == 1, "Backups: redeem count stored");

            // Restore the oldest kept one.
            int oldest = backups.Count - 1;
            m_report.Check(ProfileBackupHelper.Restore(name, backups[oldest], out string restoreError), "Backups: restore succeeds " + (restoreError ?? ""));
            m_report.Check(File.ReadAllText(path) == backups[oldest].yaml, "Backups: restore puts that version back");
            m_report.Check(ProfileBackupHelper.Read(name).Count == backups.Count, "Backups: a restore adds no backup");
            m_report.Check(!ProfileBackupHelper.Restore(name, null, out _), "Backups: no backup given is rejected");

            // The list as the Backups dialog showed it, then a sync adds a backup at the top (every row moves down):
            // the row's own backup is still the one put back.
            ProfileBackupEntry shownNewest = backups[0];
            ExtraConfigHelper.WriteRedeemsConfig(path, null, null, new List<RedeemData> { new RedeemData { title = "Arrived later" } });
            ProfileBackupHelper.Add(name, ProfileBackupHelper.SourceSync, "Later sender");
            ProfileBackupHelper.Restore(name, shownNewest, out _);
            m_report.Check(File.ReadAllText(path) == shownNewest.yaml, "Backups: restore puts back the shown backup, even after a new one was added");
            m_report.Check(!File.Exists(path + ".incoming"), "Backups: restore leaves no file next to the profile");

            // A replace that fails after the backup was made takes it back out again.
            string backupsBefore = File.ReadAllText(ProfileBackupHelper.GetPath(name));
            Action undoBackup = ProfileBackupHelper.Add(name, ProfileBackupHelper.SourceSync, "Undone");
            undoBackup();
            m_report.Check(File.ReadAllText(ProfileBackupHelper.GetPath(name)) == backupsBefore, "Backups: undo puts the list back as it was");

            // A backups file that can't be read is kept aside, never overwritten.
            string backupsPath = ProfileBackupHelper.GetPath(name);
            const string Damaged = "backups: [ this is not: valid";
            File.WriteAllText(backupsPath, Damaged);
            ProfileBackupHelper.Add(name, ProfileBackupHelper.SourceSync, "After damage");
            string[] aside = Directory.GetFiles(Path.GetDirectoryName(backupsPath), Path.GetFileName(backupsPath) + ".unreadable-*");
            m_report.Check(aside.Length == 1 && File.ReadAllText(aside[0]) == Damaged, "Backups: an unreadable file is kept aside unchanged");
            m_report.Check(ProfileBackupHelper.Read(name).Count == 1, "Backups: a new list is started next to it");
        }

        /// <summary>The sync offer dialog's added/removed redeems, compared by redeem id (not title).</summary>
        private void TestCompareRedeems()
        {
            string name = NewTestName("cmp");
            m_report.Check(ProfileManager.CreateProfile(name, out _), "Compare: create profile");
            Track(name);
            string path = ProfileManager.GetRedeemPath(name);

            var kept = new RedeemData { id = RedeemIdHelper.NewId(), title = "Kept" };
            var gone = new RedeemData { id = RedeemIdHelper.NewId(), title = "Gone" };
            ExtraConfigHelper.WriteRedeemsConfig(path, null, null, new List<RedeemData> { kept, gone });
            string ownYaml = File.ReadAllText(path);

            // The incoming version: "Kept" renamed, "Gone" removed, "New" added.
            var renamed = new RedeemData { id = kept.id, title = "Kept, renamed" };
            var added = new RedeemData { id = RedeemIdHelper.NewId(), title = "New" };
            string tempPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.yaml");
            ExtraConfigHelper.WriteRedeemsConfig(tempPath, null, null, new List<RedeemData> { renamed, added });
            var offer = new ProfileSyncHelper.SyncOffer { ProfileName = name, SenderName = "Test", Data = ExtraConfigHelper.ReadRedeemsConfigFromText(File.ReadAllText(tempPath)) };
            File.Delete(tempPath);

            ProfileSyncHelper.CompareRedeems(offer, out List<string> addedTitles, out List<string> removedTitles, out bool isNew, out int incomingCount);
            m_report.Check(!isNew && incomingCount == 2, "Compare: existing profile, two incoming redeems");
            m_report.Check(addedTitles.SequenceEqual(new[] { "New" }), "Compare: added by id");
            m_report.Check(removedTitles.SequenceEqual(new[] { "Gone" }), "Compare: removed by id, a rename is neither");

            var sameOffer = new ProfileSyncHelper.SyncOffer { ProfileName = name, SenderName = "Test", Data = ExtraConfigHelper.ReadRedeemsConfigFromText(ownYaml) };
            ProfileSyncHelper.CompareRedeems(sameOffer, out addedTitles, out removedTitles, out _, out _);
            m_report.Check(addedTitles.Count == 0 && removedTitles.Count == 0, "Compare: the same profile adds and removes nothing");

            var newOffer = new ProfileSyncHelper.SyncOffer { ProfileName = NewTestName("cmp_none"), SenderName = "Test", Data = ExtraConfigHelper.ReadRedeemsConfigFromText(ownYaml) };
            ProfileSyncHelper.CompareRedeems(newOffer, out _, out _, out bool isNewProfile, out _);
            m_report.Check(isNewProfile, "Compare: a profile this player doesn't have is new");
        }

        // MIGRATION(1.0.3): profile step 3, "commandable". Remove with the other MIGRATION(1.0.3) parts.
        /// <summary>
        /// The step itself with a made-up list of commandable prefabs ("TestPet"), then the whole read of a
        /// version 2 file with a friendly Wolf (the game makes wolves commandable). Run in a world: the step
        /// only runs after the first player spawn.
        /// </summary>
        private void TestCommandableMigration()
        {
            CreatureData NewCreature(string prefab, bool friendly, bool commandable) =>
                new CreatureData { prefabName = prefab, friendly = friendly, commandable = commandable };

            CreatureData friendlyPet = NewCreature("TestPet", true, false);
            CreatureData wildPet = NewCreature("TestPet", false, false);
            CreatureData friendlyOther = NewCreature("TestOther", true, false);
            CreatureData chestPet = NewCreature("TestPet", true, false);
            CreatureData groupPet = NewCreature("TestPet", true, false);

            var data = new ModData
            {
                redeems = new List<RedeemData>
                {
                    new RedeemData
                    {
                        title = "Commandable test",
                        creatureData = new SpawnCreatureData { list = new List<CreatureData> { friendlyPet, wildPet, friendlyOther } },
                        chestData = new SurpriseChestData
                        {
                            items = new List<SurpriseChestSpawnData> { new SurpriseChestSpawnData { creatureData = new List<CreatureData> { chestPet } } },
                        },
                    },
                },
                creatureGroups = new List<CreatureGroupData> { new CreatureGroupData { group = "test", list = new List<CreatureData> { groupPet } } },
            };

            System.Func<string, bool> isCommandable = prefab => prefab == "TestPet";

            m_report.Check(ProfileMigrationHelper.MigrateCommandable(data, isCommandable) == 3, "Commandable: three creatures changed");
            m_report.Check(friendlyPet.commandable && chestPet.commandable && groupPet.commandable, "Commandable: friendly commandable prefab turned on, in a redeem, a chest and a group");
            m_report.Check(!wildPet.commandable, "Commandable: a creature that isn't friendly is left alone");
            m_report.Check(!friendlyOther.commandable, "Commandable: a prefab the game doesn't make commandable is left alone");
            m_report.Check(ProfileMigrationHelper.MigrateCommandable(data, isCommandable) == 0, "Commandable: running it again changes nothing");

            string name = NewTestName("cmd");
            m_report.Check(ProfileManager.CreateProfile(name, out _), "Commandable: create profile");
            Track(name);
            string path = ProfileManager.GetRedeemPath(name);

            var redeem = new RedeemData
            {
                title = "Friendly wolf",
                type = RedeemType.SpawnCreature,
                creatureData = new SpawnCreatureData { list = new List<CreatureData> { NewCreature("Wolf", true, false) } },
            };
            ExtraConfigHelper.WriteRedeemsConfig(path, null, null, new List<RedeemData> { redeem });

            // Back to how a 1.0.2 profile starts.
            string[] lines = File.ReadAllLines(path);
            lines[0] = "version: 2";
            File.WriteAllLines(path, lines);

            ModData read = ExtraConfigHelper.ReadRedeemsConfig(path, out bool migrated);
            m_report.Check(migrated && read?.version == ProfileMigrationHelper.CurrentVersion, "Commandable: a version 2 file reads as version 3");
            m_report.Check(read?.redeems?[0]?.creatureData?.list?[0]?.commandable == true, "Commandable: its friendly Wolf is commandable after the read");
        }

        // MIGRATION(1.0.3): profile step 3, conditions. Remove with the other MIGRATION(1.0.3) parts.
        /// <summary>
        /// The step itself on a redeem, its creatures, a chest creature and a creature group: known keys move (in any
        /// case, saved as the condition's id), an unknown one is dropped, the old fields are cleared. Then the whole read
        /// of a version 2 file. Run in a world: the version only goes up after the first player spawn.
        /// </summary>
        private void TestConditionsMigration()
        {
            CreatureData redeemCreature = new CreatureData { prefabName = "Troll", globalKeyAdd = "killedtroll", globalKeyRemove = "" };
            CreatureData chestCreature = new CreatureData { prefabName = "Bat", globalKeyRemove = "Defeated_Bonemass" };
            CreatureData groupCreature = new CreatureData { prefabName = "Surtling", globalKeyAdd = "some_unknown_key" };
            CreatureData untouched = new CreatureData { prefabName = "Boar" };

            RedeemData redeem = new RedeemData
            {
                title = "Conditions test",
                globalKeyAdd = "defeated_eikthyr",
                globalKeyRemove = "defeated_gdking",
                creatureData = new SpawnCreatureData { list = new List<CreatureData> { redeemCreature, untouched } },
                chestData = new SurpriseChestData
                {
                    items = new List<SurpriseChestSpawnData> { new SurpriseChestSpawnData { creatureData = new List<CreatureData> { chestCreature } } },
                },
            };

            var data = new ModData
            {
                redeems = new List<RedeemData> { redeem },
                creatureGroups = new List<CreatureGroupData> { new CreatureGroupData { group = "test", list = new List<CreatureData> { groupCreature } } },
            };

            m_report.Check(ProfileMigrationHelper.MigrateConditions(data, "test") == 6, "Conditions: six old values moved or dropped");
            m_report.Check(redeem.unlockCondition == "defeated_eikthyr" && redeem.lockCondition == "defeated_gdking", "Conditions: a redeem's keys moved");
            // killedtroll was a world key condition in 1.0.2 and is no longer one: dropped like any unknown key.
            m_report.Check(redeemCreature.unlockCondition == "" && redeemCreature.lockCondition == "", "Conditions: a removed condition (killedtroll) is dropped, an empty one stays empty");
            m_report.Check(chestCreature.lockCondition == "defeated_bonemass", "Conditions: a chest creature's key moved, saved as the condition's id");
            m_report.Check(groupCreature.unlockCondition == "", "Conditions: an unknown key is dropped");
            m_report.Check(untouched.unlockCondition == "" && untouched.lockCondition == "", "Conditions: a creature without keys is left alone");
            m_report.Check(redeem.globalKeyAdd == null && redeem.globalKeyRemove == null && redeemCreature.globalKeyAdd == null
                && redeemCreature.globalKeyRemove == null && chestCreature.globalKeyRemove == null && groupCreature.globalKeyAdd == null,
                "Conditions: the old fields are cleared");
            m_report.Check(ProfileMigrationHelper.MigrateConditions(data, "test") == 0, "Conditions: running it again changes nothing");

            string name = NewTestName("cond");
            m_report.Check(ProfileManager.CreateProfile(name, out _), "Conditions: create profile");
            Track(name);
            string path = ProfileManager.GetRedeemPath(name);

            // The old field names are what a version 2 file has: the legacy fields are still written while they are set.
            var oldRedeem = new RedeemData { title = "Old conditions", type = RedeemType.Mist, globalKeyAdd = "defeated_dragon", globalKeyRemove = "defeated_goblinking" };
            ExtraConfigHelper.WriteRedeemsConfig(path, null, null, new List<RedeemData> { oldRedeem });

            string[] lines = File.ReadAllLines(path);
            lines[0] = "version: 2";
            File.WriteAllLines(path, lines);

            ModData read = ExtraConfigHelper.ReadRedeemsConfig(path, out bool migrated);
            RedeemData readRedeem = read?.redeems?[0];
            m_report.Check(migrated && read?.version == ProfileMigrationHelper.CurrentVersion, "Conditions: a version 2 file reads as the current version");
            m_report.Check(readRedeem?.unlockCondition == "defeated_dragon" && readRedeem?.lockCondition == "defeated_goblinking", "Conditions: its keys are the conditions after the read");
            m_report.Check(readRedeem?.globalKeyAdd == null && readRedeem?.globalKeyRemove == null, "Conditions: its old fields are gone after the read");
        }

        /// <summary>
        /// Asserts the "can't delete the active profile" guard rail once, restores the real
        /// active profile, then - unless <paramref name="keepProfiles"/> is set - deletes every
        /// test profile created during the run. This *is* the cleanup, not a rehearsal for one.
        /// </summary>
        private void TestDelete(string originalActive, bool keepProfiles)
        {
            string stillActive = ProfileManager.ActiveProfile;
            m_report.Check(!ProfileManager.DeleteProfile(stillActive), "Delete: cannot delete the active profile");

            m_report.Check(ProfileManager.SelectProfile(originalActive), "Delete: restore the real active profile");

            if (keepProfiles)
            {
                Jotunn.Logger.LogWarning(
                    $"[WBTI] --keep passed: leaving {m_testProfiles.Count} test profile(s) in place for inspection - delete them by hand (or rerun without --keep) when done.");
                return;
            }

            foreach (string name in m_testProfiles.ToList())
            {
                if (!ProfileManager.ProfileExists(name))
                    continue; // already gone (e.g. renamed away earlier)

                m_report.Check(ProfileManager.DeleteProfile(name), $"Delete: removes test profile '{name}'");
            }
        }

        // Fails loudly instead of letting ProfileManager.IsValidProfileName reject the name: a name
        // over the limit makes "Create succeeds" fail and "duplicate/invalid/missing is rejected"
        // pass for the wrong reason.
        private static string NewTestName(string suffix)
        {
            string name = Prefix + suffix;
            if (name.Length > ProfileManager.MaxProfileNameLength)
                throw new InvalidOperationException($"Test profile name '{name}' is longer than ProfileManager.MaxProfileNameLength ({ProfileManager.MaxProfileNameLength}) - shorten it.");

            return name;
        }

        private static void Track(string profileName) => m_testProfiles.Add(profileName);

        private static void Replace(string oldName, string newName)
        {
            int index = m_testProfiles.IndexOf(oldName);
            if (index >= 0)
                m_testProfiles[index] = newName;
            else
                m_testProfiles.Add(newName);
        }

        /// <summary>
        /// Best-effort removal of any "__wbti_p_*" profile left behind by a previous run that
        /// crashed before its own cleanup ran. Never touches a real profile.
        /// </summary>
        private static void CleanupLeftoverTestProfiles(string originalActive)
        {
            foreach (string name in ProfileManager.GetProfiles().Where(p => p.StartsWith(Prefix)).ToList())
            {
                if (name == originalActive)
                {
                    Jotunn.Logger.LogWarning(
                        $"[WBTI] Active profile '{name}' looks like leftover test residue from a previous run - leaving it as-is.");
                    continue;
                }

                ProfileManager.DeleteProfile(name);
            }
        }
    }
}
