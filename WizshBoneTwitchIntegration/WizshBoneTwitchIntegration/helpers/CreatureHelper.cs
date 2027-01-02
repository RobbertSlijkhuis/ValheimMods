using HarmonyLib;
using Jotunn.Managers;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Exceptions;
using WizshBoneTwitchIntegration.Extensions;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal class CreatureHelper
    {
        public static int hallucinationCount = 0;
        private static Dictionary<string, ValheimCreature> _valheimCreatures;
        public static Dictionary<string, ValheimCreature> valheimCreatures
        {
            get
            {
                if (_valheimCreatures == null)
                    _valheimCreatures = BuildValheimCreatures();
                return _valheimCreatures;
            }
        }

        private static Dictionary<string, ValheimCreature> BuildValheimCreatures()
        {
            var e = WizshBoneTwitchIntegration.Instance.effectLists;
            return new Dictionary<string, ValheimCreature>
            {
                // MEADOWS
                { ValheimCreatureType.Boar, new ValheimCreature(1.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Boar_piggy, new ValheimCreature(1.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Deer, new ValheimCreature(1.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Deer_White, new ValheimCreature(1.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Eikthyr, new ValheimCreature(1.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Greyling, new ValheimCreature(1.1f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Neck, new ValheimCreature(1.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_Meadows, new ValheimCreature(1.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_Meadows_noarcher, new ValheimCreature(1.2f, e.SpawnEffectSmall) },

                // BLACK FOREST
                { ValheimCreatureType.Bjorn, new ValheimCreature(2.8f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Ghost, new ValheimCreature(2.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Greydwarf, new ValheimCreature(2.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Greydwarf_Elite, new ValheimCreature(2.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Greydwarf_Shaman, new ValheimCreature(2.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Serpent, new ValheimCreature(2.2f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Skeleton, new ValheimCreature(2.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_Friendly, new ValheimCreature(2.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_NoArcher, new ValheimCreature(2.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_Poison, new ValheimCreature(2.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.TheElder, new ValheimCreature(2.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Troll, new ValheimCreature(2.6f, e.SpawnEffectMedium) },

                // SWAMP
                { ValheimCreatureType.Abomination, new ValheimCreature(3.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Bat_Swamp, new ValheimCreature(3.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Blob, new ValheimCreature(3.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.BlobElite, new ValheimCreature(3.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.BogWitchKvastur, new ValheimCreature(3.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Bonemass, new ValheimCreature(3.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Draugr, new ValheimCreature(3.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Draugr_Elite, new ValheimCreature(3.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Draugr_Ranged, new ValheimCreature(3.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Leech, new ValheimCreature(3.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_Swamps, new ValheimCreature(3.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_Swamps_noarcher, new ValheimCreature(3.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Surtling, new ValheimCreature(3.5f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Wraith, new ValheimCreature(3.6f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Writhan, new ValheimCreature(3.2f, e.SpawnEffectSmall) },

                // MOUNTAIN
                { ValheimCreatureType.Bat, new ValheimCreature(4.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.BlobFrost, new ValheimCreature(4.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Fenring, new ValheimCreature(4.3f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Fenring_Cultist, new ValheimCreature(4.6f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Hatchling, new ValheimCreature(4.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Leech_cave, new ValheimCreature(4.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Moder, new ValheimCreature(4.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Skeleton_Mountains, new ValheimCreature(4.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_Mountains_noarcher, new ValheimCreature(4.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.StoneGolem, new ValheimCreature(4.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Ulv, new ValheimCreature(4.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Wolf, new ValheimCreature(4.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Wolf_cub, new ValheimCreature(4.2f, e.SpawnEffectSmall) },

                // PLAINS
                { ValheimCreatureType.BlobTar, new ValheimCreature(5.3f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Chicken, new ValheimCreature(5.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Deathsquito, new ValheimCreature(5.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Goblin, new ValheimCreature(5.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.GoblinArcher, new ValheimCreature(5.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.GoblinBrute, new ValheimCreature(5.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.GoblinShaman, new ValheimCreature(5.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Hare, new ValheimCreature(5.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Hen, new ValheimCreature(5.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Lox, new ValheimCreature(5.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Lox_Calf, new ValheimCreature(5.6f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Unbjorn, new ValheimCreature(5.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Yagluth, new ValheimCreature(5.6f, e.SpawnEffectMedium) },

                // MISTLANDS
                { ValheimCreatureType.Dverger, new ValheimCreature(6.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.DvergerMage, new ValheimCreature(6.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.DvergerMageFire, new ValheimCreature(6.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.DvergerMageIce, new ValheimCreature(6.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.DvergerMageSupport, new ValheimCreature(6.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Gjall, new ValheimCreature(6.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Mistile, new ValheimCreature(6.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Queen, new ValheimCreature(6.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Seeker, new ValheimCreature(6.3f, e.SpawnEffectSmall) },
                { ValheimCreatureType.SeekerBrood, new ValheimCreature(6.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.SeekerBrute, new ValheimCreature(6.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Tick, new ValheimCreature(6.2f, e.SpawnEffectSmall) },

                // ASHLANDS
                { ValheimCreatureType.Asksvin, new ValheimCreature(7.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Asksvin_hatchling, new ValheimCreature(7.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.BlobLava, new ValheimCreature(7.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.BonemawSerpent, new ValheimCreature(7.2f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Charred_Archer, new ValheimCreature(7.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Charred_Archer_Fader, new ValheimCreature(7.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Charred_Mage, new ValheimCreature(7.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Charred_Melee, new ValheimCreature(7.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Charred_Melee_Fader, new ValheimCreature(7.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Charred_Twitcher, new ValheimCreature(7.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Charred_Twitcher_Summoned, new ValheimCreature(7.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.DvergerAshlands, new ValheimCreature(7.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Fader, new ValheimCreature(7.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.FallenValkyrie, new ValheimCreature(7.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.LordReto, new ValheimCreature(7.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Morgen, new ValheimCreature(7.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Morgen_NonSleeping, new ValheimCreature(7.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Troll_Summoned, new ValheimCreature(7.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Volture, new ValheimCreature(7.3f, e.SpawnEffectMedium) },

                // DEEP NORTH
                { ValheimCreatureType.Barka, new ValheimCreature(8.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Bjorn_spiritcaller, new ValheimCreature(8.0f, e.SpawnEffectMedium) },
                { ValheimCreatureType.BlobAspect, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.BlobMork, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.BlobMorkMini, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Boar_spiritcaller, new ValheimCreature(8.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.DvergerDeepNorth, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Elaking, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.ElakingLantern, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.ElakingMole, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.FallenWarrior, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.FrostWisp, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.FrostWisp_Storm, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.FrozenKing, new ValheimCreature(8.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.FrozenKing_p2, new ValheimCreature(8.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.FrozenKing_p3, new ValheimCreature(8.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Frysling, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Ghost_old, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Ghost_Void, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.GoblinDeepNorth, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Greydwarf_Frozen, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Greydwarf_Shaman_Frozen, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.JotunWarrior, new ValheimCreature(8.4f, e.SpawnEffectMedium) },
                { ValheimCreatureType.JotunWarriorDualWield, new ValheimCreature(8.4f, e.SpawnEffectMedium) },
                { ValheimCreatureType.JotunWitch, new ValheimCreature(8.4f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Moose, new ValheimCreature(8.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Moose_calf, new ValheimCreature(8.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Moose_spiritcaller, new ValheimCreature(8.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Seal, new ValheimCreature(8.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Seal_Pup, new ValheimCreature(8.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.ShadowPerson, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_aspect, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_DeepNorth, new ValheimCreature(8.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.TrollFrost, new ValheimCreature(8.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Wolf_spiritcaller, new ValheimCreature(8.0f, e.SpawnEffectSmall) },

                // HILDIR'S CHEST BOSSES
                { ValheimCreatureType.Fenring_Cultist_Hildir, new ValheimCreature(4.6f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Fenring_Cultist_Hildir_nochest, new ValheimCreature(4.6f, e.SpawnEffectSmall) },
                { ValheimCreatureType.GoblinBruteBros, new ValheimCreature(5.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.GoblinBruteBros_nochest, new ValheimCreature(5.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.GoblinBrute_Hildir, new ValheimCreature(5.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.GoblinShaman_Hildir, new ValheimCreature(5.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.GoblinShaman_Hildir_nochest, new ValheimCreature(5.4f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_Hildir, new ValheimCreature(2.2f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Skeleton_Hildir_nochest, new ValheimCreature(2.2f, e.SpawnEffectSmall) },

                // ROOTS
                { ValheimCreatureType.SummonedRoot, new ValheimCreature(3.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Tendril, new ValheimCreature(3.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Tendril_back, new ValheimCreature(3.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.TentaRoot, new ValheimCreature(3.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.TentaRoot_wild, new ValheimCreature(3.0f, e.SpawnEffectSmall) },

                // ASPECTS
                { ValheimCreatureType.Aspect_Bonemass, new ValheimCreature(3.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Aspect_Eikthyr, new ValheimCreature(1.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Aspect_Elder, new ValheimCreature(2.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Aspect_Fader, new ValheimCreature(7.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Aspect_Moder, new ValheimCreature(4.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Aspect_SeekerQueen, new ValheimCreature(6.6f, e.SpawnEffectMedium) },
                { ValheimCreatureType.Aspect_TentaRoot, new ValheimCreature(3.0f, e.SpawnEffectSmall) },
                { ValheimCreatureType.Aspect_Yagluth, new ValheimCreature(5.6f, e.SpawnEffectMedium) },
            };
        }

        public static ValheimCreature GetValheimCreature(string name)
        {
            return valheimCreatures.GetValueSafe(name.Replace("(Clone)", ""));
        }

        // A handful of vanilla creature names (e.g. some Ashlands mobs) embed a "<color=orange>...
        // </color>" rich-text tag in m_name. That renders fine in in-game hover text (which supports
        // Unity rich text), but leaks through wherever a localized creature name is shown somewhere
        // that doesn't: Twitch chat echoes the literal tag as text, and it makes affected entries
        // stand out inconsistently in the creature prefab picker. Strip it for any such display use.
        private static readonly System.Text.RegularExpressions.Regex ColorTagPattern =
            new System.Text.RegularExpressions.Regex("</?color[^>]*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        public static string StripColorTags(string name)
        {
            return string.IsNullOrEmpty(name) ? name : ColorTagPattern.Replace(name, "");
        }

        public static void HandleSpawnCreatureRedeem(RedeemData redeem, CustomRewardEvent customRewardEvent, TwitchChat chat)
        {
            if (redeem.creatureData == null)
                throw new RedeemException("Could not find creature data for SpawnCreature", ExceptionType.Error);

            if (GetNrOfTwitchInstances(ProfileSettingsHelper.Current.creaturesMaxRadius) >= ProfileSettingsHelper.Current.creaturesMaxAmount)
            {
                customRewardEvent.RejectReason = "the maximum spawned creature limit has been reached!";
                throw new RedeemException("To many spawned creatures", ExceptionType.Warning);
            }

            // Before the random pick, so it can't land on a creature that then doesn't spawn.
            List<CreatureData> allowed = FindAllowedByConditions(redeem.creatureData.list);

            if (allowed.Count == 0)
            {
                customRewardEvent.RejectReason = "none of this redeem's creatures can spawn right now!";
                throw new RedeemException("None of the redeem's creatures are allowed by their conditions", ExceptionType.Warning);
            }

            List<CreatureData> spawnList = ResolveSpawnList(allowed, redeem.creatureData.random, customRewardEvent);

            if (Player.m_localPlayer.InInterior() && CancelRedeemCauseOfDungeon(spawnList))
            {
                customRewardEvent.RejectReason = "the streamer is inside a dungeon and this redeem is not allowed in dungeons!";
                throw new RedeemException("Player is in dungeon and redeem is not allowed", ExceptionType.Warning);
            }

            // A fixed world position has no other spot to try. Before the loop, so nothing has spawned yet when it is refunded.
            if (!redeem.ignoreWard && spawnList.Exists(c => c.amount > 0 && IsWorldPositionInSafeZone(c)))
            {
                customRewardEvent.RejectReason = "the spawn position is inside a Twitch safe zone!";
                throw new RedeemException("World position is in a safe zone", ExceptionType.Warning);
            }

            foreach (CreatureData creature in spawnList)
            {
                if (IsAtMaxSpawned(creature))
                {
                    customRewardEvent.RejectReason = $"the maximum spawned limit of {creature.prefabName} has been reached!";
                    throw new RedeemException("To many of the same spawned creatures", ExceptionType.Warning);
                }

                CreatureData toSpawn = creature;

                // The viewer's message only goes on the spawned creature, so the redeem keeps its own.
                if (redeem.userInput)
                {
                    toSpawn = creature.DeepClone<CreatureData>();
                    // By the viewer's ID: RedeemerName is the display name, which can differ from the login name in chat.
                    toSpawn.talkMessage = chat.GetLastMessageOfUser(customRewardEvent.RedeemerId, customRewardEvent.RedeemerName)?.message;
                }

                if (toSpawn.amount > 0)
                    SpawnCreatures(toSpawn, Player.m_localPlayer.transform, customRewardEvent, redeem.ignoreWard);
            }
        }

        // spawner and followPlayerName are only passed when the creature comes from something another player may have
        // spawned (a surprise chest). followPlayerName: the player a following creature follows, null for the local one.
        public static void SpawnCreature(CreatureData creatureData, Transform transform, CustomRewardEvent customRewardEvent, bool ignoreWard = false, float force = 0f, SpawnerSettings spawner = null, string followPlayerName = null)
        {
            GameObject prefab = PrefabManager.Instance.GetPrefab(creatureData.prefabName);

            if (prefab == null)
            {
                Jotunn.Logger.LogError("Could not find prefab to spawn");
                return;
            }

            Vector3 spawnPosition = transform.position;

            string positionType = creatureData.position;
            float positionRadius = creatureData.positionRadius;

            // A monster's configured roam radius doesn't make sense at full size in a cramped
            // dungeon room - cap it down indoors so retries land in the room more often. This is
            // tuning, not a safety requirement: TransformHelper's own floor/ceiling/obstruction
            // checks + fallback-to-player already guarantee a safe result for any radius.
            if (Player.m_localPlayer.InInterior())
                positionRadius = Mathf.Min(positionRadius, 10f);

            spawnPosition = positionType == SpawnPositionType.WorldPosition
                ? creatureData.positionOffset.ToVector()
                : TransformHelper.UpdateSpawnLocation(positionType, transform, creatureData.positionOffset, positionRadius, avoidSafeZones: !ignoreWard);

            // Only when there was no spot outside: a surprise chest that itself stands in a safe zone by now (a ward built
            // around it, a boat), or a fixed world position in one.
            if (!ignoreWard && TwitchSafeZone.IsPointInSafeZone(spawnPosition))
                return;

            Quaternion spawnRotation = creatureData.facePlayer
                ? TransformHelper.FacePlayer(spawnPosition, transform.rotation)
                : TransformHelper.RandomFacing();

            GameObject creature = ZNetViewHelper.Instantiate(prefab, spawnPosition, spawnRotation);
            MonsterAI monsterAI = creature.GetComponent<MonsterAI>();
            Humanoid humanoid = creature.GetComponent<Humanoid>();

            if (monsterAI == null)
            {
                ZNetViewHelper.Destroy(creature);
                throw new System.Exception("No monster AI available for creature spawn!");
            }

            if (humanoid == null)
            {
                ZNetViewHelper.Destroy(creature);
                throw new System.Exception("No humanoid available for creature spawn!");
            }

            // Init runs before SetData so TwitchCreatureClaim.m_originalName captures the true
            // pre-rename species name - SetData's ApplyHumanoid can rename the creature (via
            // creatureData.rename) and running it first would make m_originalName just capture
            // that already-renamed name instead, breaking !unclaim <name> matching against the
            // creature's real species (mirrors the ordering TwitchCreaturePersistentData.Awake()
            // already uses on reload: ReInit before ApplyCreatureData).
            TwitchCreatureClaim creatureClaim = creature.AddComponent<TwitchCreatureClaim>();
            creatureClaim.Init(creatureData, customRewardEvent);

            TwitchCreaturePersistentData persistentData = creature.AddComponent<TwitchCreaturePersistentData>();
            persistentData.SetData(customRewardEvent.RedeemerId, customRewardEvent.RedeemerName, creatureData, customRewardEvent.CustomRewardTitle, ignoreWard, redeemId: customRewardEvent.RedeemId, spawner: spawner, followPlayerName: followPlayerName);
            RedeemerTagHelper.Apply(creature, customRewardEvent);

            if (force > 0f)
            {
                Rigidbody rigidBody = creature.GetComponent<Rigidbody>();
                rigidBody.AddForce((transform.forward * force) + (transform.up * force), ForceMode.Acceleration);
            }

            monsterAI.StartCoroutine(monsterAI.WakeUpAfterDelay(1f));

            if (creatureData.facePlayer)
                monsterAI.LookAt(transform.position);

            if (creatureData.announceMessage != null)
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, MessageHelper.ParseVariables("{{user}}", customRewardEvent.RedeemerName, creatureData.announceMessage), 3000);

            ValheimCreature valheimCreature = GetValheimCreature(creature.name);

            if (valheimCreature == null)
            {
                Jotunn.Logger.LogWarning($"No ValheimCreature entry found for {creature.name}, skipping spawn effect.");
                return;
            }

            valheimCreature.spawnEffects.Create(creature.transform.position, creature.transform.rotation);
        }

        /// <summary>
        /// What Character.Awake multiplies a creature's root scale by for the world settings: EnemySpeedSize (not in a
        /// dungeon) and WorldLevel. 1 on a world with the default settings. Computed the same way, so it doesn't matter
        /// whether Character.Awake has run yet.
        /// </summary>
        public static float GetWorldScaleFactor(Character character)
        {
            float factor = 1f;

            if (character == null || character.IsPlayer())
                return factor;

            if (Game.m_enemySpeedSize != 1f && !character.InInterior())
                factor *= Game.m_enemySpeedSize;

            if (Game.m_worldLevel > 0 && Game.instance != null)
                factor *= 1f + Game.m_worldLevel * Game.instance.m_worldLevelEnemyMoveSpeedMultiplier;

            return factor;
        }

        public static void SpawnCreatures(CreatureData creatureData, Transform transform, CustomRewardEvent customRewardEvent, bool ignoreWard = false, float force = 0f, SpawnerSettings spawner = null, string followPlayerName = null)
        {
            for (int i = 0; i < creatureData.amount; i++)
            {
                SpawnCreature(creatureData, transform, customRewardEvent, ignoreWard, force, spawner, followPlayerName);
            }
        }

        public static CreatureData GetRandomCreatureData(List<CreatureData> creatureList)
        {
            int index = Random.Range(0, creatureList.Count);
            return creatureList[index];
        }

        public static void ScaleHitDamage(ref HitData hit, float scale)
        {

            hit.m_damage.m_blunt *= scale;
            hit.m_damage.m_slash *= scale;
            hit.m_damage.m_pierce *= scale;

            hit.m_damage.m_fire *= scale;
            hit.m_damage.m_frost *= scale;
            hit.m_damage.m_lightning *= scale;
            hit.m_damage.m_poison *= scale;
            hit.m_damage.m_spirit *= scale;

            // These don't hurt a player's health, but the magic shield (SE_Shield) counts them too.
            hit.m_damage.m_chop *= scale;
            hit.m_damage.m_pickaxe *= scale;

        }

        /// <summary>
        /// Calculates a linear health/damage multiplier based on the tier gap between
        /// the player and the creature.
        /// Returns <c>1.0</c> when both are in the same biome band (no scaling applied).
        /// A positive delta (creature below player) scales the stat <b>up</b>;
        /// a negative delta (creature above player) scales it <b>down</b>.
        /// <c>percentagePerTier</c> is the fraction applied per unit of tier difference,
        /// e.g. <c>0.15</c> = 15% per tier.
        /// </summary>
        public static float CalculateScale(float playerTier, float creatureTier, float percentagePerTier)
        {
            // Same biome band — leave the creature completely untouched
            if (Mathf.Floor(playerTier) == Mathf.Floor(creatureTier))
                return 1f;

            float delta = playerTier - creatureTier;
            float scale = 1f + (delta * percentagePerTier);

            // Never reduce below 10% or scale past 500% to avoid absurd edge cases
            return Mathf.Clamp(scale, 0.1f, 5f);
        }

        // Creatures summoned by another creature's own vanilla SpawnAbility (a Warlock/Oozer/Gjall's
        // reinforcements) bypass CreatureHelper.SpawnCreature entirely - SpawnAbility.Spawn() calls
        // UnityEngine.Object.Instantiate directly, so the child never gets TwitchCreaturePersistentData/
        // TwitchCreatureClaim and is invisible to both health scaling and CharacterDamage_Prefix's
        // damage scaling. TryResolveParentCreatureData + ApplyInheritedScaling (called from
        // SpawnAbilityExtension.Spawn2, via SpawnAbilityPatchesWBTI which only redirects there when
        // the summoning creature is itself a Twitch spawn) make the child an actual tracked spawn
        // too, inheriting everything the parent's own redeem configured (color, rename, health/damage
        // scale, etc.) under the child's own real prefab identity.

        /// <summary>
        /// Hands back the settings the summoning creature carries, so its children can inherit them.
        /// Returns false (nothing to inherit) when it has none - e.g. a wild creature only
        /// claim:-renamed via chat - or when it came from a redeem shower, which configures no creature.
        /// </summary>
        public static bool TryResolveParentCreatureData(Character owner, out CreatureData parentCreatureData, out string redeemerName, out string redeemTitle, out string redeemId, out bool ignoreWard, out SpawnerSettings spawner)
        {
            parentCreatureData = null;
            redeemerName = null;
            redeemTitle = null;
            redeemId = null;
            ignoreWard = false;
            spawner = null;

            TwitchCreaturePersistentData ownerData = owner?.gameObject.GetComponent<TwitchCreaturePersistentData>();

            if (ownerData == null || string.IsNullOrEmpty(ownerData.Settings?.prefabName))
                return false;

            parentCreatureData = ownerData.Settings;

            // Tamed in the game instead of by its redeem: its children are friendly too. On a copy, the summoner keeps its own.
            if (!parentCreatureData.friendly && owner.IsTamed())
            {
                parentCreatureData = parentCreatureData.Clone<CreatureData>();
                parentCreatureData.friendly = true;
            }

            redeemerName = ownerData.RedeemerName;
            redeemTitle = ownerData.RedeemTitle;
            redeemId = ownerData.RedeemId;
            ignoreWard = ownerData.m_ignoreWard;
            spawner = ownerData.Spawner;

            // A summoner saved without colors: the ones it shows on this game, saved on the child.
            spawner.viewerColors ??= ownerData.RedeemerColors;
            return true;
        }

        /// <summary>
        /// The CreatureData a summoned child inherits from its summoner: a clone of the summoner's
        /// under the child's own prefab identity. <c>size</c> is not inherited - it is relative to
        /// the prefab's own scale, so a 0.3 Gjall's ticks would come out 0.3 times their already
        /// small natural size; children keep their natural size.
        /// </summary>
        public static CreatureData CloneForChild(CreatureData parentCreatureData, string childPrefabName)
        {
            CreatureData childCreatureData = parentCreatureData.Clone<CreatureData>();
            childCreatureData.prefabName = childPrefabName;
            childCreatureData.size = 1f;
            return childCreatureData;
        }

        // MIGRATION(1.0.3): 1.0.2 creatures and redeems, "commandable". Remove with the other MIGRATION(1.0.3) parts.
        /// <summary>
        /// Whether the game itself makes <paramref name="prefabName"/> commandable once tamed (its prefab's
        /// <c>Tameable.m_commandable</c>). False while the prefabs aren't loaded (no <c>ZNetScene</c>).
        /// </summary>
        public static bool IsCommandablePrefab(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName) || ZNetScene.instance == null)
                return false;

            Tameable tameable = ZNetScene.instance.GetPrefab(prefabName)?.GetComponent<Tameable>();
            return tameable != null && tameable.m_commandable;
        }

        // MIGRATION(1.0.3): 1.0.2 creatures and redeems, "commandable". Remove with the other MIGRATION(1.0.3) parts.
        /// <summary>
        /// Gives <paramref name="creature"/> the "commandable" it had in 1.0.2: there, "commandable" off left the
        /// prefab's own setting in place, so a friendly creature the game makes commandable (a wolf) still was.
        /// 1.0.3 applies the setting as it is. Does nothing when it is already applied. Returns true if it changed.
        /// </summary>
        public static bool ApplyOldCommandable(CreatureData creature, string prefabName, System.Func<string, bool> isCommandablePrefab)
        {
            if (creature == null || !creature.friendly || creature.commandable || !isCommandablePrefab(prefabName))
                return false;

            creature.commandable = true;
            return true;
        }

        /// <summary>
        /// Makes <paramref name="child"/> (a creature just spawned by <paramref name="owner"/>'s own
        /// SpawnAbility) inherit <paramref name="parentCreatureData"/> - clones it, swaps in the
        /// child's own real prefab identity, and applies it the same way a direct redeem spawn would.
        /// </summary>
        public static void ApplyInheritedScaling(GameObject child, GameObject prefab, CreatureData parentCreatureData, string redeemerName, string redeemTitle, string redeemId, bool ignoreWard, SpawnerSettings spawner)
        {
            // SpawnAbility isn't creature-exclusive (e.g. an AOE puddle or projectile) - only
            // inherit onto actual creatures, same gate the redeem-shower Spawn2 overload uses.
            if (child.GetComponent<MonsterAI>() == null || child.GetComponent<Humanoid>() == null)
                return;

            CreatureData childCreatureData = CloneForChild(parentCreatureData, prefab.name);

            TwitchCreaturePersistentData childData = child.GetComponent<TwitchCreaturePersistentData>() ?? child.AddComponent<TwitchCreaturePersistentData>();
            childData.SetInherited(redeemerName, redeemTitle, redeemId, ignoreWard, spawner, childCreatureData);
        }

        public static void SetFollowInRadius(bool value)
        {
            Collider[] found = Physics.OverlapSphere(Player.m_localPlayer.transform.position, ProfileSettingsHelper.Current.creaturesFollowRadius, LayerMask.GetMask("character"));

            // A creature can have several colliders, but is asked once.
            HashSet<GameObject> handled = new HashSet<GameObject>();

            foreach (var item in found)
            {
                GameObject rootObject = item.transform.root.gameObject;

                if (!handled.Add(rootObject))
                    continue;

                TwitchCreaturePersistentData persistentData = rootObject.GetComponent<TwitchCreaturePersistentData>();

                if (persistentData != null)
                    persistentData.RequestFollow(value);
            }
        }

        // For the staff limit (see UnsummonMaxInstances_Transpiler): all loaded characters except those from a redeem.
        public static List<Character> GetCharactersForSummonLimit()
        {
            List<Character> characters = new List<Character>();

            foreach (Character character in Character.GetAllCharacters())
            {
                TwitchCreaturePersistentData persistentData = character.GetComponent<TwitchCreaturePersistentData>();

                if (persistentData == null || !persistentData.IsFromRedeem)
                    characters.Add(character);
            }

            return characters;
        }

        public static bool CancelRedeemCauseOfDungeon(List<CreatureData> creatures)
        {
            if (creatures == null)
                return false;

            List<string> notAllowedList = GetDungeonForbiddenCreatures();

            foreach (CreatureData creature in creatures)
            {
                if (notAllowedList.Contains(creature.prefabName))
                    return true;
            }

            return false;
        }

        public static List<string> GetDungeonForbiddenCreatures()
        {
            Location location = Location.GetZoneLocation(Player.m_localPlayer.transform.position);
            string dungeonType = location != null ? Utils.GetPrefabName(location.gameObject) : null;

            List<string> notAllowedList = new List<string>
            {
                ValheimCreatureType.Abomination,
                ValheimCreatureType.Bjorn,
                ValheimCreatureType.BonemawSerpent,
                ValheimCreatureType.Gjall,
                ValheimCreatureType.GoblinBrute,
                ValheimCreatureType.Greydwarf_Elite,
                ValheimCreatureType.Hatchling,
                ValheimCreatureType.Lox,
                ValheimCreatureType.SeekerBrute,
                ValheimCreatureType.Serpent,
                ValheimCreatureType.StoneGolem,
                ValheimCreatureType.Troll,
                ValheimCreatureType.Unbjorn,
                ValheimCreatureType.Morgen,
                ValheimCreatureType.Morgen_NonSleeping,
                ValheimCreatureType.Moose,
                ValheimCreatureType.Barka,
                ValheimCreatureType.JotunWarrior,
                ValheimCreatureType.JotunWarriorDualWield,
                ValheimCreatureType.JotunWitch,
                ValheimCreatureType.TrollFrost,
                ValheimCreatureType.Troll_Summoned,
                ValheimCreatureType.Volture,
                ValheimCreatureType.Moose_spiritcaller,
                ValheimCreatureType.Bjorn_spiritcaller,
            };

            switch (dungeonType)
            {
                case DungeonType.TrollCave:
                    notAllowedList.Remove(ValheimCreatureType.Troll);
                    notAllowedList.Remove(ValheimCreatureType.Troll_Summoned);
                    notAllowedList.Remove(ValheimCreatureType.TrollFrost);
                    break;
                case DungeonType.BearCave:
                    notAllowedList.Remove(ValheimCreatureType.Bjorn);
                    notAllowedList.Remove(ValheimCreatureType.Bjorn_spiritcaller);
                    break;
                case DungeonType.MorgenCave1:
                case DungeonType.MorgenCave2:
                case DungeonType.MorgenCave3:
                    notAllowedList.Remove(ValheimCreatureType.Morgen);
                    notAllowedList.Remove(ValheimCreatureType.Morgen_NonSleeping);
                    break;
                case DungeonType.FrostCave:
                case DungeonType.HowlingCavern:
                    notAllowedList.Remove(ValheimCreatureType.Bjorn);
                    notAllowedList.Remove(ValheimCreatureType.Bjorn_spiritcaller);
                    notAllowedList.Remove(ValheimCreatureType.Hatchling);
                    notAllowedList.Remove(ValheimCreatureType.GoblinBrute);
                    notAllowedList.Remove(ValheimCreatureType.Greydwarf_Elite);
                    notAllowedList.Remove(ValheimCreatureType.Moose);
                    notAllowedList.Remove(ValheimCreatureType.Moose_spiritcaller);
                    notAllowedList.Remove(ValheimCreatureType.SeekerBrute);
                    notAllowedList.Remove(ValheimCreatureType.StoneGolem);
                    notAllowedList.Remove(ValheimCreatureType.JotunWarrior);
                    notAllowedList.Remove(ValheimCreatureType.JotunWarriorDualWield);
                    notAllowedList.Remove(ValheimCreatureType.JotunWitch);
                    break;
                case DungeonType.InfestedMine1:
                case DungeonType.InfestedMine2:
                    notAllowedList.Remove(ValheimCreatureType.Bjorn);
                    notAllowedList.Remove(ValheimCreatureType.Bjorn_spiritcaller);
                    notAllowedList.Remove(ValheimCreatureType.Hatchling);
                    notAllowedList.Remove(ValheimCreatureType.GoblinBrute);
                    notAllowedList.Remove(ValheimCreatureType.Greydwarf_Elite);
                    notAllowedList.Remove(ValheimCreatureType.Moose);
                    notAllowedList.Remove(ValheimCreatureType.Moose_spiritcaller);
                    notAllowedList.Remove(ValheimCreatureType.SeekerBrute);
                    notAllowedList.Remove(ValheimCreatureType.StoneGolem);
                    notAllowedList.Remove(ValheimCreatureType.JotunWarrior);
                    notAllowedList.Remove(ValheimCreatureType.JotunWarriorDualWield);
                    notAllowedList.Remove(ValheimCreatureType.JotunWitch);
                    break;
                case DungeonType.Queen:
                    notAllowedList.Clear();
                    break;
            }

            return notAllowedList;
        }

        public static int GetNrOfTwitchInstances(float maxRange = 100f)
        {
            int num = 0;

            foreach (BaseAI creature in BaseAI.BaseAIInstances)
            {
                if (!ClaimHelper.CountsAsRedeemCreature(creature.gameObject))
                    continue;

                if (Player.m_localPlayer != null && maxRange > 0f && Vector3.Distance(Player.m_localPlayer.transform.position, creature.transform.position) > maxRange)
                    continue;

                num++;
            }

            return num;
        }

        public static int GetNrOfSpecificTwitchInstances(string prefabName, float maxRange = 100f)
        {
            int num = 0;

            foreach (BaseAI creature in BaseAI.BaseAIInstances)
            {
                if (!ClaimHelper.CountsAsRedeemCreature(creature.gameObject))
                    continue;

                if (creature.name != prefabName + "(Clone)")
                    continue;

                if (Player.m_localPlayer != null && maxRange > 0f && Vector3.Distance(Player.m_localPlayer.transform.position, creature.transform.position) > maxRange)
                    continue;

                num++;
            }

            return num;
        }

        /// <summary>
        /// Whether <paramref name="creature"/>'s Max spawned limit is already reached by the redeem-spawned
        /// creatures of its prefab near the player. <paramref name="alsoPlanned"/> counts creatures that
        /// are already decided to spawn but don't exist yet (e.g. earlier picks of the same surprise
        /// chest draw). A <c>maxSpawned</c> of 0 or less means no limit. Counting the existing creatures scans
        /// every AI in the world, so a caller checking many times in a row can pass <paramref name="existingCounts"/>
        /// (prefab name -> count) to look each prefab up only once.
        /// </summary>
        public static bool IsAtMaxSpawned(CreatureData creature, int alsoPlanned = 0, Dictionary<string, int> existingCounts = null)
        {
            if (creature.maxSpawned <= 0)
                return false;

            int existing;

            if (existingCounts == null)
            {
                existing = GetNrOfSpecificTwitchInstances(creature.prefabName);
            }
            else if (!existingCounts.TryGetValue(creature.prefabName, out existing))
            {
                existing = GetNrOfSpecificTwitchInstances(creature.prefabName);
                existingCounts[creature.prefabName] = existing;
            }

            return existing + alsoPlanned >= creature.maxSpawned;
        }

        /// <summary>The creatures whose add/remove conditions allow them now, by this player's progression.</summary>
        public static List<CreatureData> FindAllowedByConditions(List<CreatureData> creatures)
        {
            return creatures.FindAll(c => ProgressionHelper.IsAllowed(c.unlockCondition, c.lockCondition));
        }

        /// <summary>Whether the creature has a fixed world position that is inside a safe zone. It has no other spot to spawn at.</summary>
        public static bool IsWorldPositionInSafeZone(CreatureData creature)
        {
            return creature.position == SpawnPositionType.WorldPosition && TwitchSafeZone.IsPointInSafeZone(creature.positionOffset.ToVector());
        }

        // The creatures a SpawnCreature redeem fires: the whole list (already filtered on the conditions), or with
        // "pick one at random" on, one entry drawn from the entries that are allowed here and aren't at their Max
        // spawned limit.
        private static List<CreatureData> ResolveSpawnList(List<CreatureData> source, bool random, CustomRewardEvent customRewardEvent)
        {
            if (random)
            {
                if (Player.m_localPlayer.InInterior())
                {
                    List<string> forbidden = GetDungeonForbiddenCreatures();
                    source = source.FindAll(c => !forbidden.Contains(c.prefabName));
                }

                source = source.FindAll(c => !IsAtMaxSpawned(c));

                if (source.Count == 0)
                {
                    customRewardEvent.RejectReason = "none of this redeem's creatures can spawn right now!";
                    throw new RedeemException("No valid creatures available to spawn!", ExceptionType.Warning);
                }

                source = new List<CreatureData> { GetRandomCreatureData(source) };
            }

            return source;
        }
    }
}
