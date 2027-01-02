using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal class SurpriseChestHelper
    {
        public static void SpawnSupriseChest(GameObject prefab, SurpriseChestData chestData, CustomRewardEvent customRewardEvent, bool ignoreWard)
        {
            Transform transform = Player.m_localPlayer.transform;

            // "Random" is used here instead of a fixed offset like "InFrontOfPlayer": both now
            // get the same floor+ceiling+obstruction validation, but "Random" also gets several
            // tries at different nearby spots before falling back to on-player, so one fixed
            // point landing past a thin dungeon wall/railing doesn't end the search early.
            Vector3 spawnPosition = TransformHelper.UpdateSpawnLocation(chestData.position, transform, chestData.positionOffset, avoidSafeZones: !ignoreWard);

            Quaternion spawnRotation = chestData.facePlayer
                ? TransformHelper.FacePlayer(spawnPosition, transform.rotation)
                : TransformHelper.RandomFacing();

            GameObject chest = ZNetViewHelper.Instantiate(prefab, spawnPosition, spawnRotation);
            TwitchSurpriseChest surpriseChest = chest.GetComponent<TwitchSurpriseChest>();
            surpriseChest.Init(RollLoot(chestData, ignoreWard), customRewardEvent, ignoreWard);
        }

        /// <summary>
        /// The chest's own copy of its settings, with the loot already picked: <c>items</c> holds exactly what will
        /// come out, in order, and <c>random</c> is off. Picked when the chest spawns, so reloading can't change it and
        /// the chest works for players without the redeem. The redeem's own data is never touched.
        /// </summary>
        public static SurpriseChestData RollLoot(SurpriseChestData chestData, bool ignoreWard)
        {
            SurpriseChestData rolled = chestData.DeepClone<SurpriseChestData>();

            rolled.items = rolled.items == null
                ? new List<SurpriseChestSpawnData>()
                : PickLoot(GetEligibleItems(rolled.items, ignoreWard), rolled.random, rolled.amount);
            rolled.random = false;

            return rolled;
        }

        /// <summary>
        /// Decides what comes out of the chest: <paramref name="amount"/> weighted picks when random is on, otherwise
        /// every eligible entry once. A creature entry is taken out of the eligible list once its Max
        /// spawned limit is reached - by the creatures already alive near the player plus the creatures
        /// earlier picks of this same draw will spawn (they don't exist yet, as spawning is delayed).
        /// Item entries have no limit. Entries that would spawn nothing (creature amount or item stack of 0)
        /// are never picked. With random on, the draw stops early if nothing eligible is left.
        /// </summary>
        private static List<SurpriseChestSpawnData> PickLoot(List<SurpriseChestSpawnData> eligibleItems, bool random, int amount)
        {
            List<SurpriseChestSpawnData> picks = new List<SurpriseChestSpawnData>();
            LootDraw draw = new LootDraw();

            if (!random)
            {
                foreach (SurpriseChestSpawnData entry in eligibleItems)
                {
                    if (!draw.IsSpawnable(entry))
                        continue;

                    picks.Add(entry);
                    draw.AddPlanned(entry);
                }

                return picks;
            }

            List<SurpriseChestSpawnData> pool = new List<SurpriseChestSpawnData>(eligibleItems);

            for (int i = 0; i < amount; i++)
            {
                pool.RemoveAll(entry => !draw.IsSpawnable(entry));

                if (pool.Count == 0)
                    break;

                SurpriseChestSpawnData pick = PickWeighted(pool);
                picks.Add(pick);
                draw.AddPlanned(pick);
            }

            return picks;
        }

        /// <summary>
        /// Picks one entry with probability proportional to its <see cref="SurpriseChestSpawnData.weight"/>
        /// (weights &lt;= 0 are never picked). Falls back to a uniform pick if every weight is 0, so a
        /// misconfigured chest still spawns something instead of nothing.
        /// </summary>
        private static SurpriseChestSpawnData PickWeighted(List<SurpriseChestSpawnData> candidates)
        {
            float total = 0f;
            foreach (SurpriseChestSpawnData candidate in candidates)
                total += Mathf.Max(0f, candidate.weight);

            if (total <= 0f)
                return candidates[Random.Range(0, candidates.Count)];

            float roll = Random.value * total;
            SurpriseChestSpawnData lastPickable = null;

            foreach (SurpriseChestSpawnData candidate in candidates)
            {
                if (candidate.weight <= 0f)
                    continue;

                lastPickable = candidate;
                roll -= candidate.weight;
                if (roll < 0f)
                    return candidate;
            }

            // Float rounding can leave the roll just above zero after the last entry.
            return lastPickable;
        }

        /// <summary>
        /// Whether the chest would still have something to spawn right now: the condition, dungeon and safe zone filters
        /// (<see cref="GetEligibleItems"/>) plus the Max spawned limit leave at least one entry. Checked by
        /// the redeem before the chest spawns, so a chest with nothing left can still be refunded. A chest
        /// with no configured entries at all has no loot either.
        /// </summary>
        public static bool HasEligibleLoot(SurpriseChestData chestData, bool ignoreWard)
        {
            if (chestData == null || chestData.items == null || chestData.items.Count == 0)
                return false;

            // With random on the chest makes `amount` picks, so an amount of 0 hands out nothing.
            if (chestData.random && chestData.amount <= 0)
                return false;

            LootDraw draw = new LootDraw();

            foreach (SurpriseChestSpawnData entry in GetEligibleItems(chestData.items, ignoreWard))
            {
                if (draw.IsSpawnable(entry))
                    return true;
            }

            return false;
        }

        private static bool SpawnsAnything(SurpriseChestSpawnData entry)
        {
            if (entry.itemData != null && entry.itemData.amount > 0)
                return true;

            return entry.creatureData != null && entry.creatureData.Exists(creature => creature.amount > 0);
        }

        /// <summary>
        /// Returns the chest's configured items, minus any creatures their conditions don't allow now, any with a fixed
        /// world position inside a safe zone (unless <paramref name="ignoreWard"/>) and,
        /// in a dungeon, any dungeon-forbidden creatures, so such a roll can never happen (rather than
        /// silently spawning nothing once picked). Items are only cloned/modified when something actually
        /// needs stripping; an item is dropped entirely only if that would leave it with nothing left to spawn.
        /// </summary>
        public static List<SurpriseChestSpawnData> GetEligibleItems(List<SurpriseChestSpawnData> items, bool ignoreWard)
        {
            List<string> forbidden = Player.m_localPlayer.InInterior()
                ? CreatureHelper.GetDungeonForbiddenCreatures()
                : new List<string>();
            List<SurpriseChestSpawnData> eligible = new List<SurpriseChestSpawnData>();

            foreach (SurpriseChestSpawnData item in items)
            {
                if (item.creatureData == null)
                {
                    eligible.Add(item);
                    continue;
                }

                List<CreatureData> allowedCreatures = CreatureHelper.FindAllowedByConditions(item.creatureData)
                    .FindAll(c => !forbidden.Contains(c.prefabName) && (ignoreWard || !CreatureHelper.IsWorldPositionInSafeZone(c)));

                if (allowedCreatures.Count == item.creatureData.Count)
                {
                    eligible.Add(item);
                    continue;
                }

                if (allowedCreatures.Count == 0 && item.itemData == null)
                    continue;

                SurpriseChestSpawnData filtered = item.Clone<SurpriseChestSpawnData>();
                filtered.creatureData = allowedCreatures;
                eligible.Add(filtered);
            }

            return eligible;
        }

        /// <summary>
        /// The state of one loot draw (or of the redeem-time eligibility check): which entries can still
        /// come out, given the Max spawned limits. Counting the redeem-spawned creatures near the player
        /// scans every AI in the world, so the count per prefab is looked up once and cached here, and
        /// creatures earlier picks of the same draw will spawn (they don't exist yet) are tracked in
        /// <see cref="AddPlanned"/>. Create a fresh one per draw.
        /// </summary>
        public class LootDraw
        {
            private readonly Dictionary<string, int> m_existing = new Dictionary<string, int>();
            private readonly Dictionary<string, int> m_planned = new Dictionary<string, int>();

            /// <summary>
            /// Whether <paramref name="entry"/> would actually hand out something: it spawns at least one
            /// creature (amount above 0) or an item stack (size above 0), and isn't capped by Max spawned.
            /// Capped is judged per entry, so a hand-edited entry holding both a creature and an item is
            /// dropped whole when its creature is capped; the form never produces such an entry. An
            /// item-only entry is never capped, so items keep a chest valid even when every creature
            /// entry was removed.
            /// </summary>
            public bool IsSpawnable(SurpriseChestSpawnData entry)
            {
                return SpawnsAnything(entry) && !IsAtMaxSpawned(entry);
            }

            /// <summary>Records the creatures <paramref name="entry"/> will spawn, so later checks count them.</summary>
            public void AddPlanned(SurpriseChestSpawnData entry)
            {
                if (entry.creatureData == null)
                    return;

                foreach (CreatureData creature in entry.creatureData)
                {
                    if (creature.amount <= 0)
                        continue;

                    m_planned.TryGetValue(creature.prefabName, out int alreadyPlanned);
                    m_planned[creature.prefabName] = alreadyPlanned + creature.amount;
                }
            }

            // Whether any creature of the entry has reached its Max spawned limit, counting the creatures
            // alive near the player (cached) plus the planned ones.
            private bool IsAtMaxSpawned(SurpriseChestSpawnData entry)
            {
                if (entry.creatureData == null)
                    return false;

                foreach (CreatureData creature in entry.creatureData)
                {
                    m_planned.TryGetValue(creature.prefabName, out int alsoPlanned);

                    if (CreatureHelper.IsAtMaxSpawned(creature, alsoPlanned, m_existing))
                        return true;
                }

                return false;
            }
        }
    }
}
