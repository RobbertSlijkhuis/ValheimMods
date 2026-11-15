using BepInEx.Configuration;
using ModularMagic_Core.Types;
using ModularMagic_EarthStaffs.Helpers;
using ModularMagic_EarthStaffs.Models;
using System;

namespace ModularMagic_EarthStaffs.Configs
{
    internal static class PluginConfig
    {
        public static string staff0Name = "The Forest Flinger";
        // With ModularMagic_Food installed the Magical Mushroom replaces the Resin
        public static string staff0Recipe = OptionalModHelper.IsFoodInstalled
            ? $"Wood:20, LeatherScraps:6, Stone:10, {OptionalModHelper.FoodMagicalMushroom}:10"
            : "Wood:20, LeatherScraps:6, Stone:10, Resin:10";
        public static string staff0UpgradeRecipe = OptionalModHelper.IsFoodInstalled
            ? $"Wood:5, Stone:5, {OptionalModHelper.FoodMagicalMushroom}:4"
            : "Wood:5, Stone:5, Resin:4";
        public static StaffConfig staffEarth0 = new StaffConfig();

        public static string staff1Name = "Staff of Rocks";
        // With ModularMagic_Food installed the Gribsnow Mushroom replaces the Thistle
        public static string staff1Recipe = OptionalModHelper.IsFoodInstalled
            ? $"RoundLog:20, Stone:10, {OptionalModHelper.FoodGribSnowMushroom}:10, {MaterialType.EitrCrude}:12"
            : $"RoundLog:20, Stone:10, Thistle:10, {MaterialType.EitrCrude}:12";
        public static string staff1UpgradeRecipe = OptionalModHelper.IsFoodInstalled
            ? $"RoundLog:5, {OptionalModHelper.FoodGribSnowMushroom}:4, {MaterialType.EitrCrude}:4"
            : $"RoundLog:5, Stone:5, {MaterialType.EitrCrude}:4";
        public static StaffConfig staffEarth1 = new StaffConfig();

        public static string staff2Name = "Staff of the Avalanche";
        // With ModularMagic_Food installed the Pirced Mushroom replaces the Crystal
        public static string staff2Recipe = OptionalModHelper.IsFoodInstalled
            ? $"FineWood:20, Root:10, {OptionalModHelper.FoodPircedMushroom}:10, {MaterialType.EitrFine}:12"
            : $"FineWood:20, Root:10, Crystal:10, {MaterialType.EitrFine}:12";
        public static string staff2UpgradeRecipe = OptionalModHelper.IsFoodInstalled
            ? $"FineWood:5, {OptionalModHelper.FoodPircedMushroom}:4, {MaterialType.EitrFine}:4"
            : $"FineWood:5, Root:3, {MaterialType.EitrFine}:4";
        public static StaffConfig staffEarth2 = new StaffConfig();

        public static string staff3Name = "Oakrend the Earthcaller";
        public static string staff3Recipe = $"YggdrasilWood:20, Sap:10, MushroomMagecap:10, Eitr:12";
        public static string staff3UpgradeRecipe = "YggdrasilWood:5, MushroomMagecap:4, Eitr:4";
        public static StaffConfig staffEarth3 = new StaffConfig();

        public static string mainAttackConeName = "Main attack Cone";
        public static MainAttackConfig mainAttackCone = new MainAttackConfig();

        public static string secondaryAttackNovaName = "Secondary attack Nova";
        public static SecondaryAttackConfig secondaryAttackNova = new SecondaryAttackConfig();

        public static string secondaryAttackRainName = "Secondary attack Boulder";
        public static SecondaryAttackConfig secondaryAttackRain = new SecondaryAttackConfig();

        public static string secondaryAttackSummonName = "Secondary attack Roots";
        public static SecondaryAttackConfig secondaryAttackSummon = new SecondaryAttackConfig();

        public static ImbuementConfig imbuementConfig = new ImbuementConfig();

        private static ConfigFile Config => ModularMagic_EarthStaffs.Instance.Config;

