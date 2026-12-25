using System.Collections.Generic;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Every live Aoe and Projectile, so a time stop zone's poll (TwitchTimeStopZone.RefreshPhysicsObjectFreezes) can walk
    /// them instead of FindObjectsByType building two new arrays every poll. Filled from their Awake (the postfixes in
    /// harmony/TimeStopPatchesWBTI.cs). Neither class has an OnDestroy to patch, so destroyed entries stay in the lists
    /// until they are removed: by every poll before it walks them, and every PruneInterval additions (except while a
    /// poll is walking them, see Walking).
    /// Not vanilla's Aoe.Instances: that only holds enabled Aoes (Aoe.OnEnable/OnDisable), and a frozen Aoe is disabled.
    /// </summary>
    internal static class LiveHazardHelper
    {
        private const int PruneInterval = 256;

        // Walk by index, not foreach: something created while the poll walks a list (an effect with an Aoe) is added
        // to it right away.
        public static readonly List<Aoe> Aoes = new List<Aoe>();
        public static readonly List<Projectile> Projectiles = new List<Projectile>();

        /// <summary>
        /// Set by the poll while it walks the lists. Add can be called from an Awake during that walk, and removing
        /// entries then would shift the ones the poll hasn't reached yet, so Add doesn't clean up while it is set.
        /// </summary>
        public static bool Walking { get; set; }

        private static int s_aoeAdds;
        private static int s_projectileAdds;

        public static void Add(Aoe aoe)
        {
            Aoes.Add(aoe);

            if (++s_aoeAdds % PruneInterval == 0 && !Walking)
                RemoveDestroyed(Aoes);
        }

        public static void Add(Projectile projectile)
        {
            Projectiles.Add(projectile);

            if (++s_projectileAdds % PruneInterval == 0 && !Walking)
                RemoveDestroyed(Projectiles);
        }

        /// <summary>Removes destroyed entries. Only call it while nothing is walking the list (Walking not set).</summary>
        public static void RemoveDestroyed<T>(List<T> list) where T : UnityEngine.Object
        {
            list.RemoveAll(item => item == null);
        }
    }
}
