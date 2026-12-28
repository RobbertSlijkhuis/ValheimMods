using HarmonyLib;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    public class TrapPatchesWBTI
    {
        // Trap.OnTriggerEnter skips the Player/MonsterAI early-out for any other collider,
        // so a door sweeping over a trap would trigger it. Bail out when the entering
        // collider belongs to a WBTI-spawned door. A trap from a redeem isn't triggered by any other
        // redeem object either (a log, a boat, a windmill), only by players and creatures.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Trap), "OnTriggerEnter")]
        public static bool OnTriggerEnter_Prefix(Trap __instance, Collider collider)
        {
            try
            {
                if (collider == null)
                    return true;

                if (collider.GetComponentInParent<TwitchDoorPersistentData>() != null)
                    return false;

                return !(DamageHelper.IsRedeemObject(__instance.gameObject) && DamageHelper.IsRedeemObject(collider.gameObject));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] TrapPatchesWBTI.OnTriggerEnter_Prefix: {e}");
                return true;
            }
        }
    }
}
