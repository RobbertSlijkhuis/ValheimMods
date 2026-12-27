using System.IO;
using WizshBoneTwitchIntegration.Gui;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Per-profile equivalent of <see cref="RedeemHelper"/> for the "rules" settings
    /// (Chatting/Creatures/Indestructible/Redeems/Twitch Ward/HUD) that used to be global
    /// BepInEx <c>ConfigEntry&lt;T&gt;</c> values in <c>PluginConfig.cs</c>. General/Debug/
    /// Performance stay global and are untouched by this class. Settings live embedded in the
    /// active profile's profile.yaml (<see cref="ModData.settings"/>), alongside redeems and
    /// creatureGroups.
    /// </summary>
    internal static class ProfileSettingsHelper
    {
        public static ProfileSettingsData Current = new ProfileSettingsData();

        // progressionPerPlayer as last applied by ApplyToLiveComponents; null before the first apply.
        private static bool? s_appliedProgressionPerPlayer;

        // How long the ward waits after the last letter typed in its recipe, same as the redeem prefix
        // (TwitchCustomRewards.SetRewardsSoon).
        private const float WardRecipeDelaySeconds = 1.5f;

        private static UnityEngine.Coroutine s_delayedWardRecipe;

        /// <summary>
        /// Re-reads the active profile's profile.yaml and re-applies every live side effect
        /// that used to live in PluginConfig.cs's SettingChanged handlers. Called at startup,
        /// on every profile switch/rename/import/sync, and after every Rules tab edit - so all
        /// call sites are null-guarded since the relevant live components may not exist yet
        /// (e.g. at boot, before a world is loaded).
        /// </summary>
        public static bool Reload()
        {
            ModData data = ExtraConfigHelper.ReadRedeemsConfig();

            if (data == null)
            {
                Jotunn.Logger.LogError("Could not find profile redeems configuration for reload!");
                return false;
            }

            if (data.settings != null)
            {
                Current = data.settings;
            }
            // MIGRATION(1.0.0): settings.yaml into profile.yaml.
            else if (File.Exists(ProfileManager.GetActiveSettingsPath()))
            {
                // Pre-merge profile: settings still live in a standalone settings.yaml (this
                // profile's profile.yaml predates settings being embedded in it). Adopt the
                // legacy file's values once, then immediately fold them into profile.yaml via
                // Save() so every reload after this one takes the fast path above. The old
                // settings.yaml is left in place afterward - harmless, just unused.
                Jotunn.Logger.LogWarning($"[WBTI] Migrating legacy settings.yaml for profile '{ProfileManager.ActiveProfile}' into profile.yaml.");
                Current = ExtraConfigHelper.ReadSettingsConfig() ?? new ProfileSettingsData();
                Save();
            }
            else
            {
                Current = new ProfileSettingsData();
            }

            Current.redeemTitlePrefix = ClampPrefix(Current.redeemTitlePrefix);

            ApplyToLiveComponents();
            ApplyWardRecipe();
            return true;
        }

        public const int MaxPrefixLength = 6;

        private static string ClampPrefix(string prefix)
        {
            return !string.IsNullOrEmpty(prefix) && prefix.Length > MaxPrefixLength
                ? prefix.Substring(0, MaxPrefixLength)
                : prefix;
        }

        /// <summary>
        /// The Twitch title prefix of <paramref name="profileName"/> (null = the active profile).
        /// The active profile's comes from <see cref="Current"/>; any other profile's is read from
        /// its profile.yaml on disk (null/empty if the profile or its settings don't exist).
        /// </summary>
        public static string GetRedeemTitlePrefix(string profileName = null)
        {
            if (string.IsNullOrEmpty(profileName) || profileName == ProfileManager.ActiveProfile)
                return Current.redeemTitlePrefix;

            string path = ProfileManager.GetRedeemPath(profileName);
            if (!File.Exists(path))
                return null;

            return ClampPrefix(ExtraConfigHelper.ReadRedeemsConfig(path)?.settings?.redeemTitlePrefix);
        }

        /// <summary>
        /// Persists Current into the active profile's profile.yaml (read-modify-write, same
        /// backup-then-restore-on-failure shape as RedeemManager.Save/CreatureGroupsTab.Save) -
        /// fires on every single Rules tab field edit, so failures must never corrupt the file.
        /// </summary>
        public static void Save()
        {
            string path = ProfileManager.GetActiveRedeemPath();
            string backupPath = path + ".bak";

            try
            {
                if (File.Exists(path))
                    File.Copy(path, backupPath, overwrite: true);

                ModData data = ExtraConfigHelper.ReadRedeemsConfig(path) ?? new ModData();

                ExtraConfigHelper.WriteRedeemsConfig(path, Current, data.creatureGroups, data.redeems);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError($"Failed to save profile settings, restoring backup: {e}");

                if (File.Exists(backupPath))
                    File.Copy(backupPath, path, overwrite: true);
            }
        }

        /// <summary>
        /// Pushes the current in-memory settings into whichever live components already exist,
        /// mirroring what PluginConfig.cs's SettingChanged lambdas used to do per-field. Safe to
        /// call before a world is loaded (Game.instance null) or before the Twitch Ward prefab
        /// is registered - each push is skipped if its target isn't present yet.
        /// </summary>
        public static void ApplyToLiveComponents()
        {
            // A change of where kill conditions come from changes which redeems are offered (a Settings tab edit, a
            // profile switch, a sync). Not on the first apply: nothing has been offered by the old value yet.
            bool progressionSourceChanged = s_appliedProgressionPerPlayer.HasValue && s_appliedProgressionPerPlayer.Value != Current.progressionPerPlayer;
            s_appliedProgressionPerPlayer = Current.progressionPerPlayer;

            if (progressionSourceChanged)
                ProgressionHelper.NotifyChanged();

            TwitchChatting chatting = Game.instance?.gameObject.GetComponent<TwitchChatting>();
            if (chatting != null)
            {
                chatting.m_enabled = Current.chattingEnabled;
                chatting.DeserializeUserBlackList(Current.chattingBlackList);
                chatting.m_scanRadius = Current.chattingRadius;

                // Only the interval is baked into the running InvokeRepeating timer - enabled and
                // radius are read fresh on every scan, so anything else changing needs no restart.
                if (chatting.m_scanInterval != Current.chattingInterval)
                {
                    chatting.m_scanInterval = Current.chattingInterval;
                    chatting.InvokeRepeatingScan(TwitchChatting.RestartGracePeriod);
                }
            }

            WizshBoneGUI gui = Game.instance?.gameObject.GetComponent<WizshBoneGUI>();
            gui?.RepositionHUD();

            // safezoneTraders switches trader zones on and off (and safezoneBoats boat zones that have no
            // saved setting yet, see TwitchBuiltSettings), which the debug bounds outline should follow.
            ColliderBoundsHelper.Reevaluate();

            Piece piece = GetWardPiece();
            if (piece != null)
            {
                // PieceTable.UpdateAvailable skips pieces with m_enabled == false, so this hides the
                // ward from the Hammer menu the next time the player's available pieces refresh.
                bool wardEnabledChanged = piece.m_enabled != Current.wardEnabled;
                piece.m_enabled = Current.wardEnabled;

                if (wardEnabledChanged)
                    RefreshBuildMenu();
            }
        }

        private static Piece GetWardPiece()
        {
            UnityEngine.GameObject guardStone = Jotunn.Managers.PrefabManager.Instance?.GetPrefab("WBTI_guard_stone");
            return guardStone?.GetComponent<Piece>();
        }

        /// <summary>
        /// Gives the ward the recipe of the active profile, or the default one when that is invalid. The only place that
        /// does: it is registered with the default recipe (WizshBoneTwitchIntegration.SetupPieces). Called when a world is
        /// loaded, after a profile was (re)loaded, and when the recipe was changed (<see cref="ApplyWardRecipeSoon"/>).
        /// Does nothing before a world is loaded: the items of other mods may not exist yet.
        /// </summary>
        public static void ApplyWardRecipe()
        {
            if (ZNetScene.instance == null)
                return;

            Piece piece = GetWardPiece();
            if (piece == null)
                return;

            Piece.Requirement[] requirements = RecipeHelper.GetAsPieceRequirementArray(Current.wardRecipe, null, null, out string problem);

            if (requirements == null)
            {
                string defaultRecipe = new ProfileSettingsData().wardRecipe;
                Jotunn.Logger.LogWarning($"[WBTI] Twitch Ward recipe '{Current.wardRecipe}' is invalid ({problem}), using the default recipe '{defaultRecipe}'.");
                requirements = RecipeHelper.GetAsPieceRequirementArray(defaultRecipe, null, null, out _);
            }

            // Never null: that breaks the Hammer's build UI.
            if (requirements != null)
                piece.m_resources = requirements;
        }

        /// <summary>
        /// <see cref="ApplyWardRecipe"/> once typing in the recipe field has stopped. Uses the profile that is active by
        /// then.
        /// </summary>
        public static void ApplyWardRecipeSoon()
        {
            if (s_delayedWardRecipe != null)
                WizshBoneTwitchIntegration.Instance.StopCoroutine(s_delayedWardRecipe);

            s_delayedWardRecipe = WizshBoneTwitchIntegration.Instance.StartCoroutine(ApplyWardRecipeAfterDelay());
        }

        private static System.Collections.IEnumerator ApplyWardRecipeAfterDelay()
        {
            yield return new UnityEngine.WaitForSecondsRealtime(WardRecipeDelaySeconds);

            s_delayedWardRecipe = null;
            ApplyWardRecipe();
        }

        /// <summary>
        /// Makes a flipped Piece.m_enabled show up in the local player's Hammer menu right away.
        /// Vanilla only adds a piece to Player.m_knownRecipes (UpdateKnownRecipesList skips pieces
        /// with m_enabled == false) on spawn, on a new item or on a new crafting station, and only
        /// re-filters the build list (PieceTable.UpdateAvailable) when the Hammer is re-equipped or
        /// the category changes - so a ward that was disabled at spawn never became "known" and
        /// stayed hidden after being re-enabled. Both methods are private, hence AccessTools.
        /// </summary>
        private static void RefreshBuildMenu()
        {
            Player player = Player.m_localPlayer;
            if (player == null)
                return;

            HarmonyLib.AccessTools.Method(typeof(Player), "UpdateKnownRecipesList")?.Invoke(player, null);
            HarmonyLib.AccessTools.Method(typeof(Player), "UpdateAvailablePiecesList")?.Invoke(player, null);
        }
    }
}
