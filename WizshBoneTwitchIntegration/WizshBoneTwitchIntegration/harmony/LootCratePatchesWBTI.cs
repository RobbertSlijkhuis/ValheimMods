using System;
using HarmonyLib;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    public class LootCratePatchesWBTI
    {
        // Runs on the game of the player who drops the item, which has just created it and owns it.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ItemDrop), "OnPlayerDrop")]
        public static void OnPlayerDrop_Postfix(ItemDrop __instance)
        {
            try
            {
                LootCrateHelper.MarkPlayerDrop(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] OnPlayerDrop_Postfix failed: " + e);
            }
        }

        // The game doesn't call OnPlayerDrop for a thrown spear or an item from a stand. They are created inside the methods
        // below, on the game that then owns them. The finalizers end only what their prefix began, also after an exception.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ItemDrop), "Awake")]
        public static void ItemDropAwake_Postfix(ItemDrop __instance)
        {
            try
            {
                LootCrateHelper.OnItemCreated(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ItemDropAwake_Postfix failed: " + e);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Projectile), "SpawnOnHit")]
        public static void ProjectileSpawnOnHit_Prefix(Projectile __instance, out bool __state)
        {
            __state = LootCrateHelper.IsThrownByPlayer(__instance);

            if (__state)
                LootCrateHelper.BeginPlayerItem();
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(Projectile), "SpawnOnHit")]
        public static void ProjectileSpawnOnHit_Finalizer(bool __state)
        {
            if (__state)
                LootCrateHelper.EndPlayerItem();
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ItemStand), "DropItem")]
        [HarmonyPatch(typeof(ArmorStand), "DropItem")]
        public static void StandDropItem_Prefix(out bool __state)
        {
            LootCrateHelper.BeginPlayerItem();
            __state = true;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(ItemStand), "DropItem")]
        [HarmonyPatch(typeof(ArmorStand), "DropItem")]
        public static void StandDropItem_Finalizer(bool __state)
        {
            if (__state)
                LootCrateHelper.EndPlayerItem();
        }
    }
}
