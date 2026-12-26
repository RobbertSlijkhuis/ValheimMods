using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Puts the data of a spawn-ability redeem into the shape its redeem type needs, at redemption time: a dedicated
    /// prefab where the type has only one that fits, the settings that prefab needs, and a damage block that exists.
    /// The editor forms force the same values when a redeem is saved through them, but a redeem saved before that,
    /// or a profile.yaml edited by hand, only gets them here. Changes the live <see cref="SpawnAbilityData"/>.
    /// The raw SpawnAbility type has no entry in SpawnAbilityHelper.Normalizers.
    /// </summary>
    internal static class SpawnAbilityNormalizer
    {
        /// <summary>Rain, BoatRain and Meteor only need a damage block.</summary>
        public static void Damage(SpawnAbilityData data)
        {
            EnsureDamage(data);
        }

        /// <summary>
        /// A drawbridge always deals the redeem's damage, never its prefab's own: without a damage block it gets the
        /// default. Other doors deal no damage and get no block: with one, "Damage ships" (off by default) would also keep
        /// a player's boat from damaging itself when it rams the door (DamagePatchesWBTI.OnCollisionEnter_Prefix).
        /// Also used by DoorForm on save.
        /// </summary>
        public static void Door(SpawnAbilityData data)
        {
            if (data.spawns != null && data.spawns.Exists(DoorDealsDamage))
                data.damage ??= CreateDefaultDoorDamage();
            else
                data.damage = null;
        }

        /// <summary>
        /// Whether this door is a drawbridge: that has an Aoe on a child that is disabled until it moves; other doors have
        /// none.
        /// </summary>
        public static bool DoorDealsDamage(string prefabName)
        {
            GameObject prefab = string.IsNullOrEmpty(prefabName) ? null : PrefabManager.Instance.GetPrefab(prefabName);
            return prefab != null && prefab.GetComponentInChildren<Aoe>(true) != null;
        }

        /// <summary>The default damage of a Door redeem, also used by its editor form (DoorForm).</summary>
        public static DamageData CreateDefaultDoorDamage()
        {
            return new DamageData { blunt = 100f };
        }

        public static void LogRain(SpawnAbilityData data)
        {
            data.spawns ??= new List<string>();
            EnsureDamage(data);
        }

        public static void Root(SpawnAbilityData data)
        {
            EnsureDamage(data);

            // No other vanilla prefab fits "roots on the line" - hardcode TentaRoot rather than
            // trusting the generic spawns list, so editing the YAML by hand (or leaving it unset,
            // which previously fell back to SpawnAbilityHelper's fish-rain default) can't point
            // this redeem at an arbitrary/broken prefab.
            data.spawns = new List<string> { "TentaRoot" };
        }

        public static void Smite(SpawnAbilityData data)
        {
            EnsureDamage(data);

            data.accuracy ??= 1f;
            data.groundOffset ??= 0f;
            data.snapToterrain = true;
            data.noSpawnEffect = true;

            // No other vanilla prefab fits "smite" - hardcode lightningAOE rather than
            // trusting the generic spawns list, so editing the YAML by hand can't point this
            // redeem at an arbitrary/broken prefab.
            data.spawns = new List<string> { "lightningAOE" };
        }

        public static void Trap(SpawnAbilityData data)
        {
            EnsureDamage(data);

            // No other vanilla prefab fits "trap field" - hardcode fuling_trap rather than
            // trusting the generic spawns list, so editing the YAML by hand can't point this
            // redeem at an arbitrary/broken prefab.
            data.spawns = new List<string> { "fuling_trap" };
        }

        public static void Windmill(SpawnAbilityData data)
        {
            EnsureDamage(data);

            // Windmill is its own dedicated redeem type, not a name configured through the
            // generic spawns list - always spawn the lean "Windmill_WBTI" clone (see
            // WizshBoneTwitchIntegration.SetupPieces).
            data.spawns = new List<string> { "Windmill_WBTI" };
        }

        // A damage block that exists makes the redeem attach its persistent damage component (see
        // SpawnAbilityExtension), so a redeem saved without one still gets an (empty) block.
        private static void EnsureDamage(SpawnAbilityData data)
        {
            data.damage ??= new DamageData();
        }
    }
}
