using UnityEngine;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal static class ImpactHelper
    {
        /// <summary>
        /// Whether ImpactEffect.OnCollisionEnter would do nothing for this touch. The same conditions as the game's own, so
        /// neither its method nor our other patches on it have to run: a moving pile of logs and boats touches all the time,
        /// and most touches are ignored. Keep in step with the game's method.
        /// </summary>
        public static bool IsIgnoredByGame(ImpactEffect impactEffect, Collision info)
        {
            ZNetView netView = impactEffect.m_nview;

            // Let the game's method deal with what it doesn't expect either.
            if (netView == null || info.collider == null)
                return false;

            return !netView.IsValid()
                || !netView.IsOwner()
                || !impactEffect.m_hitEffectEnabled
                || (impactEffect.m_triggerMask.value & (1 << info.collider.gameObject.layer)) == 0
                || info.relativeVelocity.magnitude < impactEffect.m_minVelocity;
        }
    }
}
