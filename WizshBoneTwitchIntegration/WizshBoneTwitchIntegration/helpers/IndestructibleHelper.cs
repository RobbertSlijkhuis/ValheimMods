using UnityEngine;
using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal static class IndestructibleHelper
    {
        // From the object's own built settings (TwitchBuiltSettings), so every game gives the same answer. Redeem-spawned
        // pieces are never protected.
        public static bool ShouldProtect(GameObject target)
        {
            if (target.GetComponent<TwitchPiecePersistentData>() != null)
                return false;

            TwitchBuiltSettings builtSettings = target.GetComponent<TwitchBuiltSettings>();
            return builtSettings != null && builtSettings.Has(TwitchBuiltSettings.Flags.Indestructible);
        }
    }
}
