using BepInEx;
using Jotunn.Entities;
using Jotunn.Managers;
using Jotunn.Utils;
using System.Reflection;

namespace ArmorStandPoses
{
    [BepInPlugin(PluginGUID, PluginName, PluginVersion)]
    [BepInDependency(Jotunn.Main.ModGuid)]
    [NetworkCompatibility(CompatibilityLevel.NotEnforced, VersionStrictness.Minor)]
    internal class ArmorStandPoses : BaseUnityPlugin
    {
        public const string PluginGUID = "DeathWizsh.ArmorStandPoses";
        public const string PluginName = "ArmorStandPoses";
        public const string PluginVersion = "0.0.1";

        private static readonly HarmonyLib.Harmony harmony = new HarmonyLib.Harmony(PluginGUID);

        public static CustomLocalization Localization = LocalizationManager.Instance.GetLocalization();

        private void Awake()
        {
            Localization.AddTranslation("armorstandposes_change_pose", "Change pose");

            harmony.PatchAll(Assembly.GetExecutingAssembly());
        }
    }
}
