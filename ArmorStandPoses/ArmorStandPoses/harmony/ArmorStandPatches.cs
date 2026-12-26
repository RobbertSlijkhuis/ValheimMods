using HarmonyLib;

namespace ArmorStandPoses
{
    [HarmonyPatch]
    internal static class ArmorStandPatches
    {
        // Vanilla ignores alt, so without this Use + AltPlace takes an item off the stand.
        [HarmonyPatch(typeof(Switch), nameof(Switch.Interact))]
        [HarmonyPrefix]
        private static bool Switch_Interact_Prefix(Switch __instance, bool hold, bool alt, ref bool __result)
        {
            if (!alt || hold || !ArmorStandPoseHelper.TryGetPosableStand(__instance, out ArmorStand stand))
            {
                return true;
            }

            __result = ArmorStandPoseHelper.CyclePose(stand);
            return false;
        }

        [HarmonyPatch(typeof(Switch), nameof(Switch.GetHoverText))]
        [HarmonyPostfix]
        private static void Switch_GetHoverText_Postfix(Switch __instance, ref string __result)
        {
            if (ArmorStandPoseHelper.TryGetPosableStand(__instance, out ArmorStand stand))
            {
                __result += ArmorStandPoseHelper.GetHoverLine(stand);
            }
        }

        // Only the owner handles the RPC (it saves the pose). Other clients follow the saved pose in Update.
        [HarmonyPatch(typeof(ArmorStand), nameof(ArmorStand.RPC_SetPose))]
        [HarmonyPrefix]
        private static bool ArmorStand_RPC_SetPose_Prefix(ArmorStand __instance)
        {
            return !ArmorStandPoseHelper.IsPosable(__instance) || __instance.m_nview.IsOwner();
        }

        [HarmonyPatch(typeof(ArmorStand), nameof(ArmorStand.Update))]
        [HarmonyPostfix]
        private static void ArmorStand_Update_Postfix(ArmorStand __instance)
        {
            if (ArmorStandPoseHelper.IsPosable(__instance))
            {
                ArmorStandPoseHelper.FollowSavedPose(__instance);
            }
        }

        [HarmonyPatch(typeof(ArmorStand), nameof(ArmorStand.Awake))]
        [HarmonyPostfix]
        private static void ArmorStand_Awake_Postfix(ArmorStand __instance)
        {
            if (ArmorStandPoseHelper.IsPosable(__instance))
            {
                __instance.gameObject.AddComponent<ArmorStandPoseVisuals>();
            }
        }

        [HarmonyPatch(typeof(VisEquipment), nameof(VisEquipment.SetRightHandEquipped))]
        [HarmonyPrefix]
        private static void VisEquipment_SetRightHandEquipped_Prefix(VisEquipment __instance, ref int hash, ref int quality)
        {
            if (ArmorStandPoseHelper.ShowsWeaponsInHands(__instance))
            {
                ArmorStandPoseHelper.GetRightHandItem(__instance, ref hash, ref quality);
            }
        }

        [HarmonyPatch(typeof(VisEquipment), nameof(VisEquipment.SetLeftHandEquipped))]
        [HarmonyPrefix]
        private static void VisEquipment_SetLeftHandEquipped_Prefix(VisEquipment __instance, ref int hash, ref int variant, ref int quality)
        {
            if (ArmorStandPoseHelper.ShowsWeaponsInHands(__instance))
            {
                ArmorStandPoseHelper.GetLeftHandItem(__instance, ref hash, ref variant, ref quality);
            }
        }

        [HarmonyPatch(typeof(VisEquipment), nameof(VisEquipment.SetBackEquipped))]
        [HarmonyPrefix]
        private static void VisEquipment_SetBackEquipped_Prefix(VisEquipment __instance, ref int leftItem, ref int rightItem)
        {
            if (ArmorStandPoseHelper.ShowsWeaponsInHands(__instance))
            {
                ArmorStandPoseHelper.RemoveHandItemsFromBack(ref leftItem, ref rightItem);
            }
        }
    }
}
