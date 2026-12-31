using System.Collections.Generic;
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
        private static readonly int s_tierHash          = "WBTI_Spawner_Tier".GetStableHashCode();
        private static readonly int s_metConditionsHash = "WBTI_Spawner_MetConditions".GetStableHashCode();

        public bool sameFaction;

        // The redeemer's colors. Null when saved without them: then each game looks them up in its own viewers file.
        public ViewerColors viewerColors;

        // The "Health/damage scaling" setting. Off means nothing is scaled, also not a creature with a scale of its own.
        public bool scaling;

        // The general scaling per biome tier.
        public float damageScale;
        public float healthScale;

        // The spawner's progression at spawn (ProgressionHelper): its boss tier, for the scaling, and the conditions it
        // had reached, for the creatures a surprise chest hands out. The game that uses them can be another player's,
        // whose own progression may differ. Null when saved without them: then each game uses its own.
        public float? tier;
        public HashSet<string> metConditions;

        /// <summary>The boss tier to scale by: the spawner's, or this game's for an object saved without it.</summary>
        public float GetTier() => tier ?? ProgressionHelper.GetPlayerTier();

        /// <summary>Whether something with these conditions is allowed, by the spawner's progression (this game's without it).</summary>
        public bool IsAllowed(string unlockCondition, string lockCondition)
        {
            if (metConditions == null)
                return ProgressionHelper.IsAllowed(unlockCondition, lockCondition);

            return ProgressionHelper.IsAllowedBy(unlockCondition, lockCondition, id => metConditions.Contains(id));
        }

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

        /// <summary>This client's current settings, and its colors for the redeemer (their Twitch ID, "" when unknown, and name).</summary>
        public static SpawnerSettings Local(string redeemerId, string redeemerName)
        {
            ProfileSettingsData settings = ProfileSettingsHelper.Current;

            return new SpawnerSettings
            {
                sameFaction = settings.creaturesSameFaction,
                scaling = settings.creaturesScaling,
                damageScale = settings.creaturesDamageScale,
                healthScale = settings.creaturesHealthScale,
                viewerColors = ViewerColors.Lookup(redeemerId, redeemerName),
                tier = ProgressionHelper.GetPlayerTier(),
                metConditions = ProgressionHelper.GetMetConditions(),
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
                tier = zdo.GetFloat(s_tierHash, out float savedTier) ? savedTier : (float?)null,
                metConditions = ReadMetConditions(zdo),
            };
        }

        // Saved as the ids, one per line; no value at all when saved without them.
        private static HashSet<string> ReadMetConditions(ZDO zdo)
        {
            string saved = zdo.GetString(s_metConditionsHash, null);

            if (saved == null)
                return null;

            return new HashSet<string>(saved.Split(new[] { '\n' }, System.StringSplitOptions.RemoveEmptyEntries), System.StringComparer.OrdinalIgnoreCase);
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

            if (tier.HasValue)
                zdo.Set(s_tierHash, tier.Value);

            if (metConditions != null)
                zdo.Set(s_metConditionsHash, string.Join("\n", metConditions));
        }
    }
}
