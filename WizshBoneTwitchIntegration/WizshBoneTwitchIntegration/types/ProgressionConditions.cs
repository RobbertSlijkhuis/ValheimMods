using System;
using System.Collections.Generic;
using System.Linq;

namespace WizshBoneTwitchIntegration.Types
{
    internal enum ProgressionConditionKind
    {
        // A creature killed: the player's own kill stats, or the world key, by the profile setting
        // (ProfileSettingsData.progressionPerPlayer).
        Kill,

        // A material the player knows (has picked up). Always per player: there is no world version.
        Material,
    }

    /// <summary>One condition a redeem or creature can be added or removed by (see <see cref="ProgressionConditions"/>).</summary>
    internal class ProgressionCondition
    {
        /// <summary>What a profile saves. A kill's id is the world key vanilla sets for it; a material's is its item prefab name.</summary>
        public readonly string Id;

        public readonly string Label;

        public readonly ProgressionConditionKind Kind;

        /// <summary>The boss tier this kill stands for (see ProgressionHelper.GetPlayerTier); 0 when it is not a boss.</summary>
        public readonly float Tier;

        public ProgressionCondition(string id, string label, ProgressionConditionKind kind, float tier = 0f)
        {
            Id = id;
            Label = label;
            Kind = kind;
            Tier = tier;
        }
    }

    /// <summary>
    /// Every condition a redeem or creature can be added or removed by (<c>unlockCondition</c>/<c>lockCondition</c>),
    /// in the order the editor lists them. A small fixed list, not a runtime scan. What each one is checked against
    /// (the creature behind a kill, the item behind a material) is looked up from the game's prefabs by
    /// ProgressionHelper.ResolveSources.
    /// </summary>
    internal static class ProgressionConditions
    {
        public static readonly IReadOnlyList<ProgressionCondition> All = new List<ProgressionCondition>
        {
            new ProgressionCondition(GlobalKeyType.DefeatedEikthyr, "Defeated Eikthyr", ProgressionConditionKind.Kill, 2.5f),
            new ProgressionCondition("Bronze", "Found Bronze", ProgressionConditionKind.Material),
            new ProgressionCondition(GlobalKeyType.DefeatedElder, "Defeated the Elder", ProgressionConditionKind.Kill, 3.5f),
            new ProgressionCondition("Iron", "Found Iron", ProgressionConditionKind.Material),
            new ProgressionCondition(GlobalKeyType.DefeatedBonemass, "Defeated Bonemass", ProgressionConditionKind.Kill, 4.5f),
            new ProgressionCondition("Silver", "Found Silver", ProgressionConditionKind.Material),
            new ProgressionCondition(GlobalKeyType.DefeatedModer, "Defeated Moder", ProgressionConditionKind.Kill, 5.5f),
            new ProgressionCondition("BlackMetal", "Found Black metal", ProgressionConditionKind.Material),
            new ProgressionCondition(GlobalKeyType.DefeatedYagluth, "Defeated Yagluth", ProgressionConditionKind.Kill, 6.5f),
            new ProgressionCondition("Eitr", "Found Refined eitr", ProgressionConditionKind.Material),
            new ProgressionCondition(GlobalKeyType.DefeatedQueen, "Defeated the Queen", ProgressionConditionKind.Kill, 7.5f),
            new ProgressionCondition("FlametalNew", "Found Flametal", ProgressionConditionKind.Material),
            new ProgressionCondition(GlobalKeyType.DefeatedFader, "Defeated Fader", ProgressionConditionKind.Kill, 8.5f),
            new ProgressionCondition("Gold", "Found Gold", ProgressionConditionKind.Material),
            new ProgressionCondition(GlobalKeyType.DefeatedFrozenKing, "Defeated the Frozen King", ProgressionConditionKind.Kill, 9.5f),
            new ProgressionCondition(GlobalKeyType.KilledBat, "Killed a Bat", ProgressionConditionKind.Kill),
            new ProgressionCondition(GlobalKeyType.KilledTroll, "Killed a Troll", ProgressionConditionKind.Kill),
            new ProgressionCondition(GlobalKeyType.killedSurtling, "Killed a Surtling", ProgressionConditionKind.Kill),
        };

        // Case is ignored, like vanilla's own global keys (ZoneSystem.m_globalKeysValues).
        private static readonly Dictionary<string, ProgressionCondition> s_byId =
            All.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        /// <summary>The condition with this id (case ignored), or null for an empty or unknown one.</summary>
        public static ProgressionCondition Find(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            return s_byId.TryGetValue(id, out ProgressionCondition condition) ? condition : null;
        }
    }
}
