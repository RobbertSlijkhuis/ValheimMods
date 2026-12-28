using HarmonyLib;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    public class ImpactPatchesWBTI
    {
        // Before all others: a touch the game would ignore anyway ends here. HarmonyX runs every prefix, also after one has
        // skipped the method, so the others on this method check __runOriginal themselves.
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First + 1)]
        [HarmonyPatch(typeof(ImpactEffect), "OnCollisionEnter")]
        public static bool OnCollisionEnter_IgnoredPrefix(ImpactEffect __instance, Collision info)
        {
            try
            {
                return !ImpactHelper.IsIgnoredByGame(__instance, info);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("ImpactPatchesWBTI.OnCollisionEnter_IgnoredPrefix failed: " + e);
                return true;
            }
        }

        // A shower object that another game already landed gets its normal settings before this hit is dealt. It never
        // hits other redeem objects. Before DamagePatchesWBTI's prefix, which has nothing to do then.
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        [HarmonyPatch(typeof(ImpactEffect), "OnCollisionEnter")]
        public static bool OnCollisionEnter_LandedPrefix(ImpactEffect __instance, Collision info, bool __runOriginal)
        {
            if (!__runOriginal)
                return true;

            try
            {
                TwitchImpactSettings impactSettings = __instance.GetComponentInParent<TwitchImpactSettings>();

                if (impactSettings == null)
                    return true;

                impactSettings.BeforeImpact();
                return !impactSettings.SkipsHit(info);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("ImpactPatchesWBTI.OnCollisionEnter_LandedPrefix failed: " + e);
                return true;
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
