using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal class DamageHelper
    {
        /// <summary>
        /// What this object may damage: its redeem's settings, or those it got from the redeem's object that created it
        /// (RedeemSourceHelper.HandDown). Null when nothing is protected from it.
        /// </summary>
        public static RedeemProtection? GetProtection(GameObject source)
        {
            if (source == null)
                return null;

            TwitchPersistentDamage persistentDamage = source.GetComponentInParent<TwitchPersistentDamage>();

            if (persistentDamage != null)
                return persistentDamage.Protection;

            ZNetView netView = source.GetComponentInParent<ZNetView>();
            return netView != null && netView.IsValid() ? TwitchBasePersistentData.ReadHandedDownProtection(netView.GetZDO()) : null;
        }

        /// <summary>
        /// Whether a hit from the given source should be blocked because the target is a boss.
        /// </summary>
        public static bool IsProtectedBossHit(GameObject source, Character target)
        {
            if (source == null || target == null || !target.IsBoss())
                return false;

            RedeemProtection? protection = GetProtection(source);
            return protection.HasValue && !protection.Value.DamageBosses;
        }

        /// <summary>
        /// Whether the redeem's "Damage ships" / "Damage structures" setting keeps this object from being damaged. A ship
        /// has a WearNTear too, but only follows "Damage ships".
        /// </summary>
        public static bool IsProtectedObject(RedeemProtection? protection, GameObject target)
        {
            if (!protection.HasValue || target == null)
                return false;

            if (target.GetComponent<Ship>() != null)
                return !protection.Value.DamageShips;

            return target.GetComponent<WearNTear>() != null && !protection.Value.DamageStructures;
        }

        /// <summary>
        /// Whether the redeem's "Damage bosses" / "Damage ships" / "Damage structures" settings keep the target from being
        /// damaged by the source.
        /// </summary>
        public static bool IsProtectedTarget(GameObject source, GameObject target)
        {
            if (source == null || target == null)
                return false;

            return IsProtectedBossHit(source, target.GetComponent<Character>())
                || IsProtectedObject(GetProtection(source), target);
        }

        /// <summary>
        /// Whether this is (part of) an object a redeem spawned: a door, windmill, trap, log, boat, ... Never a creature.
        /// </summary>
        public static bool IsRedeemObject(GameObject gameObject)
        {
            return gameObject != null && IsRedeemObject(gameObject.GetComponentInParent<ZNetView>());
        }

        private static bool IsRedeemObject(ZNetView netView)
        {
            return netView != null && netView.IsValid()
                && TwitchBasePersistentData.HasRedeemSpawnMark(netView.GetZDO())
                && netView.GetComponent<Character>() == null;
        }

        /// <summary>
        /// Whether this is a redeem's windmill, drawbridge or trap hitting another redeem object. That does no damage:
        /// hundreds of them close together would keep hitting each other, with effects, damage numbers and a health update
        /// for every player each time. Not for other areas from a redeem (Smite, an explosion). Logs and boats follow the
        /// same rule in TwitchImpactSettings.SkipsHit.
        /// </summary>
        public static bool IsRedeemPieceHittingRedeemObject(GameObject source, GameObject target)
        {
            ZNetView sourceView = source != null ? source.GetComponentInParent<ZNetView>() : null;

            if (!IsRedeemObject(sourceView))
                return false;

            bool isHazardPiece = sourceView.GetComponent<TwitchWindmillPersistentData>() != null
                || sourceView.GetComponent<Door>() != null
                || sourceView.GetComponent<Trap>() != null;

            return isHazardPiece && IsRedeemObject(target);
        }

        // The projectile whose area hit (Projectile.DoAOE) is running now, null outside of one.
        private static Projectile s_areaHitProjectile;

        public static void BeginAreaHit(Projectile projectile) => s_areaHitProjectile = projectile;

        public static void EndAreaHit() => s_areaHitProjectile = null;

        /// <summary>
        /// Whether Projectile.IsValidTarget should reject this target. A protected boss always: the projectile passes
        /// through it, so it explodes on something else and the boss gets no hit at all, no status effect either. A
        /// protected ship or structure only during the area hit: it does explode on those, and the damage of that direct
        /// hit is withheld by <see cref="WithholdDirectHit"/>.
        /// </summary>
        public static bool IsRejectedProjectileTarget(Projectile projectile, GameObject target)
        {
            if (IsProtectedBossHit(projectile.gameObject, target.GetComponent<Character>()))
                return true;

            return s_areaHitProjectile == projectile
                && IsProtectedObject(GetProtection(projectile.gameObject), target);
        }

        /// <summary>What <see cref="WithholdDirectHit"/> took from a projectile, to give back after the hit.</summary>
        public class WithheldHit
        {
            public HitData.DamageTypes damage;
            public float attackForce;
        }

        /// <summary>
        /// Before Projectile.OnHit: a redeem's projectile without an area damages the object it hits directly. When that
        /// is a protected ship or structure, the damage and push are taken away for this hit, so it still explodes. Null
        /// when nothing was taken.
        /// </summary>
        public static WithheldHit WithholdDirectHit(Projectile projectile, Collider collider)
        {
            // With an area, only the area hit deals damage (see IsRejectedProjectileTarget).
            if (collider == null || projectile.m_aoe > 0f)
                return null;

            if (!IsProtectedObject(GetProtection(projectile.gameObject), Projectile.FindHitObject(collider)))
                return null;

            WithheldHit withheld = new WithheldHit { damage = projectile.m_damage, attackForce = projectile.m_attackForce };
            projectile.m_damage = new HitData.DamageTypes();
            projectile.m_attackForce = 0f;
            return withheld;
        }

        /// <summary>After the hit: the projectile can still hit something else (Projectile.m_onlyStopOnTerrain).</summary>
        public static void RestoreDirectHit(Projectile projectile, WithheldHit withheld)
        {
            if (withheld == null || projectile == null)
                return;

            projectile.m_damage = withheld.damage;
            projectile.m_attackForce = withheld.attackForce;
        }

        // Smite's rod: the AOE_ROD object in lightningAOE. By design it keeps its prefab's own damage (a small target that
        // rarely hits, but hits hard); the redeem's damage only sets the area Aoe.
        private const string SmiteRodName = "AOE_ROD";

        /// <summary>Whether this Aoe is Smite's rod.</summary>
        public static bool IsSmiteRod(Aoe aoe)
        {
            return aoe.gameObject.name == SmiteRodName;
        }

        /// <summary>
        /// Convert DamageData to HitData.DamageTypes
        /// </summary>
        /// <param name="damageData"></param>
        /// <returns></returns>
        public static HitData.DamageTypes ConvertToDamageTypes(DamageData damageData)
        {
            HitData.DamageTypes damages = new HitData.DamageTypes();

            if (damageData.blunt != null) damages.m_blunt = (float)damageData.blunt;
            if (damageData.chop != null) damages.m_chop = (float)damageData.chop;
            if (damageData.damage != null) damages.m_damage = (float)damageData.damage;
            if (damageData.fire != null) damages.m_fire = (float)damageData.fire;
            if (damageData.frost != null) damages.m_frost = (float)damageData.frost;
            if (damageData.lightning != null) damages.m_lightning = (float)damageData.lightning;
            if (damageData.pickaxe != null) damages.m_pickaxe = (float)damageData.pickaxe;
            if (damageData.pierce != null) damages.m_pierce = (float)damageData.pierce;
            if (damageData.poison != null) damages.m_poison = (float)damageData.poison;
            if (damageData.slash != null) damages.m_slash = (float)damageData.slash;
            if (damageData.spirit != null) damages.m_spirit = (float)damageData.spirit;

            return damages;
        }

        /// <summary>
        /// Set damage from HitData.DamageTypes onto DamageData
        /// </summary>
        /// <param name="damageData"></param>
        /// <param name="damages"></param>
        public static void SetFromDamageTypes(DamageData damageData, HitData.DamageTypes damages)
        {
            damageData.blunt = damages.m_blunt;
            damageData.chop = damages.m_chop;
            damageData.damage = damages.m_damage;
            damageData.fire = damages.m_fire;
            damageData.frost = damages.m_frost;
            damageData.lightning = damages.m_lightning;
            damageData.pickaxe = damages.m_pickaxe;
            damageData.pierce = damages.m_pierce;
            damageData.poison = damages.m_poison;
            damageData.slash = damages.m_slash;
            damageData.spirit = damages.m_spirit;
        }

        /// <summary>
        /// Calculate damage scaled by the player's max health and body armor.
        /// </summary>
        /// <param name="damageData"></param>
        /// <returns></returns>
        public static HitData.DamageTypes CalculateDamageBasedOnMaxHealthAndArmor(DamageData damageData)
        {
            HitData.DamageTypes damages = ConvertToDamageTypes(damageData);

            if (Player.m_localPlayer == null)
                return damages;

            float armor = Player.m_localPlayer.GetBodyArmor();
            float maxHealth = Player.m_localPlayer.GetMaxHealth();
            float maxDamage = maxHealth * damageData.maxHealthPercentage;

            float originalChop = damages.m_chop;
            float originalPickaxe = damages.m_pickaxe;
            damages.m_chop = 0f;
            damages.m_pickaxe = 0f;

            float totalDamage = damages.GetTotalDamage();

            // Nothing to scale (only chop/pickaxe, or no damage at all): dividing by 0 would make every damage NaN.
            if (totalDamage > 0f)
            {
                damages.Modify(maxDamage / totalDamage);
                damages.IncreaseEqually(armor * damageData.armorPercentage);
            }
            else
                Jotunn.Logger.LogWarning("[WBTI] Damage based on max health and armor has no damage to scale (only chop/pickaxe or none), using it unscaled.");

            damages.m_chop = originalChop;
            damages.m_pickaxe = originalPickaxe;

            return damages;
        }
    }
}