        public static void Init()
        {
            InitStaffEarth0Config();
            InitStaffEarth1Config();
            InitStaffEarth2Config();
            InitStaffEarth3Config();

            InitMainAttackConeConfig();
            InitSecondaryAttackNovaConfig();
            InitSecondaryAttackRainConfig();
            InitSecondaryAttackSummonConfig();

            imbuementConfig.GenerateConfig(Config, new ImbuementConfigOptions() { secondaryAttackRunes = "Nova, Rain and Summon", attackSpeedAnimation = true });
        }

        private static void InitStaffEarth0Config()
        {
            try
            {
                StaffConfigOptions options = new EarthStaffConfigOptions(ModularMagic_EarthStaffs.prefabs.StaffEarth0, staff0Name, staff0Recipe, staff0UpgradeRecipe)
                {
                    description = "Held together by nothing but wishful thinking, this staff hurls whatever the forest has lying around. Mushrooms? Sure. Berrie bushes? Why not!",
                    craftingStation = "Workbench",
                    minStationLevel = 1,
                    damageBlunt = 17f,
                    damageBluntPerLevel = 2f,
                    damageSpirit = 3f,
                    damageSpiritPerLevel = 2f,
                    projectileVelocity = 15f,
                    projectileAccuracy = 2f,
                    blockArmor = 4,
                    deflectionForce = 20,
                    attackForce = 20,
                    useEitr = 10,
                };
                staffEarth0.GenerateConfig(Config, options);
            }
            catch (Exception error)
            {
                Jotunn.Logger.LogError("Could not initialise " + staff0Name  + " config: " + error);
            }
        }

        private static void InitStaffEarth1Config()
        {
            try
            {
                StaffConfigOptions options = new EarthStaffConfigOptions(ModularMagic_EarthStaffs.prefabs.StaffEarth1, staff1Name, staff1Recipe, staff1UpgradeRecipe)
                {
                    description = "The staff equivalent of shouting ‘rock!’ and hoping for the best! Chance for broken limbs: optimal",
                    craftingStation = "Workbench",
                    minStationLevel = 2,
                    damageBlunt = 12f,
                    damageBluntPerLevel = 1f,
                    damageChop = 3f,
                    damageChopPerLevel = 1f,
                    damagePickaxe = 2f,
                    damagePickaxePerLevel = 1f,
                    damageSpirit = 4f,
                    damageSpiritPerLevel = 1f,
                    projectileVelocity = 20f,
                    projectileAccuracy = 4f,
                    projectileBurst = 0.45f,
                    blockArmor = 12,
                    deflectionForce = 20,
                    attackForce = 20,
                    useEitr = 3,
                };
                staffEarth1.GenerateConfig(Config, options);
            }
            catch (Exception error)
            {
                Jotunn.Logger.LogError("Could not initialise " + staff1Name  + " config: " + error);
            }
        }

        private static void InitStaffEarth2Config()
        {
            try
            {
                
                StaffConfigOptions options = new EarthStaffConfigOptions(ModularMagic_EarthStaffs.prefabs.StaffEarth2, staff2Name, staff2Recipe, staff2UpgradeRecipe)
                {
                    description = "This staff flings boulders with all the subtlety of an avalanche. Not great for diplomacy. Excellent for everything else!",
                    craftingStation = "Workbench",
                    minStationLevel = 2,
                    damageBlunt = 18f,
                    damageBluntPerLevel = 1f,
                    damageChop = 8f,
                    damageChopPerLevel = 1f,
                    damagePickaxe = 5f,
                    damagePickaxePerLevel = 1f,
                    damageSpirit = 5f,
                    damageSpiritPerLevel = 1f,
                    projectileVelocity = 25f,
                    projectileAccuracy = 3f,
                    projectileBurst = 0.40f,
                    blockArmor = 30,
                    deflectionForce = 20,
                    attackForce = 20,
                    useEitr = 5,
                };
                staffEarth2.GenerateConfig(Config, options);
            }
            catch (Exception error)
            {
                Jotunn.Logger.LogError("Could not initialise " + staff2Name  + " config: " + error);
            }
        }

