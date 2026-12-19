using HarmonyLib;
using System;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Harmony
{
    /// <summary>
    /// Everything that can change which progression conditions this player has reached (<see cref="ProgressionHelper"/>)
    /// tells it here; it raises <see cref="ProgressionHelper.Changed"/>, and the redeems on Twitch are synced again.
    /// </summary>
    [HarmonyPatch]
    public class ProgressionPatchesWBTI
    {
        // Character.OnDeath runs only on the dying creature's owner, and credits the kill from there under Character.m_name:
        // Game.RPC_RegisterKill directly for the local player, Game.RegisterKill (a routed RPC) for every other player who
        // hit it. For a claimed or redeem creature both get its real name, and for a boss from a redeem neither runs
        // (ProgressionHelper.BeginDeath). The finalizer always runs, also when OnDeath throws.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Character), "OnDeath")]
        internal static void OnDeath_Prefix(Character __instance, out ProgressionHelper.KillCredit __state)
        {
            __state = ProgressionHelper.CurrentKillCredit;

            try
            {
                __state = ProgressionHelper.BeginDeath(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in ProgressionPatchesWBTI.OnDeath_Prefix: " + e);
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(Character), "OnDeath")]
        internal static void OnDeath_Finalizer(ProgressionHelper.KillCredit __state)
        {
            ProgressionHelper.EndDeath(__state);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Game), "RegisterKill")]
        public static bool RegisterKill_Prefix(ref string enemyName)
        {
            return ProgressionHelper.ApplyKillCredit(ref enemyName);
        }

        // Also reached as the RPC from another game, never during a death on this one: the sender already set the name.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Game), "RPC_RegisterKill")]
        public static bool RPC_RegisterKill_Prefix(ref string enemyName)
        {
            return ProgressionHelper.ApplyKillCredit(ref enemyName);
        }

        // The game of every player who hit the creature gets this right after the kill, and adds it to that character's
        // kill stats (PlayerProfile.IncrementStatEnemy) - what the per-player kill conditions read. Also runs when the
        // prefix above skipped it, hence the check.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Game), "RPC_RegisterKill")]
        public static void RPC_RegisterKill_Postfix(string enemyName)
        {
            try
            {
                if (!ProgressionHelper.WithholdsKillCredit && ProgressionHelper.IsConditionKill(enemyName))
                    ProgressionHelper.NotifyChanged();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in ProgressionPatchesWBTI.RPC_RegisterKill_Postfix: " + e);
            }
        }

        // Vanilla calls AddKnownItem for every item in the inventory each time the inventory changes (Player.OnInventoryChanged),
        // and only adds what is new. So only a material that wasn't known before the call notifies: __state.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), "AddKnownItem")]
        public static void AddKnownItem_Prefix(Player __instance, ItemDrop.ItemData item, out bool __state)
        {
            __state = false;

            try
            {
                string sharedName = item?.m_shared?.m_name;
                __state = __instance == Player.m_localPlayer && ProgressionHelper.IsConditionMaterial(sharedName) && !__instance.IsMaterialKnown(sharedName);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in ProgressionPatchesWBTI.AddKnownItem_Prefix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player), "AddKnownItem")]
        public static void AddKnownItem_Postfix(Player __instance, ItemDrop.ItemData item, bool __state)
        {
            try
            {
                if (__state && __instance.IsMaterialKnown(item.m_shared.m_name))
                    ProgressionHelper.NotifyChanged();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in ProgressionPatchesWBTI.AddKnownItem_Postfix: " + e);
            }
        }

        // The conditions can only be checked while the local player exists (ProgressionHelper.IsReady); a sync that
        // was skipped while dead or loading runs now.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player), "OnSpawned")]
        public static void OnSpawned_Postfix(Player __instance)
        {
            try
            {
                if (__instance == Player.m_localPlayer)
                    ProgressionHelper.NotifyChanged();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in ProgressionPatchesWBTI.OnSpawned_Postfix: " + e);
            }
        }

        // World keys, for kill conditions with the per-player setting off. On the server a key is added or removed
        // directly (GlobalKeyAdd/GlobalKeyRemove); every other game gets the whole list again (RPC_GlobalKeys, which
        // clears the keys and adds them back), also after a removal, so that one can't tell which key changed.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ZoneSystem), "GlobalKeyAdd")]
        public static void GlobalKeyAdd_Postfix(string keyStr)
        {
            NotifyWorldKeysChanged(keyStr);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(ZoneSystem), "GlobalKeyRemove")]
        public static void GlobalKeyRemove_Postfix(string keyStr)
        {
            NotifyWorldKeysChanged(keyStr);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(ZoneSystem), "RPC_GlobalKeys")]
        public static void RPC_GlobalKeys_Postfix()
        {
            NotifyWorldKeysChanged(null);
        }

        // key null: any key may have changed.
        private static void NotifyWorldKeysChanged(string key)
        {
            try
            {
                if (ProfileSettingsHelper.Current.progressionPerPlayer)
                    return;

                if (key == null || ProgressionConditions.Find(key)?.Kind == ProgressionConditionKind.Kill)
                    ProgressionHelper.NotifyChanged();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in ProgressionPatchesWBTI world key postfix: " + e);
            }
        }
    }
}
