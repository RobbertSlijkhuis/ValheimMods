using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    public class DamagePatchesWBTI
    {
        private static readonly AccessTools.FieldRef<Character, bool> s_groundContactRef =
            AccessTools.FieldRefAccess<Character, bool>("m_groundContact");

        private static readonly FieldInfo s_firesField = AccessTools.Field(typeof(Fire), "s_fires");

        private static readonly AccessTools.FieldRef<Character, float> s_maxAirAltitudeRef =
            AccessTools.FieldRefAccess<Character, float>("m_maxAirAltitude");

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Character), "UpdateGroundContact")]
        public static void UpdateGroundContact_Prefix(Character __instance)
        {
            try
            {
                if (!__instance.IsPlayer() || !ReferenceEquals(__instance, Player.m_localPlayer))
                    return;

                if (!s_groundContactRef(__instance))
                    return;

                if (PlayerScaleHelper.CurrentScale <= 1f)
                    return;

                float speedMultiplier = PlayerScaleHelper.SpeedMultiplier;

                // Fall damage normally starts at 4m. m_jumpForce (and therefore jump velocity)
                // scales linearly with speedMultiplier, but jump height is v^2/2g, so a standing
                // jump's height grows with speedMultiplier squared. Shift the whole fall-damage
                // curve (both the no-damage floor and the lethal ceiling) by the same square so a
                // plain jump never crosses the floor, no matter how big/fast the player is.
                float shift = 4f * speedMultiplier * speedMultiplier - 4f;
                s_maxAirAltitudeRef(__instance) -= shift;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in UpdateGroundContact_Prefix: " + e);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(WearNTear), "Damage")]
        public static bool WearNTearDamage_Prefix(WearNTear __instance, HitData hit)
        {
            try
            {
                if (__instance == null || hit == null)
                    return true;

                if (IndestructibleHelper.ShouldProtect(__instance.gameObject))
                    return false;

                Character character = hit.GetAttacker();

                if (character == null)
                    return true;

                TwitchCreaturePersistentData persistentData = character.gameObject.GetComponent<TwitchCreaturePersistentData>();

                if (persistentData == null)
                    return true;

                return persistentData.m_allowDamageStructures;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in WearNTearDamage_Prefix: " + e);
                return true;
            }
        }

        // WearNTear.UpdateWear() (structural support loss, unroofed rain-rot, Ashlands decay) calls
        // ApplyDamage directly, bypassing Damage/RPC_Damage entirely - patch it too so indestructible
        // objects can't collapse from lack of support even though combat damage is already blocked above.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(WearNTear), "ApplyDamage")]
        public static bool WearNTearApplyDamage_Prefix(WearNTear __instance)
        {
            try
            {
                if (__instance == null)
                    return true;

                return !IndestructibleHelper.ShouldProtect(__instance.gameObject);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in WearNTearApplyDamage_Prefix: " + e);
                return true;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Destructible), "Damage")]
        public static bool DestructibleDamage_Prefix(Destructible __instance, HitData hit)
        {
            try
            {
                if (__instance == null || hit == null)
                    return true;

                return !IndestructibleHelper.ShouldProtect(__instance.gameObject);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in DestructibleDamage_Prefix: " + e);
                return true;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Character), "Damage")]
        public static void CharacterDamage_Prefix(Character __instance, ref HitData hit)
        {
            try
            {
                Character attacker = hit.GetAttacker();

                if (attacker == null)
                    return;

                TwitchCreatureClaim creatureClaim = attacker.gameObject.GetComponent<TwitchCreatureClaim>();

                if (creatureClaim == null || !creatureClaim.m_isSpawn)
                    return;

                TwitchCreaturePersistentData persistentData = attacker.gameObject.GetComponent<TwitchCreaturePersistentData>();

                if (persistentData == null)
                    return;

                CreatureHelper.ScaleHitDamage(ref hit, persistentData.DamageMultiplier);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in CharacterDamage_Prefix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Aoe), "ShouldHit")]
        public static void ShouldHit_Postfix(Aoe __instance, ref bool __result, Collider collider)
        {
            try
            {
                if (!__result)
                    return;

                GameObject gameObject = Projectile.FindHitObject(collider);

                if (DamageHelper.IsProtectedTarget(__instance.gameObject, gameObject))
                    __result = false;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in OnHit_Postfix: " + e);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ImpactEffect), "OnCollisionEnter")]
        public static bool OnCollisionEnter_Prefix(ImpactEffect __instance, Collision info)
        {
            try
            {
                ContactPoint contactPoint = info.contacts[0];
                GameObject gameObject = Projectile.FindHitObject(contactPoint.otherCollider);

                if (gameObject == null)
                    return true;

                Character character = gameObject.GetComponent<Character>();

                if (character != null && DamageHelper.IsProtectedBossHit(__instance.gameObject, character))
                    return false;

                TwitchPersistentDamage persistentDamage = __instance.gameObject.GetComponentInParent<TwitchPersistentDamage>();

                GameObject target = gameObject;

                // The other way around: an object of the player's own (e.g. a boat) hits one from a redeem.
                if (persistentDamage == null)
                {
                    persistentDamage = gameObject.GetComponentInParent<TwitchPersistentDamage>();
                    target = __instance.gameObject;
                }

                Piece piece = target.GetComponent<Piece>();

                if (piece == null || piece.GetCreator() == 0)
                    return true;

                return !DamageHelper.IsProtectedObject(persistentDamage, target);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in OnCollisionEnter_Prefix: " + e);
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Projectile), "IsValidTarget")]
        public static void IsValidTarget_Postfix(Projectile __instance, IDestructible destr, ref bool __result)
        {
            try
            {
                if (!__result)
                    return;

                if (destr is Component target && DamageHelper.IsRejectedProjectileTarget(__instance, target.gameObject))
                    __result = false;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in IsValidTarget_Postfix: " + e);
            }
        }

        // Finalizers, so an exception in the game's own code can't leave the state behind. They don't swallow anything.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Projectile), "DoAOE")]
        public static void ProjectileDoAOE_Prefix(Projectile __instance) => DamageHelper.BeginAreaHit(__instance);

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(Projectile), "DoAOE")]
        public static void ProjectileDoAOE_Finalizer() => DamageHelper.EndAreaHit();

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Projectile), "OnHit")]
        internal static void ProjectileOnHit_Prefix(Projectile __instance, Collider collider, out DamageHelper.WithheldHit __state)
        {
            __state = null;

            try
            {
                __state = DamageHelper.WithholdDirectHit(__instance, collider);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("ProjectileOnHit_Prefix failed: " + e);
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(Projectile), "OnHit")]
        internal static void ProjectileOnHit_Finalizer(Projectile __instance, DamageHelper.WithheldHit __state) => DamageHelper.RestoreDirectHit(__instance, __state);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Fire), "DoDamage")]
        public static bool FireDoDamage_Prefix(Fire __instance, IDestructible toHit)
        {
            try
            {
                // A fire lit by a redeem's object carries the same settings (TwitchPersistentDamage.PropagateToFire).
                return !(toHit is Component target && DamageHelper.IsProtectedTarget(__instance.gameObject, target.gameObject));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in FireDoDamage_Prefix: " + e);
                return true;
            }
        }

        // Hop 1: when a WBTI projectile hits, propagate TwitchPersistentDamage to any Fire
        // objects spawned as hit effects (Fire A). Those fires are in Fire.s_fires by the time
        // this Postfix runs because m_hitEffects.Create() is synchronous.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Projectile), "OnHit")]
        public static void ProjectileOnHit_Postfix(Projectile __instance)
        {
            try
            {
                TwitchPersistentDamage persistentDamage = __instance.gameObject.GetComponentInParent<TwitchPersistentDamage>();

                if (persistentDamage == null)
                    return;

                Vector3 pos = __instance.transform.position;
                persistentDamage.RegisterHitPosition(pos);

                List<Fire> fires = (List<Fire>)s_firesField.GetValue(null);

                if (fires == null)
                    return;

                foreach (Fire fire in fires)
                {
                    if (Vector3.Distance(fire.transform.position, pos) <= 2f)
                        persistentDamage.PropagateToFire(fire);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("ProjectileOnHit_Postfix failed: " + e);
            }
        }

        // Hop 2: Fire A (which now has TwitchPersistentDamage) spawns a lingering terrain fire
        // (Fire B) synchronously via HitTerrain. Redo the same downward raycast to find the spawn
        // point and propagate to the new fire found in Fire.s_fires near that point.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Fire), "HitTerrain")]
        public static void FireHitTerrain_Postfix(Fire __instance)
        {
            try
            {
                TwitchPersistentDamage persistentDamage = __instance.gameObject.GetComponentInParent<TwitchPersistentDamage>();

                if (persistentDamage == null)
                    return;

                if (!Physics.Raycast(__instance.transform.position, Vector3.down, out RaycastHit hitInfo, __instance.m_terrainMaxDist, LayerMask.GetMask("terrain")))
                    return;

                List<Fire> fires = (List<Fire>)s_firesField.GetValue(null);

                foreach (Fire fire in fires)
                {
                    if (fire == __instance || Vector3.Distance(fire.transform.position, hitInfo.point) > 0.5f)
                        continue;

                    persistentDamage.PropagateToFire(fire);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("FireHitTerrain_Postfix failed: " + e);
            }
        }
    }
}
