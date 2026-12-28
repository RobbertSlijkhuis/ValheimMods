using HarmonyLib;
using System;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    public class ExpiredObjectPatchesWBTI
    {
        // Only runs on the server (ZDOMan.Update). Called every frame, but it only does something every 2 seconds, and
        // resets its timer then: a timer that went down means it just did.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(ZDOMan), "ReleaseZDOS")]
        public static void ReleaseZDOS_Prefix(ZDOMan __instance, out float __state)
        {
            __state = __instance.m_releaseZDOTimer;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(ZDOMan), "ReleaseZDOS")]
        public static void ReleaseZDOS_Postfix(ZDOMan __instance, float __state)
        {
            try
            {
                if (__instance.m_releaseZDOTimer < __state)
                    ExpiredObjectHelper.HandOut(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ReleaseZDOS_Postfix failed: " + e);
            }
        }
    }
}
