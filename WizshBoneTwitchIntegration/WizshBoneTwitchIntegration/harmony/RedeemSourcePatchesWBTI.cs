using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Harmony
{
    // Patch methods only - all state and logic lives in RedeemSourceHelper. Each class notes which object is acting while
    // the game's own method runs: the prefix begins it, and the finalizer ends it only if the prefix did (__state), so
    // the two always match, also when the game's method or another prefix throws. The finalizers are void on purpose:
    // they don't swallow anything. First, so another prefix that skips the method can't come in between.

    /// <summary>Methods of an object that hits something or creates something: the object itself is acting.</summary>
    [HarmonyPatch]
    public static class RedeemSourceObjectPatches
    {
        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Aoe), "OnHit");
            yield return AccessTools.Method(typeof(Projectile), "OnHit");
            yield return AccessTools.Method(typeof(Projectile), "DoAOE");
            yield return AccessTools.Method(typeof(Projectile), "SpawnOnHit");
            yield return AccessTools.Method(typeof(ImpactEffect), "OnCollisionEnter");
            yield return AccessTools.Method(typeof(Fire), "DoDamage");
            yield return AccessTools.Method(typeof(Fire), "HitTerrain");
            yield return AccessTools.Method(typeof(CinderSpawner), "SpawnCinder");
            yield return AccessTools.Method(typeof(Cinder), "OnHit");
            yield return AccessTools.Method(typeof(Character), "OnDeath");
        }

        // __runOriginal is only false for a touch the game ignores (ImpactPatchesWBTI, the one prefix before this): nothing
        // acts then.
        [HarmonyPriority(Priority.First)]
        public static void Prefix(Component __instance, bool __runOriginal, out bool __state)
        {
            __state = false;

            if (!__runOriginal)
                return;

            try
            {
                RedeemSourceHelper.Begin(RedeemSourceHelper.FromObject(__instance));
                __state = true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] RedeemSourceObjectPatches.Prefix failed: " + e);
            }
        }

        public static void Finalizer(bool __state)
        {
            if (__state)
                RedeemSourceHelper.End();
        }
    }

    /// <summary>A creature's attack: what it throws, swings or leaves behind comes from the creature.</summary>
    [HarmonyPatch]
    public static class RedeemSourceAttackPatches
    {
        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Attack), "OnAttackTrigger");
            yield return AccessTools.Method(typeof(Attack), "FireProjectileBurst");
        }

        [HarmonyPriority(Priority.First)]
        public static void Prefix(Attack __instance, out bool __state)
        {
            __state = false;

            try
            {
                RedeemSourceHelper.Begin(RedeemSourceHelper.FromCreature(__instance.m_character));
                __state = true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] RedeemSourceAttackPatches.Prefix failed: " + e);
            }
        }

        public static void Finalizer(bool __state)
        {
            if (__state)
                RedeemSourceHelper.End();
        }
    }

    /// <summary>A tree or log that is hit: what falls or breaks off credits whoever dealt the hit.</summary>
    [HarmonyPatch]
    public static class RedeemSourceTreePatches
    {
        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(TreeBase), "RPC_Damage");
            yield return AccessTools.Method(typeof(TreeLog), "RPC_Damage");
        }

        [HarmonyPriority(Priority.First)]
        public static void Prefix(Component __instance, HitData hit, out bool __state)
        {
            __state = false;

            try
            {
                RedeemSourceHelper.BeginBrokenByHit(__instance, hit);
                __state = true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] RedeemSourceTreePatches.Prefix failed: " + e);
            }
        }

        public static void Finalizer(bool __state)
        {
            if (__state)
                RedeemSourceHelper.End();
        }
    }

    [HarmonyPatch]
    public class RedeemSourcePatchesWBTI
    {
        // Runs every physics step for every Aoe, so only for one that can create something here (its chain).
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        [HarmonyPatch(typeof(Aoe), "CustomFixedUpdate")]
        public static void AoeCustomFixedUpdate_Prefix(Aoe __instance, out bool __state)
        {
            __state = false;

            try
            {
                if (__instance.m_chainStartChance <= 0f)
                    return;

                RedeemSourceHelper.Begin(RedeemSourceHelper.FromObject(__instance));
                __state = true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] AoeCustomFixedUpdate_Prefix failed: " + e);
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(Aoe), "CustomFixedUpdate")]
        public static void AoeCustomFixedUpdate_Finalizer(bool __state)
        {
            if (__state)
                RedeemSourceHelper.End();
        }

        // Spawn is a coroutine, started inside the method that created this object. A SpawnAbility object usually has no
        // ZNetView, and so nothing saved on it: then it is part of whatever is acting now.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(SpawnAbility), "Spawn")]
        public static void SpawnAbilitySpawn_Postfix(SpawnAbility __instance, ref IEnumerator __result)
        {
            try
            {
                __result = RedeemSourceHelper.RunAs(RedeemSourceHelper.FromObject(__instance) ?? RedeemSourceHelper.Current, __result);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] SpawnAbilitySpawn_Postfix failed: " + e);
            }
        }

        // An object that handles a message, e.g. a hit: what it creates isn't made by the redeem object that hit it.
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        [HarmonyPatch(typeof(ZNetView), "HandleRoutedRPC")]
        public static void ZNetViewHandleRoutedRPC_Prefix(out bool __state)
        {
            __state = false;

            try
            {
                __state = RedeemSourceHelper.BeginReceivedRpc();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ZNetViewHandleRoutedRPC_Prefix failed: " + e);
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(ZNetView), "HandleRoutedRPC")]
        public static void ZNetViewHandleRoutedRPC_Finalizer(bool __state)
        {
            if (__state)
                RedeemSourceHelper.End();
        }

        // __state: a new object. One that is loaded (from another game or the save) comes with its ZDO, and has its
        // settings in it already.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(ZNetView), "Awake")]
        public static void ZNetViewAwake_Prefix(out bool __state)
        {
            __state = ZNetView.m_initZDO == null && !ZNetView.m_forceDisableInit;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(ZNetView), "Awake")]
        public static void ZNetViewAwake_Postfix(ZNetView __instance, bool __state)
        {
            try
            {
                if (__state && !__instance.m_ghost)
                    RedeemSourceHelper.HandDown(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ZNetViewAwake_Postfix failed: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(HitData), "Serialize")]
        public static void HitDataSerialize_Postfix(HitData __instance, ref ZPackage pkg) => RedeemSourceHelper.WriteHitCredit(__instance, pkg);

        [HarmonyPostfix]
        [HarmonyPatch(typeof(HitData), "Deserialize")]
        public static void HitDataDeserialize_Postfix(HitData __instance, ref ZPackage pkg) => RedeemSourceHelper.ReadHitCredit(__instance, pkg);
    }
}
