using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// An object from a redeem shower that hits on impact (e.g. a falling log). While it falls it can hurt players and
    /// deals the redeem's damage, scaled by speed up to <see cref="FallingMaxVelocity"/>. Its first real impact lands it:
    /// from then on it acts like a normal object of its prefab (the prefab's damage and max velocity). The landing is kept
    /// in its ZDO, so it holds after a relog and on every game; only the game that controls the object deals the damage.
    /// It never damages other redeem objects, falling or landed (<see cref="SkipsHit"/>).
    /// The impact itself is seen by ImpactPatchesWBTI on ImpactEffect.OnCollisionEnter.
    /// </summary>
    internal class TwitchImpactSettings : MonoBehaviour
    {
        private static readonly int s_landedHash = "WBTI_Impact_Landed".GetStableHashCode();

        // MIGRATION(1.0.3): 1.0.2 shower and Detonate objects.
        // Saved by 1.0.2 only on objects whose shower or Detonate redeem had damage settings (see IsOldShowerObject).
        // Nothing writes it anymore, so an object with it is from 1.0.2, and has long landed.
        private static readonly int s_oldDamageHash = "PersistentDamage_WBTI".GetStableHashCode();

        // A drop from the shower's height hits at 40 m/s or more: full damage from this speed up, less below it.
        private const float FallingMaxVelocity = 30f;

        private ZNetView m_netView;
        private ImpactEffect m_impactEffect;

        // Landed on this instance: the impact effect has its prefab's settings and keeps them.
        private bool m_landed;

        // MIGRATION(1.0.3): 1.0.2 shower and Detonate objects.
        /// <summary>
        /// An object from 1.0.2 that got these settings only on the spawner's game. It can only be recognised by the old
        /// damage text, together with an impact effect; one from a redeem without damage settings has nothing to tell it by.
        /// </summary>
        public static bool IsOldShowerObject(GameObject gameObject, ZDO zdo)
        {
            return zdo.GetString(s_oldDamageHash, "") != ""
                && gameObject.GetComponent<BaseAI>() == null
                && gameObject.GetComponentInChildren<ImpactEffect>(true) != null;
        }

        // The falling settings, on every game, before any collision: Start may come after the first physics step.
        public void Awake()
        {
            m_netView = gameObject.GetComponent<ZNetView>();
            m_impactEffect = gameObject.GetComponentInChildren<ImpactEffect>(true);

            if (m_impactEffect == null)
                return;

            m_impactEffect.m_damagePlayers = true;
            m_impactEffect.m_maxVelocity = Mathf.Max(m_impactEffect.m_minVelocity, FallingMaxVelocity);
        }

        /// <summary>At spawn, by the spawning client (the owner then).</summary>
        public void Initialize()
        {
            gameObject.GetComponent<TwitchBasePersistentData>()?.SetFlag(PersistentComponentFlags.ImpactSettings, true);
        }

        // On load: an object that has landed (or is from 1.0.2) gets its prefab's settings back at once.
        public void Start()
        {
            try
            {
                if (IsSavedLanded())
                    Land();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchImpactSettings.Start failed: " + e);
            }
        }

        /// <summary>
        /// The redeem's full damage, from TwitchPersistentDamage once this component is on the object (at spawn, or an old
        /// object migrated late). Used until the object has landed; after that it keeps its prefab's damage.
        /// </summary>
        public void SetFullDamage(HitData.DamageTypes damages)
        {
            if (m_impactEffect != null && !m_landed)
                m_impactEffect.m_damages = damages;
        }

        /// <summary>
        /// Before every impact (ImpactEffect.OnCollisionEnter prefix). Another game may have landed the object before this
        /// game took control of it, so the saved landing is checked here, right before any damage is dealt.
        /// </summary>
        public void BeforeImpact()
        {
            if (m_landed || m_netView == null || !m_netView.IsValid())
                return;

            if (m_netView.GetZDO().GetBool(s_landedHash, false))
                Land();
        }

        /// <summary>
        /// Whether this hit must not happen: the object hits another redeem object (a door, a windmill, another log or
        /// boat), falling or landed. A shower on a field of them would otherwise keep damaging everything, itself included,
        /// with effects, damage numbers and a health update for every player each time. Creatures are still hit, and so is
        /// everything that isn't from a redeem. A skipped hit does count as the landing (<see cref="AfterImpact"/>).
        /// </summary>
        public bool SkipsHit(Collision info)
        {
            return info.collider != null && DamageHelper.IsRedeemObject(info.collider.gameObject);
        }

        /// <summary>
        /// After every impact (ImpactEffect.OnCollisionEnter postfix), so the first one is still dealt with the full damage.
        /// Only the controlling game lands the object: it runs the physics. Touches slower than the impact effect's minimum
        /// don't count, and neither do hits on another shower object that is still falling (two logs meeting in the air).
        /// </summary>
        public void AfterImpact(Collision info)
        {
            try
            {
                if (m_landed || m_impactEffect == null || m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                    return;

                if (info.relativeVelocity.magnitude < m_impactEffect.m_minVelocity)
                    return;

                TwitchImpactSettings other = info.collider != null ? info.collider.GetComponentInParent<TwitchImpactSettings>() : null;

                // The other object's saved landing, not its m_landed: another game may have landed it after this game
                // loaded it, and this game's copy only finds out when it collides here itself.
                if (other != null && other != this && !other.IsSavedLanded())
                    return;

                m_netView.GetZDO().Set(s_landedHash, true);
                Land();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchImpactSettings.AfterImpact failed: " + e);
            }
        }

        // Landed as saved in the ZDO, the same on every game: by its first real impact, or as an object from 1.0.2.
        private bool IsSavedLanded()
        {
            if (m_landed)
                return true;

            if (m_netView == null || !m_netView.IsValid())
                return false;

            ZDO zdo = m_netView.GetZDO();
            return zdo.GetBool(s_landedHash, false) || zdo.GetString(s_oldDamageHash, "") != ""; // MIGRATION(1.0.3): the s_oldDamageHash part.
        }

        // The prefab's own damage, max velocity and whether it hurts players, read from the prefab itself: the same on every game, and untouched,
        // unlike this instance, whose damage TwitchPersistentDamage may already have overwritten (on load it is added first).
        private void Land()
        {
            if (m_impactEffect == null || m_netView == null || !m_netView.IsValid())
                return;

            m_landed = true;

            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(m_netView.GetZDO().GetPrefab()) : null;
            ImpactEffect prefabImpact = prefab != null ? prefab.GetComponentInChildren<ImpactEffect>(true) : null;

            if (prefabImpact == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not find the prefab impact settings of '{name}', keeping its current ones.");
                return;
            }

            m_impactEffect.m_damages = prefabImpact.m_damages;
            m_impactEffect.m_maxVelocity = prefabImpact.m_maxVelocity;

            // Awake turns hurting players on for the fall; a landed object only does so if its prefab does.
            m_impactEffect.m_damagePlayers = prefabImpact.m_damagePlayers;
        }
    }
}
