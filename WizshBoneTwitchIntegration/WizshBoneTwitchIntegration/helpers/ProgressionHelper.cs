using System;
using System.Collections.Generic;
using System.Linq;
using Jotunn.Managers;
using UnityEngine;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// The only place that answers "has this player reached condition X" (<see cref="ProgressionConditions"/>) and works
    /// out the boss tier. Kills come from the character's own kill stats, or from the world keys when the profile
    /// setting <c>progressionPerPlayer</c> is off; materials always from what the character knows. Both of the
    /// character's own sources are saved with the character, so they count in every world it has played.
    /// </summary>
    internal static class ProgressionHelper
    {
        /// <summary>
        /// Raised when what this player has reached may have changed: a kill, a new material, a world key, the local
        /// player spawning, the setting changing. Static because it outlives the world's components.
        /// </summary>
        public static event Action Changed;

        // Kill condition id -> the creature names (Character.m_name) whose kill counts for it.
        private static readonly Dictionary<string, HashSet<string>> s_enemyNames =
            new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        // Material condition id -> the item's shared name (ItemDrop.ItemData.SharedData.m_name).
        private static readonly Dictionary<string, string> s_materialNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Condition id -> its icon in the UI: a kill's trophy, a material's own item icon.
        private static readonly Dictionary<string, Sprite> s_icons =
            new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Whether the conditions can be checked: materials are only known while the local player exists, so not while
        /// dead or loading. One rule for every kind, so a check never mixes a real answer with a missing one.
        /// </summary>
        public static bool IsReady => Game.instance != null && Player.m_localPlayer != null;

        public static void NotifyChanged()
        {
            try
            {
                Changed?.Invoke();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ProgressionHelper.Changed handler failed: " + e);
            }
        }

        /// <summary>
        /// Hook target for <c>PrefabManager.OnPrefabsRegistered</c> (like RedeemPrefabCatalog.BuildPrefabCatalogs, whose
        /// reasons apply here too). Looks up what each condition is checked against, once:
        /// a kill's creatures are the prefabs vanilla itself sets that world key for when they die
        /// (<c>Character.m_defeatSetGlobalKey</c>), so a boss with several phases counts by the one that sets it; a
        /// material's name is its item prefab's. A condition with nothing found is warned about and never counts.
        /// </summary>
        public static void ResolveSources()
        {
            PrefabManager.OnPrefabsRegistered -= ResolveSources;

            if (ZNetScene.instance == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] ProgressionHelper: ZNetScene not ready at OnPrefabsRegistered, kill and material conditions will never count.");
                return;
            }

            s_enemyNames.Clear();
            s_materialNames.Clear();
            s_icons.Clear();

            foreach (string name in ZNetScene.instance.GetPrefabNames())
            {
                GameObject prefab = PrefabManager.Instance.GetPrefab(name);
                Character character = prefab != null ? prefab.GetComponent<Character>() : null;

                if (character == null || string.IsNullOrEmpty(character.m_defeatSetGlobalKey) || string.IsNullOrEmpty(character.m_name))
                    continue;

                ProgressionCondition condition = ProgressionConditions.Find(character.m_defeatSetGlobalKey);

                if (condition == null || condition.Kind != ProgressionConditionKind.Kill)
                    continue;

                if (!s_enemyNames.TryGetValue(condition.Id, out HashSet<string> names))
                    s_enemyNames[condition.Id] = names = new HashSet<string>();

                names.Add(character.m_name);

                // A boss with several phases may have several creatures setting the key: the first one with a trophy.
                if (!s_icons.ContainsKey(condition.Id))
                {
                    Sprite trophy = FindTrophyIcon(prefab);
                    if (trophy != null)
                        s_icons[condition.Id] = trophy;
                }
            }

            foreach (ProgressionCondition condition in ProgressionConditions.All)
            {
                if (condition.Kind == ProgressionConditionKind.Material)
                {
                    GameObject prefab = PrefabManager.Instance.GetPrefab(condition.Id);
                    ItemDrop.ItemData itemData = prefab != null ? prefab.GetComponent<ItemDrop>()?.m_itemData : null;
                    string sharedName = itemData?.m_shared?.m_name;

                    if (string.IsNullOrEmpty(sharedName))
                        Jotunn.Logger.LogWarning($"[WBTI] Condition '{condition.Label}': no item prefab '{condition.Id}' found, it will never count.");
                    else
                        s_materialNames[condition.Id] = sharedName;

                    Sprite icon = itemData?.m_shared != null ? itemData.GetIcon() : null;
                    if (icon != null)
                        s_icons[condition.Id] = icon;
                }
                else if (!s_enemyNames.ContainsKey(condition.Id))
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Condition '{condition.Label}': no creature sets world key '{condition.Id}', the per-player kill will never count.");
                }

                if (!s_icons.ContainsKey(condition.Id))
                    Jotunn.Logger.LogWarning($"[WBTI] Condition '{condition.Label}': no icon found, it is shown without one.");
            }
        }

        // The icon of the trophy in a creature prefab's drops, or null when it drops none.
        private static Sprite FindTrophyIcon(GameObject creaturePrefab)
        {
            CharacterDrop drops = creaturePrefab.GetComponent<CharacterDrop>();

            if (drops == null || drops.m_drops == null)
                return null;

            foreach (CharacterDrop.Drop drop in drops.m_drops)
            {
                ItemDrop.ItemData itemData = drop?.m_prefab != null ? drop.m_prefab.GetComponent<ItemDrop>()?.m_itemData : null;

                if (itemData?.m_shared != null && itemData.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Trophy)
                    return itemData.GetIcon();
            }

            return null;
        }

        /// <summary>The icon of condition <paramref name="id"/> (a boss's trophy, a material's item), or null when none was found.</summary>
        public static Sprite GetIcon(string id)
        {
            return !string.IsNullOrEmpty(id) && s_icons.TryGetValue(id, out Sprite icon) ? icon : null;
        }

        /// <summary>Whether a kill's name is one a kill condition counts, i.e. whether that kill can change a condition.</summary>
        public static bool IsConditionKill(string enemyName)
        {
            return !string.IsNullOrEmpty(enemyName) && s_enemyNames.Values.Any(names => names.Contains(enemyName));
        }

        /// <summary>Whether a kill's name is one a boss condition (one with a tier) counts.</summary>
        public static bool IsConditionBossKill(string enemyName)
        {
            if (string.IsNullOrEmpty(enemyName))
                return false;

            return ProgressionConditions.All.Any(c => c.Tier > 0f && s_enemyNames.TryGetValue(c.Id, out HashSet<string> names) && names.Contains(enemyName));
        }

        /// <summary>How the kill of the creature that is dying on this game is credited (see <see cref="BeginDeath"/>).</summary>
        public class KillCredit
        {
            /// <summary>Not credited to anyone: a boss from a redeem.</summary>
            public bool withhold;

            /// <summary>The name the kill is credited under instead of Character.m_name, or null to keep that.</summary>
            public string name;
        }

        // The kill credit of the creature dying on this game right now, null for none or vanilla's own. Character.OnDeath
        // runs only on the creature's owner, and credits the kill from there under Character.m_name.
        private static KillCredit s_killCredit;

        /// <summary>The kill credit of the creature dying on this game right now, or null.</summary>
        public static KillCredit CurrentKillCredit => s_killCredit;

        public static bool WithholdsKillCredit => s_killCredit != null && s_killCredit.withhold;

        /// <summary>
        /// Called as <paramref name="character"/> starts dying on this game. For a creature that is claimed or from a redeem:
        /// - The kill is credited under its prefab's name (the real Eikthyr), not the viewer's name a claim or a redeem
        ///   rename put in Character.m_name (TwitchCreatureClaim.ApplyShownName, TwitchCreaturePersistentData.ApplyHumanoid).
        /// - A boss from a redeem is not credited at all, so it never counts for a per-player boss condition, just as it
        ///   never sets the world key (ApplyHumanoid clears m_defeatSetGlobalKey). A claimed wild boss is credited.
        /// Returns the previous credit, for <see cref="EndDeath"/>: a death can start another one before it ends.
        /// </summary>
        // The name swap works around claims and redeem renames writing the viewer's name into Character.m_name, which
        // vanilla also uses as the creature's identity. Decided 2026-12-19 to keep it. Considered: leave m_name alone and
        // show the viewer's name through a Character.GetHoverName postfix (vanilla's health bars, hover text and mount
        // HUD all use it), removing this swap and also fixing vanilla's other m_name comparisons (pheromones,
        // Tameable summon limit, BaseAI, Aoe m_hitSame). Rejected: it changes how every claimed or renamed creature is
        // named (ApplyShownName, ApplyHumanoid, the "!unclaim <name>" matching, TwitchCreatureInteract) and vanilla
        // messages built from m_name would show the species, so it risks breaking other places for little gain.
        public static KillCredit BeginDeath(Character character)
        {
            KillCredit previous = s_killCredit;
            s_killCredit = null;

            if (character == null || character is Player)
                return previous;

            ZNetView netView = character.GetComponent<ZNetView>();
            ZDO zdo = netView != null && netView.IsValid() ? netView.GetZDO() : null;

            if (zdo == null)
                return previous;

            bool isRedeemCreature = ClaimHelper.IsRedeemCreature(zdo);

            if (!isRedeemCreature && !Models.ClaimData.Read(zdo).IsClaimed)
                return previous;

            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(zdo.GetPrefab()) : null;
            string realName = prefab != null ? prefab.GetComponent<Character>()?.m_name : null;

            if (string.IsNullOrEmpty(realName))
            {
                Jotunn.Logger.LogWarning($"[WBTI] No prefab name found for dying creature {character.name}, its kill is credited as {character.m_name}.");
                realName = character.m_name;
            }

            s_killCredit = new KillCredit
            {
                withhold = isRedeemCreature && IsConditionBossKill(realName),
                name = realName,
            };

            return previous;
        }

        /// <summary>Called when the death that <see cref="BeginDeath"/> started has ended, also when it threw.</summary>
        public static void EndDeath(KillCredit previous)
        {
            s_killCredit = previous;
        }

        /// <summary>
        /// For the kill credit calls (Game.RegisterKill, Game.RPC_RegisterKill): false when the kill must not be credited,
        /// otherwise true, with <paramref name="enemyName"/> set to the name the kill is credited under.
        /// </summary>
        public static bool ApplyKillCredit(ref string enemyName)
        {
            KillCredit credit = s_killCredit;

            if (credit == null)
                return true;

            if (credit.withhold)
                return false;

            if (credit.name != null)
                enemyName = credit.name;

            return true;
        }

        /// <summary>Whether an item's shared name is one a material condition counts.</summary>
        public static bool IsConditionMaterial(string sharedName)
        {
            return !string.IsNullOrEmpty(sharedName) && s_materialNames.ContainsValue(sharedName);
        }

        /// <summary>The creature names every kill condition counts, for clearing them from the kill stats.</summary>
        public static IEnumerable<string> GetConditionEnemyNames()
        {
            return s_enemyNames.Values.SelectMany(names => names).Distinct();
        }

        /// <summary>The item shared names every material condition counts.</summary>
        public static IEnumerable<string> GetConditionMaterialNames()
        {
            return s_materialNames.Values;
        }

        /// <summary>Whether this player has reached condition <paramref name="id"/>. False for an empty or unknown id.</summary>
        public static bool IsMet(string id)
        {
            ProgressionCondition condition = ProgressionConditions.Find(id);

            if (condition == null)
                return false;

            if (condition.Kind == ProgressionConditionKind.Material)
                return HasMaterial(condition.Id);

            if (!ProfileSettingsHelper.Current.progressionPerPlayer)
                return ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(condition.Id);

            return HasKilled(condition.Id);
        }

        // The character's own kill count (PlayerProfile.IncrementStatEnemy, which Game.RPC_RegisterKill calls on the game
        // of every player who hit the creature).
        private static bool HasKilled(string id)
        {
            Dictionary<string, float> kills = Game.instance?.GetPlayerProfile()?.m_playerStats?[0]?.m_enemyStats?[0];

            if (kills == null || !s_enemyNames.TryGetValue(id, out HashSet<string> names))
                return false;

            return names.Any(name => kills.TryGetValue(name, out float count) && count > 0f);
        }

        private static bool HasMaterial(string id)
        {
            return Player.m_localPlayer != null
                && s_materialNames.TryGetValue(id, out string sharedName)
                && Player.m_localPlayer.IsMaterialKnown(sharedName);
        }

        /// <summary>
        /// Whether something with these conditions is allowed now: not when its lock condition is met, and otherwise
        /// only once its unlock condition is (or always, without one). With <paramref name="assumeId"/> set, that
        /// condition counts as met too, which answers what would be allowed once it is (e.g. after the next boss).
        /// </summary>
        public static bool IsAllowed(string unlock, string lockCondition, string assumeId = null)
        {
            return IsAllowedBy(unlock, lockCondition, id => (assumeId != null && string.Equals(id, assumeId, StringComparison.OrdinalIgnoreCase)) || IsMet(id));
        }

        /// <summary>The rule of <see cref="IsAllowed(string, string, string)"/>, with <paramref name="isMet"/> saying which conditions are met.</summary>
        public static bool IsAllowedBy(string unlock, string lockCondition, Func<string, bool> isMet)
        {
            if (!string.IsNullOrEmpty(lockCondition) && isMet(lockCondition))
                return false;

            return string.IsNullOrEmpty(unlock) || isMet(unlock);
        }

        /// <summary>The ids of every condition this player has reached now.</summary>
        public static HashSet<string> GetMetConditions()
        {
            return new HashSet<string>(ProgressionConditions.All.Where(c => IsMet(c.Id)).Select(c => c.Id), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The tier of the strongest boss this player has defeated; 1 with none.</summary>
        public static float GetPlayerTier()
        {
            return GetTier(IsMet);
        }

        /// <summary>The tier of the strongest boss among the met conditions (<paramref name="isMet"/>); 1 with none.</summary>
        public static float GetTier(Func<string, bool> isMet)
        {
            float tier = 1f;

            foreach (ProgressionCondition condition in ProgressionConditions.All)
            {
                if (condition.Tier > tier && isMet(condition.Id))
                    tier = condition.Tier;
            }

            return tier;
        }
    }
}
