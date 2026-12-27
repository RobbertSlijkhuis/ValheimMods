using HarmonyLib;
using System;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    public class CropRemovalPatchesWBTI
    {
        // Every frame: where the game looks at what the player aims at and handles the build tools' buttons.
        // Two separate patches, so an error in the highlight can't stop the remove button.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player), "UpdatePlacement")]
        public static void PlayerUpdatePlacementHighlight_Postfix(Player __instance)
        {
            try
            {
                CropRemovalHelper.UpdateHighlight(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] PlayerUpdatePlacementHighlight_Postfix failed: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player), "UpdatePlacement")]
        public static void PlayerUpdatePlacementRemove_Postfix(Player __instance, bool takeInput)
        {
            try
            {
                if (takeInput && !Hud.IsPieceSelectionVisible())
                    CropRemovalHelper.HandleRemoveButton(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] PlayerUpdatePlacementRemove_Postfix failed: " + e);
            }
        }

        // Only called for the building piece the local player aims at (Player.UpdateWearNTearHover). The cultivator can't
        // remove those, so it doesn't light them up.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.Highlight))]
        public static bool WearNTearHighlight_Prefix()
        {
            try
            {
                return !CropRemovalHelper.HoldsCropTool(Player.m_localPlayer);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] WearNTearHighlight_Prefix failed: " + e);
                return true;
            }
        }
    }
}
