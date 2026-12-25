using HarmonyLib;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    public class ImpactPatchesWBTI
    {
        // A shower object that another game already landed gets its normal settings before this hit is dealt.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(ImpactEffect), "OnCollisionEnter")]
        public static void OnCollisionEnter_LandedPrefix(ImpactEffect __instance)
        {
            try
            {
                __instance.GetComponentInParent<TwitchImpactSettings>()?.BeforeImpact();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("ImpactPatchesWBTI.OnCollisionEnter_LandedPrefix failed: " + e);
            }
        }

        // Runs even when an earlier prefix skipped the hit: the first real impact lands the object, after its full damage.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ImpactEffect), "OnCollisionEnter")]
        public static void OnCollisionEnter_LandedPostfix(ImpactEffect __instance, Collision info)
        {
            try
            {
                __instance.GetComponentInParent<TwitchImpactSettings>()?.AfterImpact(info);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("ImpactPatchesWBTI.OnCollisionEnter_LandedPostfix failed: " + e);
            }
        }
    }
}
