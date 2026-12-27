using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Harmony
{
    /// <summary>
    /// Patch methods only - all state and logic lives in <see cref="DeathCreditHelper"/>. Together
    /// they credit a death of the streamer to the viewer/redeem that caused it (see that class). Who
    /// dealt a hit is noted by RedeemSourcePatchesWBTI.
    /// Every patch swallows its own exceptions (logged) so a bug here can never break the damage
    /// path of the game.
    /// </summary>
    [HarmonyPatch]
    public class DeathCreditPatchesWBTI
    {
        // ── damage reaching a player ──────────────────────────────────────────────────────────

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Character), "RPC_Damage")]
        public static void CharacterRPCDamage_Prefix(Character __instance, HitData hit)
        {
            try
            {
                DeathCreditHelper.NoteIncomingHit(__instance, hit);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditRPC_Damage prefix: " + e);
            }
        }

        // After vanilla has turned the hit's fire damage into a burning status effect.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Character), "RPC_Damage")]
        public static void CharacterRPCDamage_Postfix(Character __instance, HitData hit)
        {
            try
            {
                DeathCreditHelper.TagStartedEffects(__instance, hit);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditRPC_Damage postfix: " + e);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Character), "ApplyDamage")]
        public static void CharacterApplyDamage_Prefix(Character __instance, HitData hit)
        {
            try
            {
                DeathCreditHelper.OnApplyDamagePrefix(__instance, hit);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditApplyDamage prefix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Character), "ApplyDamage")]
        public static void CharacterApplyDamage_Postfix(Character __instance, HitData hit)
        {
            try
            {
                DeathCreditHelper.OnApplyDamagePostfix(__instance, hit);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditApplyDamage postfix: " + e);
            }
        }

        // Before vanilla overwrites what is left of the old poison.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(SE_Poison), "AddDamage")]
        public static void PoisonAddDamage_Prefix(SE_Poison __instance, float damage)
        {
            try
            {
                DeathCreditHelper.NotePoisonAdded(__instance, damage);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditSE_Poison.AddDamage prefix: " + e);
            }
        }

        // ── the death itself, swimming, lava and being thrown away ────────────────────────────

        // Only acts for the local player (the owning client). A prefix rather than a postfix because
        // vanilla shows the "You died" message inside OnDeath, which needs the killer's name first.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), "OnDeath")]
        public static void PlayerOnDeath_CreditPrefix(Player __instance)
        {
            try
            {
                DeathCreditHelper.OnLocalPlayerDeath(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditPlayer.OnDeath prefix: " + e);
            }
        }

        // Appends the killer to the centered "You died" message.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), "Message")]
        public static void PlayerMessage_DeathPrefix(Player __instance, MessageHud.MessageType type, ref string msg)
        {
            try
            {
                DeathCreditHelper.OverrideDeathMessage(__instance, type, ref msg);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditPlayer.Message prefix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player), "OnSwimming")]
        public static void PlayerOnSwimming_Postfix(Player __instance)
        {
            try
            {
                if (__instance == Player.m_localPlayer)
                    DeathCreditHelper.NoteSwimming();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditPlayer.OnSwimming postfix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Character), "UpdateLava")]
        public static void CharacterUpdateLava_Postfix(Character __instance)
        {
            try
            {
                if (__instance == Player.m_localPlayer && __instance.InLava())
                    DeathCreditHelper.NoteLava();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditCharacter.UpdateLava postfix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Character), "ForceJump")]
        public static void CharacterForceJump_Postfix(Character __instance)
        {
            try
            {
                DeathCreditHelper.NoteLaunch(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditCharacter.ForceJump postfix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Character), "ApplyPushback", new Type[] { typeof(UnityEngine.Vector3), typeof(float) })]
        public static void CharacterApplyPushback_Postfix(Character __instance, float pushForce)
        {
            try
            {
                if (pushForce != 0f)
                    DeathCreditHelper.NoteLaunch(__instance);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditCharacter.ApplyPushback postfix: " + e);
            }
        }

        // ── boats and floors destroyed under the streamer ─────────────────────────────────────

        // Private Destroy(HitData, bool), only on the game that owns the piece: with the destroying hit when damage
        // destroys it, without one for wear, a collapse, or a removal (RPC_Remove).
        [HarmonyPrefix]
        [HarmonyPatch(typeof(WearNTear), "Destroy", new Type[] { typeof(HitData), typeof(bool) })]
        public static void WearNTearDestroy_Prefix(WearNTear __instance, HitData hitData)
        {
            try
            {
                DeathCreditHelper.AnnounceDestroyed(__instance.gameObject, RedeemSourceHelper.CreditOf(hitData));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Something went wrong in DeathCreditWearNTear.Destroy prefix: " + e);
            }
        }
    }

    /// <summary>
    /// Every status effect that deals damage itself: notes which one is being updated, so its damage is credited to that
    /// very effect. SE_Wet's update calls SE_Stats', so the outer one is given back afterwards (__state).
    /// </summary>
    [HarmonyPatch]
    public static class DeathCreditEffectTickPatches
    {
        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(SE_Burning), "UpdateStatusEffect");
            yield return AccessTools.Method(typeof(SE_Poison), "UpdateStatusEffect");
            yield return AccessTools.Method(typeof(SE_Smoke), "UpdateStatusEffect");
            yield return AccessTools.Method(typeof(SE_Stats), "UpdateStatusEffect");
            yield return AccessTools.Method(typeof(SE_Wet), "UpdateStatusEffect");
        }

        [HarmonyPriority(Priority.First)]
        public static void Prefix(StatusEffect __instance, out StatusEffect __state)
        {
            __state = DeathCreditHelper.BeginEffectTick(__instance);
        }

        public static void Finalizer(StatusEffect __state) => DeathCreditHelper.EndEffectTick(__state);
    }
}
