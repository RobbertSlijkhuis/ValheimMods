using BepInEx.Configuration;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Configs
{
    internal static class PluginConfig
    {
        // Chatting/Creatures/Indestructible/Redeems/Twitch Ward/HUD moved to per-profile
        // settings (profiles/<name>/profile.yaml's "settings:" key, see
        // ProfileSettingsHelper/ProfileSettingsData).

        public static string sectionKeybinds = "Keybinds";
        public static string sectionDebug = "Debug";
        public static string sectionPerformance = "Performance";
        public static string sectionLootCrates = "Loot crates";

        public static ConfigEntry<KeyboardShortcut> configWizshBoneWindow;

        // Debug
        public static ConfigEntry<bool> configShowSafeZoneDebug;

        // Performance
        public static ConfigEntry<int> configShipIdlePhysicsThrottle;

        // Loot crates (LootCrateHelper reads these live)
        public static ConfigEntry<int> configLootCrateStartLimit;
        public static ConfigEntry<int> configLootCrateStopLimit;
        public static ConfigEntry<float> configLootCrateRange;
        public static ConfigEntry<float> configLootCrateItemAge;
        public static ConfigEntry<float> configLootCrateInterval;
        public static ConfigEntry<int> configLootCrateMinItems;
        public static ConfigEntry<int> configLootCrateWidth;
        public static ConfigEntry<int> configLootCrateHeight;

        // Other
        private static int entryCount = 1000;

        public static void Init()
        {
            InitGeneralConfig();
            InitLootCrateConfig();
        }

        private static void InitLootCrateConfig()
        {
            configLootCrateStartLimit = BindLootCrate("Start limit", 200, 10, 2000,
                "With more loose items than this on the ground around you, they are collected into loot crates.");
            configLootCrateStopLimit = BindLootCrate("Stop limit", 100, 0, 2000,
                "Collecting stops once fewer loose items than this are left. Never higher than the start limit.");
            configLootCrateRange = BindLootCrate("Range", 25f, 1f, 50f,
                "How far from the busiest spot, in meters, a crate collects items.");
            configLootCrateItemAge = BindLootCrate("Item age", 30f, 0f, 600f,
                "Items that dropped less than this many seconds ago are left alone.");
            configLootCrateInterval = BindLootCrate("Check interval", 5f, 1f, 60f,
                "Seconds between checks. Each check spawns one crate at most.");
            configLootCrateMinItems = BindLootCrate("Minimum items per crate", 10, 1, 200,
                "A crate only spawns where at least this many items can be collected.");
            configLootCrateWidth = BindLootCrate("Crate width", 8, 1, 8,
                "Slots per row of a new crate. Existing crates keep their size.");
            configLootCrateHeight = BindLootCrate("Crate height", 4, 1, 30,
                "Rows of a new crate. Existing crates keep their size.");
        }

        private static ConfigEntry<T> BindLootCrate<T>(string key, T defaultValue, T min, T max, string description) where T : System.IComparable
        {
            return WizshBoneTwitchIntegration.Instance.Config.Bind(sectionLootCrates, key, defaultValue,
                new ConfigDescription(description, new AcceptableValueRange<T>(min, max),
                new ConfigurationManagerAttributes { IsAdminOnly = false, Order = HandleOrder() }));
        }

        public static void InitGeneralConfig()
        {
            configWizshBoneWindow = WizshBoneTwitchIntegration.Instance.Config.Bind(sectionKeybinds, "Open WizshBone window", new KeyboardShortcut(KeyCode.F3),
                new ConfigDescription("WizshBone Twitch Integration UI", null,
                new ConfigurationManagerAttributes { IsAdminOnly = false, Order = HandleOrder() }));


            configShowSafeZoneDebug = WizshBoneTwitchIntegration.Instance.Config.Bind(sectionDebug, "Show safezone bounds", false,
                new ConfigDescription("Shows the bounds of active safezones (ships, wards, traders), weather zones and timed terrain edits in-game as a wireframe outline, and the time left on timed redeem objects (boats, weather zones, ...) as a floating countdown", null,
                new ConfigurationManagerAttributes { IsAdminOnly = false, Order = HandleOrder() }));
            configShowSafeZoneDebug.SettingChanged += (obj, attr) =>
            {
                ColliderBoundsHelper.Reevaluate();
                RedeemTimerHelper.SetVisible(configShowSafeZoneDebug.Value);
            };


            configShipIdlePhysicsThrottle = WizshBoneTwitchIntegration.Instance.Config.Bind(sectionPerformance, "Idle boat physics throttle", 4,
                new ConfigDescription("Redeem-spawned boats with nobody at the helm only run their full buoyancy physics every Nth physics tick instead of every tick (e.g. 4 = ~12.5Hz instead of 50Hz). Reduces the performance cost of large boat piles (e.g. Boatpocalypse). Set to 1 to run them every tick. Boats on land don't run it at all, whatever this setting is. Boats being actively steered always run at full rate regardless of this setting.", null,
                new ConfigurationManagerAttributes { IsAdminOnly = false, Order = HandleOrder() }));
        }

        private static int HandleOrder()
        {
            entryCount = entryCount - 1;
            return entryCount < 0 ? 0 : entryCount;
        }
    }
}
