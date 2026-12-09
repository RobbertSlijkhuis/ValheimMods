using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Models
{
    /// <summary>
    /// What the game of the player who spawned an object takes from its own files at spawn: its general creature
    /// settings and the redeemer's colors from its viewers file. Kept in the object's ZDO, fixed at spawn, and everyone
    /// uses them instead of their own. A surprise chest keeps them too, for the creatures that come out of it.
    /// </summary>
    internal class SpawnerSettings
    {
        private static readonly int s_scalingHash     = "WBTI_Spawner_Scaling".GetStableHashCode();
        private static readonly int s_damageScaleHash ="WBTI_Spawner_DamageScale".GetStableHashCode();
        private static readonly int s_healthScaleHash = "WBTI_Spawner_HealthScale".GetStableHashCode();
        private static readonly int s_sameFactionHash = "WBTI_Creature_SameFaction".GetStableHashCode();
        private static readonly int s_viewerColorHash         = "WBTI_Spawner_ViewerColor".GetStableHashCode();
        private static readonly int s_viewerEmissionColorHash = "WBTI_Spawner_ViewerEmissionColor".GetStableHashCode();

        public bool sameFaction;

        // The redeemer's colors. Null when saved without them: then each game looks them up in its own viewers file.
        public ViewerColors viewerColors;

        // The "Health/damage scaling" setting. Off means nothing is scaled, also not a creature with a scale of its own.
        public bool scaling;

        // The general scaling per biome tier.
        public float damageScale;
        public float healthScale;

        /// <summary>The damage scale of a creature, 0 for not scaled. Its own scale (0 when not set) replaces the general one.</summary>
        public float GetDamageScale(float ownScale) => GetScale(ownScale, damageScale);

        /// <summary>Like <see cref="GetDamageScale"/>, for the health.</summary>
        public float GetHealthScale(float ownScale) => GetScale(ownScale, healthScale);

        private float GetScale(float ownScale, float generalScale)
        {
            if (!scaling)
                return 0f;

            return ownScale != 0 ? ownScale : generalScale;
        }

        /// <summary>This client's current settings, and its colors for <paramref name="redeemerName"/>.</summary>
        public static SpawnerSettings Local(string redeemerName)
        {
            ProfileSettingsData settings = ProfileSettingsHelper.Current;

            return new SpawnerSettings
            {
                sameFaction = settings.creaturesSameFaction,
                scaling = settings.creaturesScaling,
                damageScale = settings.creaturesDamageScale,
                healthScale = settings.creaturesHealthScale,
                viewerColors = ViewerColors.Lookup(redeemerName),
            };
        }

        /// <summary>Null for an object that was saved without them.</summary>
        public static SpawnerSettings Read(ZDO zdo)
        {
            if (zdo == null || !zdo.GetFloat(s_damageScaleHash, out float savedDamageScale))
                return null;

            return new SpawnerSettings
            {
                sameFaction = ReadSameFaction(zdo),
                scaling = zdo.GetBool(s_scalingHash, false),
                damageScale = savedDamageScale,
                healthScale = zdo.GetFloat(s_healthScaleHash, 0f),
                viewerColors = ViewerColors.Read(zdo, s_viewerColorHash, s_viewerEmissionColorHash),
            };
        }

        public static bool ReadSameFaction(ZDO zdo)
        {
            return zdo.GetBool(s_sameFactionHash, false);
        }

        /// <summary>Only as the owner of the ZDO.</summary>
        public void Write(ZDO zdo)
        {
            zdo.Set(s_sameFactionHash, sameFaction);
            zdo.Set(s_scalingHash, scaling);
            zdo.Set(s_damageScaleHash, damageScale);
            zdo.Set(s_healthScaleHash, healthScale);
            viewerColors?.Write(zdo, s_viewerColorHash, s_viewerEmissionColorHash);
        }
    }
}
