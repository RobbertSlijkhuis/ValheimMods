using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal class DamageHelper
    {
        /// <summary>
        /// Whether a hit from the given source should be blocked because the target is a boss.
        /// </summary>
        public static bool IsProtectedBossHit(GameObject source, Character target)
        {
            if (source == null || target == null || !target.IsBoss())
                return false;

            TwitchPersistentDamage persistentDamage = source.GetComponentInParent<TwitchPersistentDamage>();

            if (persistentDamage != null)
                return !persistentDamage.m_damageBosses;

            return TwitchPersistentDamage.IsNearRecentHit(source.transform.position);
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
