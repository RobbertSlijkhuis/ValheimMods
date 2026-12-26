using HarmonyLib;
using System;
using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    internal class ClutterPatchesWBTI
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ClutterSystem), "GenerateVegPatch")]
        public static void GenerateVegPatch_Postfix(ClutterSystem.PatchData __result)
        {
            try
            {
                GrassHider.OnPatchGenerated(__result);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in GenerateVegPatch_Postfix: " + e);
            }
        }
    }
}
