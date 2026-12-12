using HarmonyLib;
using System;
using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;
using static EnemyHud;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    public class HudPatchesWBTI
    {
        // Game.SpawnPlayer calls OnSpawned on the local player only (after SetLocalPlayer), on the
        // first spawn and on every respawn - HudHelper keeps the flag set once it has fired.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player), "OnSpawned")]
        public static void OnSpawned_Postfix(Player __instance)
        {
            try
            {
                if (__instance == Player.m_localPlayer)
                {
                    HudHelper.MarkPlayerSpawned();
                    ProfileMigrationHelper.OnLocalPlayerSpawned();
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in HudPatchesWBTI.OnSpawned_Postfix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Character), "GetHoverText")]
        public static void GetHoverText_Postfix(ref Character __instance, ref string __result)
        {
            try
            {
                TwitchCreatureInteract creatureInteract = __instance.gameObject.GetComponent<TwitchCreatureInteract>();

                if (creatureInteract != null)
                    __result = creatureInteract.GetHoverText();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in GetHoverText_Postfix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(TextInput), "RequestText")]
        public static void RequestText_Postfix(ref TextInput __instance, TextReceiver sign, string topic, ref int charLimit)
        {
            try
            {
                if (sign.ToString().Contains("(Tameable)") && topic == "$hud_rename")
                    __instance.m_inputField.characterLimit = 60;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in RequestText_Postfix: " + e);
            }
        }

        // Patches SetText (the plain local call the rename UI makes) rather than the RPC_SetName
        // handler it triggers - RPC_SetName only runs on whichever peer currently owns the tame's
        // ZDO (Tameable.SetText uses the single-target InvokeRPC overload, routed to m_zdo.GetOwner()),
        // which isn't guaranteed to be the renaming player. SetText runs synchronously on the
        // renaming player's own client instead, before the RPC is even sent.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Tameable), "SetText")]
        public static bool SetText_Prefix(ref Tameable __instance, ref string text)
        {
            try
            {
                // Checked before "claim:" - "unclaim:" contains that substring too, so this must
                // come first or it'd be misread as a claim for a garbled "un<name>" username.
                if (text.Contains("unclaim:"))
                {
                    // Releases whoever holds the claim in this game's copy of the ZDO; the owner turns it down if the
                    // creature changed hands meanwhile. Does nothing on an object from a redeem (ClaimHelper.RequestRelease).
                    ZNetView netView = __instance.gameObject.GetComponent<ZNetView>();
                    ClaimData claim = netView != null && netView.IsValid() ? ClaimData.Read(netView.GetZDO()) : new ClaimData();

                    if (claim.IsClaimed)
                        ClaimHelper.RequestRelease(__instance.gameObject, claim.userName);

                    // Skip the vanilla rename entirely: the owner puts the earlier name back with the release.
                    return false;
                }

                // A plain rename goes to vanilla; on a creature claimed by hand the owner refuses it (RPC_SetName_Prefix).
                if (!text.Contains("claim:"))
                    return true;

                bool isRedeemObject = ClaimHelper.IsRedeemCreature(__instance.gameObject);

                // A creature from a redeem stays its redeemer's: no claim, and no rename either.
                if (isRedeemObject && __instance.gameObject.GetComponent<Character>() != null)
                    return false;

                // "claim: Alice" is typed with spaces around the name; the rename box passes the text as typed
                // (TextInput.OnEnter), and a claim for " Alice" or "Alice " would never match her chat name.
                text = text.Replace("claim:", "").Trim();

                // No name: just the rename, without a claim. An object from a redeem that isn't a creature (no creature
                // settings to keep) can't be claimed either: it only gets the rename, as before.
                if (text == "" || isRedeemObject)
                    return true;

                // A rename can be typed by any player, with or without chat - it never expires. The owner writes the saved
                // name with the claim (the plain one, later the numbered one on a streamer's game), so vanilla's rename is
                // skipped: a second write could arrive after the numbered name and replace it.
                ClaimHelper.RequestClaim(__instance.gameObject, text, permanent: true);
                return false;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in SetText_Prefix: " + e);
                return true;
            }
        }

        // Vanilla's rename, on the creature's owner (the only game that writes it). Skipped while the creature is claimed by
        // hand (ClaimHelper.RefusesRename). Checked here, on the owner's copy, which always has the claim, so a rename sent
        // by a game that didn't see the claim yet can't overwrite the claim's name. Our own name writes don't come here
        // (ClaimRequestHelper.SaveName writes the ZDO directly).
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Tameable), "RPC_SetName")]
        public static bool RPC_SetName_Prefix(Tameable __instance)
        {
            try
            {
                return !ClaimHelper.RefusesRename(__instance.gameObject);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in RPC_SetName_Prefix: " + e);
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(EnemyHud), "Awake")]
        public static void EnemyHudAwake_Postfix(EnemyHud __instance)
        {
            try
            {
                HudHelper.GenerateLevels(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in EnemyHudAwake_Postfix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(EnemyHud), "UpdateHuds")]
        public static void UpdateHuds_Postfix(EnemyHud __instance)
        {
            try
            {
                HudHelper.UpdateLevels(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in UpdateHuds_Postfix: " + e);
            }
        }
    }
}