        private static void InitStaffEarth3Config()
        {
            try
            {
                StaffConfigOptions options = new EarthStaffConfigOptions(ModularMagic_EarthStaffs.prefabs.StaffEarth3, staff3Name, staff3Recipe, staff3UpgradeRecipe)
                {
                    description = "Side effects may include dizziness, confusion, and being buried under several metric tons of stone. Nature just doesn’t negotiate. It bends, breaks, and buries!",
                    craftingStation = "GaldrTable",
                    minStationLevel = 1,
                    damageBlunt = 23f,
                    damageBluntPerLevel = 1f,
                    damageChop = 12f,
                    damageChopPerLevel = 1f,
                    damagePickaxe = 8f,
                    damagePickaxePerLevel = 1f,
                    damageSpirit = 7f,
                    damageSpiritPerLevel = 1f,
                    projectileVelocity = 30f,
                    projectileAccuracy = 2f,
                    projectileBurst = 0.35f,
                    blockArmor = 48,
                    deflectionForce = 20,
                    attackForce = 35,
                    useEitr = 7,
                };
                staffEarth3.GenerateConfig(Config, options);
            }
            catch (Exception error)
            {
                Jotunn.Logger.LogError("Could not initialise " + staff3Name  + " config: " + error);
            }
        }

        private static void InitMainAttackConeConfig()
        {
            try
            {
                MainAttackConfigOptions options = new MainAttackConfigOptions(
                    ModularMagic_EarthStaffs.prefabs.mainAttackCone,
                    ModularMagic_EarthStaffs.prefabs.Cone,
                    mainAttackConeName
                )
                {
                    eitrMultiplier = 0.5f,
                    burstInterval = 0.1f,
                    damageMultiplier = 0.2f,
                    damageDescription = "The poison damage and the spirit damage of every burst of the cone, each as a multiplier of the main damage of the staff (blunt, or pierce or slash when a rune changed it, including quality). 1 is the main damage of the staff, 0.2 is a fifth",
                };
                mainAttackCone.GenerateConfig(Config, options);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Could not initialise " + mainAttackConeName + " config: " + e);
            }
        }

        private static void InitSecondaryAttackNovaConfig()
        {
            try
            {
                SecondaryAttackConfigOptions options = new SecondaryAttackConfigOptions(
                    ModularMagic_EarthStaffs.prefabs.SecondaryAttackNova,
                    ModularMagic_EarthStaffs.prefabs.Nova,
                    SecondaryAttackType.AOE,
                    secondaryAttackNovaName
                )
                {
                    eitrMultiplier = 12f,
                    aoe = 5f,
                    damageMultiplier = 2f,
                    forceMultiplier = 5f,
                };
                secondaryAttackNova.GenerateConfig(Config, options);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Could not initialise " + secondaryAttackNovaName + " config: " + e);
            }
        }

        private static void InitSecondaryAttackRainConfig()
        {
            try
            {
                SecondaryAttackConfigOptions options = new SecondaryAttackConfigOptions(
                    ModularMagic_EarthStaffs.prefabs.SecondaryAttackBoulder,
                    ModularMagic_EarthStaffs.prefabs.ProjectileBoulder,
                    SecondaryAttackType.Projectile,
                    secondaryAttackRainName
                )
                {
                    eitrMultiplier = 12f,
                    aoe = 4.5f,
                    damageMultiplier = 3f,
                    damageChop = 30f,
                    damagePickaxe = 30f,
                    forceMultiplier = 5f,
                };
                secondaryAttackRain.GenerateConfig(Config, options);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Could not initialise " + secondaryAttackRainName + " config: " + e);
            }
        }

        private static void InitSecondaryAttackSummonConfig()
        {
            try
            {
                SecondaryAttackConfigOptions options = new SecondaryAttackConfigOptions(
                    ModularMagic_EarthStaffs.prefabs.SecondaryAttackRoots,
                    ModularMagic_EarthStaffs.prefabs.Root,
                    SecondaryAttackType.Humanoid,
                    secondaryAttackSummonName
                )
                {
                    health = 150f,
                    minToSpawn = 7,
                    maxToSpawn = 7,
                    maxSpawns = 7,
                    spawnRadius = 15f,
                    // The damage of a summoned creature is the damage of its weapon (set in the prefab), scaled so its main damage is the main damage
                    // of the staff that summoned it times this multiplier, see StaffImbuementHelper
                    damageMultiplier = 3f,
                    attackForce = 40f,
                };
                secondaryAttackSummon.GenerateConfig(Config, options);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Could not initialise " + secondaryAttackSummonName + " config: " + e);
            }
        }
    }
}
