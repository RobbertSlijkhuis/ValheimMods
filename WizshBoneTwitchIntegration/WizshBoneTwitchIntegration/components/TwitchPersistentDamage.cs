using System;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// The damage of an object from a redeem (a trap, a shower object, an explosion, a fire it lit), kept in its ZDO as
    /// YAML, so every game applies the same damage, also without the redeem. The game that controls the object deals
    /// the damage (ImpactEffect, Aoe and Fire only hit as the owner), which can be any player's.
    /// </summary>
    internal class TwitchPersistentDamage : MonoBehaviour
    {
        private static readonly int s_dataHash = "WBTI_Damage_Data".GetStableHashCode();

        // MIGRATION(1.0.3): 1.0.2 objects with damage (also MigrationRetryInterval below).
        // Saved by the released 1.0.0 to 1.0.2 as "redeemerName|title". Only read, to migrate those objects.
        private static readonly int s_oldDataHash = "PersistentDamage_WBTI".GetStableHashCode();

        private const float MigrationRetryInterval = 2f;

        private ZNetView m_netView;

        // The damage as saved: damage based on max health and armor is already worked out (see Resolve).
        private DamageData m_damageData;

        // The damage this instance uses now: the saved one, or for an old object not migrated yet this client's own.
        private DamageData m_appliedData;

        // MIGRATION(1.0.3): 1.0.2 objects with damage.
        // An object from 1.0.2: its redeem's damage, null when this client doesn't have the redeem.
        private DamageData m_oldDamageData;
        private bool m_isOld;

        public bool m_damageShips = false;
        public bool m_damageStructures = true;
        public bool m_damageBosses = false;

        private struct HazardHit { public Vector3 pos; public bool protectBosses; public float time; }
        private static readonly List<HazardHit> s_recentHits = new List<HazardHit>();

        public void RegisterHitPosition(Vector3 pos)
        {
            float now = Time.time;
            for (int i = s_recentHits.Count - 1; i >= 0; i--)
            {
                if (now - s_recentHits[i].time > 60f)
                    s_recentHits.RemoveAt(i);
            }
            s_recentHits.Add(new HazardHit { pos = pos, protectBosses = !m_damageBosses, time = now });
        }

        public static bool IsNearRecentHit(Vector3 pos, float radius = 5f)
        {
            float now = Time.time;
            foreach (HazardHit hit in s_recentHits)
            {
                if (now - hit.time <= 60f && hit.protectBosses && Vector3.Distance(hit.pos, pos) <= radius)
                    return true;
            }
            return false;
        }

        public void Awake()
        {
            try
            {
                m_netView = gameObject.GetComponent<ZNetView>();

                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

                if (zdo.GetString(s_dataHash, "") != "")
                {
                    LoadDamageData(zdo);
                    return;
                }

                // Just added to an object that is being spawned; SetData follows.
                // MIGRATION(1.0.3): 1.0.2 objects with damage, from here to the end of the try block.
                string oldData = zdo.GetString(s_oldDataHash, "");

                if (oldData == "")
                    return;

                m_isOld = true;
                m_oldDamageData = FindOldDamageData(oldData);

                // Until it is migrated, a client with the redeem works the damage out itself, as before.
                if (m_oldDamageData != null)
                    ApplyDamageData(Resolve(m_oldDamageData));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchPersistentDamage.Awake failed: " + e);
            }
        }

        // MIGRATION(1.0.3): 1.0.2 objects with damage.
        public void Start()
        {
            if (m_isOld)
                InvokeRepeating(nameof(MigrateOldDamage), 0f, MigrationRetryInterval);
        }

        /// <summary>At spawn, by the spawning client (the owner then). damageData is the redeem's; it isn't changed.</summary>
        public void SetData(CustomRewardEvent customRewardEvent, DamageData damageData)
        {
            WriteDamageData(Resolve(damageData));

            TwitchBasePersistentData baseData = gameObject.GetComponent<TwitchBasePersistentData>();
            baseData?.SetFlag(PersistentComponentFlags.HazardDamage, true);
            baseData?.SetRedeemId(customRewardEvent.RedeemId);

            ApplyDamageData(m_damageData);
        }

        // A fire lit by this object deals the same damage. The callers pass every fire near the hit; only one this game
        // owns is taken. A fire this game just lit is always its own (Projectile.OnHit and Fire.HitTerrain create it
        // here), while one that already burned there, or another player's, is not this redeem's and isn't ours to write.
        public void PropagateToFire(Fire fire)
        {
            if (m_appliedData == null || fire.gameObject.GetComponent<TwitchPersistentDamage>() != null)
                return;

            ZNetView fireNetView = fire.gameObject.GetComponent<ZNetView>();

            if (fireNetView == null || !fireNetView.IsValid() || !fireNetView.IsOwner())
                return;

            fireNetView.GetZDO().Set(s_dataHash, DataYamlHelper.ToYaml(m_appliedData));

            TwitchBasePersistentData baseData = fire.gameObject.GetComponent<TwitchBasePersistentData>();
            baseData?.SetFlag(PersistentComponentFlags.HazardDamage, true);
            baseData?.SetRedeemId(gameObject.GetComponent<TwitchBasePersistentData>()?.RedeemId);

            // Its Awake reads the damage just written.
            fire.gameObject.AddComponent<TwitchPersistentDamage>();

            // The lingering fire credits the same redeemer as the hazard that lit it.
            RedeemerTagHelper.Copy(gameObject, fire.gameObject);
        }

        private void LoadDamageData(ZDO zdo)
        {
            m_damageData = DataYamlHelper.FromYaml<DamageData>(zdo.GetString(s_dataHash, ""));

            if (m_damageData != null)
                ApplyDamageData(m_damageData);
        }

        // Only as the owner: the spawner, or whoever migrates an old object.
        private void WriteDamageData(DamageData damageData)
        {
            m_damageData = damageData;
            m_netView.GetZDO().Set(s_dataHash, DataYamlHelper.ToYaml(damageData));
        }

        // A copy of the damage with damage based on max health and armor worked out, from this client's player now:
        // the spawner's at spawn. Fixed from then on, the same for everyone.
        private static DamageData Resolve(DamageData damageData)
        {
            DamageData resolved = damageData.DeepClone<DamageData>();

            if (!resolved.basedOnMaxHealthAndArmor)
                return resolved;

            DamageHelper.SetFromDamageTypes(resolved, DamageHelper.CalculateDamageBasedOnMaxHealthAndArmor(damageData));
            resolved.basedOnMaxHealthAndArmor = false;
            return resolved;
        }

        // MIGRATION(1.0.3): 1.0.2 objects with damage.
        // "redeemerName|title": a redeemer name has no '|', so the title is everything after the first one.
        private DamageData FindOldDamageData(string oldData)
        {
            int separator = oldData.IndexOf('|');

            if (separator < 0)
                return null;

            string title = oldData.Substring(separator + 1);
            TwitchBasePersistentData baseData = gameObject.GetComponent<TwitchBasePersistentData>();
            RedeemData redeem = RedeemHelper.FindRedeem(baseData?.RedeemId, title);
            DamageData damageData = redeem?.GetDamageData();

            if (damageData == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not find the damage of redeem '{title}' for an old object, skipping it.");
                return null;
            }

            // An object saved before ids were stored gets its id written now (by its owner).
            baseData?.SetRedeemId(redeem.id);
            return damageData;
        }

        // MIGRATION(1.0.3): 1.0.2 objects with damage.
        // Repeats until the ZDO holds the damage of this old object: written here once this client owns it and has the
        // redeem (and a player, for damage based on max health), or by another owner meanwhile.
        private void MigrateOldDamage()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

                if (zdo.GetString(s_dataHash, "") != "")
                {
                    CancelInvoke(nameof(MigrateOldDamage));

                    if (m_damageData == null)
                        LoadDamageData(zdo);

                    return;
                }

                if (m_oldDamageData == null || !m_netView.IsOwner())
                    return;

                if (m_oldDamageData.basedOnMaxHealthAndArmor && Player.m_localPlayer == null)
                    return;

                CancelInvoke(nameof(MigrateOldDamage));

                WriteDamageData(Resolve(m_oldDamageData));
                ApplyDamageData(m_damageData);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchPersistentDamage.MigrateOldDamage failed: " + e);
            }
        }

        private void ApplyDamageData(DamageData damageData)
        {
            m_appliedData = damageData;
            m_damageShips = damageData.damageShips;
            m_damageStructures = damageData.damageStructures;
            m_damageBosses = damageData.damageBosses;

            HitData.DamageTypes damages = DamageHelper.ConvertToDamageTypes(damageData);

            // Not Smite's rod: it keeps its prefab's own damage (DamageHelper.IsSmiteRod).
            foreach (Aoe aoe in gameObject.GetComponentsInChildren<Aoe>(true))
            {
                if (!DamageHelper.IsSmiteRod(aoe))
                    aoe.m_damage = damages;
            }

            ImpactEffect impactEffect = gameObject.GetComponentInChildren<ImpactEffect>(true);

            if (impactEffect != null)
            {
                // A falling object's impact damage is TwitchImpactSettings' to set: once landed it uses its prefab's own
                // damage. On load that component is added after this one, and its Start applies a saved landing
                // (WBTI_Impact_Landed).
                TwitchImpactSettings impactSettings = gameObject.GetComponent<TwitchImpactSettings>();

                if (impactSettings != null)
                    impactSettings.SetFullDamage(damages);
                else
                    impactEffect.m_damages = damages;
            }

            Projectile projectile = gameObject.GetComponent<Projectile>();

            if (projectile != null)
                projectile.m_damage = damages;
        }
    }
}
