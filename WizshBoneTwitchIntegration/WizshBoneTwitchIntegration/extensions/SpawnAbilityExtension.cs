using System;
using System.Collections;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;
using static SpawnAbility;
using static Trap;

namespace WizshBoneTwitchIntegration.Extensions
{
    internal static class SpawnAbilityExtension
    {
        public static IEnumerator Spawn2(this SpawnAbility spawnAbility, int toSpawn, CustomRewardEvent customRewardEvent, SpawnAbilityData spawnAbilityData, CreatureData creatureData, bool ignoreWard)
        {
            Func<int, int, GameObject> selectPrefab = (i, spawnCount) =>
            {
                if (!spawnAbilityData.isBiomeList)
                    return spawnAbility.m_spawnPrefab[UnityEngine.Random.Range(0, spawnAbility.m_spawnPrefab.Length)];

                Heightmap.Biome biome = Player.m_localPlayer.GetCurrentBiome();

                try
                {
                    switch (biome)
                    {
                        case Heightmap.Biome.Meadows:
                            return spawnAbility.m_spawnPrefab[0];
                        case Heightmap.Biome.BlackForest:
                            return spawnAbility.m_spawnPrefab[1];
                        case Heightmap.Biome.Swamp:
                            return spawnAbility.m_spawnPrefab[2];
                        case Heightmap.Biome.Mountain:
                        case Heightmap.Biome.DeepNorth:
                            return spawnAbility.m_spawnPrefab[3];
                        case Heightmap.Biome.Plains:
                            return spawnAbility.m_spawnPrefab[4];
                        case Heightmap.Biome.Mistlands:
                            return spawnAbility.m_spawnPrefab[5];
                        case Heightmap.Biome.AshLands:
                            return spawnAbility.m_spawnPrefab[6];
                        case Heightmap.Biome.Ocean:
                            return spawnAbility.m_spawnPrefab[7];
                        default:
                            return spawnAbility.m_spawnPrefab[0];
                    }
                }
                catch (Exception e)
                {
                    Jotunn.Logger.LogError("Could not pick biome spefific prefab: " + e);
                    return spawnAbility.m_spawnPrefab[0];
                }
            };

            Action<GameObject, GameObject> onInstantiated = (gameObject, prefab) =>
            {
                // Everything a redeem shower spawns (projectiles, AOEs, pieces, creatures) carries
                // who redeemed it, so a death it causes can be credited to them.
                RedeemerTagHelper.Apply(gameObject, customRewardEvent);

                MonsterAI monsterAI = gameObject.GetComponent<MonsterAI>();
                Humanoid humanoid2 = gameObject.GetComponent<Humanoid>();
                ImpactEffect impactEffect = gameObject.GetComponentInChildren<ImpactEffect>(true);
                Trap trap = gameObject.GetComponentInChildren<Trap>();
                Piece piece = gameObject.GetComponentInChildren<Piece>();

                // lightningAOE needs both the rod and the AOE trigger, found via one
                // GetComponentsInChildren search - only fall back to the single-result lookup
                // for every other prefab, instead of always doing both searches. The rod is
                // recognised by its object's name (DamageHelper.IsSmiteRod), not by order.
                Aoe aoe = null;
                Aoe aoeRod = null;

                if (gameObject.name == "lightningAOE(Clone)")
                {
                    foreach (Aoe found in gameObject.GetComponentsInChildren<Aoe>())
                    {
                        if (DamageHelper.IsSmiteRod(found))
                            aoeRod = found;
                        else
                            aoe = found;
                    }
                }
                else
                {
                    aoe = gameObject.GetComponentInChildren<Aoe>(true);
                }

                if (monsterAI != null && humanoid2 != null)
                {
                    // ReInit before SetData: it stores the species name, which SetData replaces with the redeemer's
                    // (see CreatureHelper.SpawnCreature).
                    TwitchCreatureClaim creatureClaim = gameObject.GetComponent<TwitchCreatureClaim>() ?? gameObject.AddComponent<TwitchCreatureClaim>();
                    creatureClaim.ReInit(customRewardEvent.RedeemerId, customRewardEvent.RedeemerName, creatureData);

                    TwitchCreaturePersistentData creaturePersistentData = gameObject.GetComponent<TwitchCreaturePersistentData>() ?? gameObject.AddComponent<TwitchCreaturePersistentData>();
                    creaturePersistentData.SetData(customRewardEvent.RedeemerId, customRewardEvent.RedeemerName, creatureData, customRewardEvent.CustomRewardTitle, ignoreWard, redeemId: customRewardEvent.RedeemId);
                }

                if (monsterAI == null && impactEffect != null)
                {
                    Rigidbody rigidbody = gameObject.GetComponent<Rigidbody>();

                    if (spawnAbilityData.dropVelocity != 0f)
                    {
                        if (rigidbody != null)
                            rigidbody.AddForce(new Vector3(0f, (float)spawnAbilityData.dropVelocity, 0f) * rigidbody.mass * rigidbody.mass);
                        else
                            Jotunn.Logger.LogWarning("Rigidbody missing, cannot apply dropVelocity.");
                    }

                    if (spawnAbilityData.duration > 0)
                    {
                        TwitchPersistentDestruction persistentDestruction = gameObject.GetComponent<TwitchPersistentDestruction>() ?? gameObject.AddComponent<TwitchPersistentDestruction>();
                        persistentDestruction.SetStarted(spawnAbilityData.duration, spawnAbilityData.noSpawnEffect ? DestructionEffect.None : DestructionEffect.Small, spawnAbilityData.breakOnDestroy);
                    }

                    // Can hurt players, and its damage drops once it has landed; saved, so it holds everywhere.
                    gameObject.AddComponent<TwitchImpactSettings>().Initialize();
                }

                if (trap != null)
                {
                    trap.RequestStateChange(TrapState.Unarmed);

                    if (spawnAbilityData.duration > 0)
                    {
                        TwitchPersistentDestruction persistentDestruction = gameObject.GetComponent<TwitchPersistentDestruction>() ?? gameObject.AddComponent<TwitchPersistentDestruction>();
                        persistentDestruction.SetStarted(spawnAbilityData.duration, spawnAbilityData.noSpawnEffect ? DestructionEffect.None : DestructionEffect.Small, spawnAbilityData.breakOnDestroy);
                    }

                    trap.StartCoroutine(trap.ArmTrapAfterDelay(1f));
                }

                if (monsterAI == null && aoe != null)
                {
                    if (aoeRod != null)
                    {
                        TimedDestruction timedDestruction = aoeRod.gameObject.AddComponent<TimedDestruction>();
                        timedDestruction.m_timeout = 0.5f;
                        timedDestruction.Trigger();

                        aoeRod.m_useTriggers = true;
                    }
                }

                if (piece != null)
                {
                    gameObject.AddComponent<TwitchPiecePersistentData>().SetData(customRewardEvent, spawnAbilityData);

                    if (spawnAbilityData.duration > 0)
                    {
                        TwitchPersistentDestruction persistentDestruction = gameObject.GetComponent<TwitchPersistentDestruction>() ?? gameObject.AddComponent<TwitchPersistentDestruction>();
                        persistentDestruction.SetStarted(spawnAbilityData.duration, spawnAbilityData.noSpawnEffect ? DestructionEffect.None : DestructionEffect.Small, spawnAbilityData.breakOnDestroy);
                    }

                    Door door = gameObject.GetComponent<Door>();
                    if (door != null && spawnAbilityData.doorInterval > 0)
                        gameObject.AddComponent<TwitchDoorPersistentData>().Initialize(spawnAbilityData.doorInterval);

                    // TwitchWindmillPersistentData is baked onto the "Windmill_WBTI" prefab itself
                    // (see WizshBoneTwitchIntegration.SetupPieces) rather than added here, since the
                    // vanilla Windmill component it used to key off of no longer exists on that clone.
                    TwitchWindmillPersistentData windmillData = gameObject.GetComponent<TwitchWindmillPersistentData>();
                    if (windmillData != null && spawnAbilityData.windmillRotationSpeed > 0f)
                        windmillData.Initialize(spawnAbilityData.windmillRotationSpeed);

                    // Redeem-spawned boats get an idle-physics throttle unconditionally (unlike
                    // Door/Windmill, there's no per-redeem YAML gate for this) - see
                    // TwitchShipIdlePhysicsData / ShipPatchesWBTI.Ship_CustomFixedUpdate_Prefix.
                    if (gameObject.GetComponent<Ship>() != null)
                    {
                        gameObject.AddComponent<TwitchShipIdlePhysicsData>();
                        gameObject.GetComponent<TwitchBasePersistentData>()?.SetFlag(PersistentComponentFlags.ShipIdlePhysics, true);
                    }
                }

                if (spawnAbilityData.damage != null)
                    gameObject.AddComponent<TwitchPersistentDamage>().SetData(customRewardEvent, spawnAbilityData.damage);
            };

            // A redeem that ignores safe zones isn't stopped by the streamer entering one, nor kept from spawning inside one.
            Func<bool> shouldAbortAll = ignoreWard ? null : (Func<bool>)TwitchSafeZone.IsLocalPlayerInSafeZone;

            return RunAndCleanUp(spawnAbility, SpawnLoop(spawnAbility, toSpawn, selectPrefab, shouldAbortAll, onInstantiated, spawnAbilityData.randomRotation, !spawnAbilityData.noSpawnEffect, spawnAbilityData.batchSize, avoidsSafeZone: prefab => !ignoreWard));
        }

        // Creatures summoned by another creature's own vanilla SpawnAbility (a Warlock/Oozer/Gjall's
        // reinforcements - see CreatureHelper.ApplyInheritedScaling) don't come from a redeem shower
        // at all, just plain random selection from m_spawnPrefab and no redeem-specific component
        // wiring - only the shared spawn mechanics (targeting, terrain-snap, instantiate, skills,
        // alert/aggro, etc, see SpawnLoop) plus inheriting the summoning creature's own redeem data.
        public static IEnumerator Spawn2(this SpawnAbility spawnAbility, Character owner)
        {
            int toSpawn = UnityEngine.Random.Range(spawnAbility.m_minToSpawn, spawnAbility.m_maxToSpawn);

            bool hasParentData = CreatureHelper.TryResolveParentCreatureData(owner, out CreatureData parentCreatureData, out string redeemerName, out string redeemTitle, out string redeemId, out bool ignoreWard, out SpawnerSettings spawner);

            Func<int, int, GameObject> selectPrefab = (i, spawnCount) => spawnAbility.m_spawnPrefab[UnityEngine.Random.Range(0, spawnAbility.m_spawnPrefab.Length)];

            Action<GameObject, GameObject> onInstantiated = (gameObject, prefab) =>
            {
                if (!hasParentData)
                    return;

                // The child credits its summoner's redeemer. Copied first: ApplyInheritedScaling sets up the chat
                // matching (TwitchCreatureClaim.ReInit), which reads the redeemer's ID from the ZDO.
                RedeemerTagHelper.Copy(owner.gameObject, gameObject);
                CreatureHelper.ApplyInheritedScaling(gameObject, prefab, parentCreatureData, redeemerName, redeemTitle, redeemId, ignoreWard, spawner);
            };

            // The same creatures a ward acts on: a tamed (friendly) one, or one whose redeem ignores safe zones, may summon
            // inside one. Looked up once, as the summoner can be gone before the loop ends.
            bool isWardTarget = TwitchSafeZone.IsWardTargetCreature(owner.gameObject);

            // Only creatures are kept out of a safe zone. An area or projectile is an attack, which only a ward stops.
            Func<GameObject, bool> avoidsSafeZone = prefab => isWardTarget && prefab.GetComponent<Character>() != null;

            // Anything else it spawns (an area, a projectile) gets the summoner's settings while it is created.
            return RedeemSourceHelper.RunAs(
                RedeemSourceHelper.FromCreature(owner),
                RunAndCleanUp(spawnAbility, SpawnLoop(spawnAbility, toSpawn, selectPrefab, null, onInstantiated, randomRotation: true, createSpawnEffect: true, batchSize: 1, avoidsSafeZone: avoidsSafeZone)));
        }

        // Runs the spawn loop and removes the spawner afterwards, however the loop ends: done, stopped by a safe zone, or
        // an error. Also stops once the spawner is gone: a redeem's spawner hangs on the player and goes with them when
        // they respawn after dying.
        private static IEnumerator RunAndCleanUp(SpawnAbility spawnAbility, IEnumerator spawnLoop)
        {
            try
            {
                while (spawnAbility != null && spawnLoop.MoveNext())
                    yield return spawnLoop.Current;
            }
            finally
            {
                if (spawnAbility != null && !spawnAbility.m_spawnOnAwake)
                    ZNetViewHelper.Destroy(spawnAbility.gameObject);
            }
        }

        // Shared core of vanilla SpawnAbility.Spawn(): target-finding, spawn-point computation/
        // terrain-snap, instantiate, skills-copy/m_levelUpSettings, m_commandOnSpawn,
        // m_wakeUpAnimation, alert/aggro propagation, SetupAoe, spawn effects/delay (the self-destroy is in
        // RunAndCleanUp).
        // selectPrefab, avoidsSafeZone and onInstantiated are the seams where the redeem-shower overload above
        // and the creature-summon-inheritance overload diverge - everything else here is identical
        // vanilla-parity logic shared by both, so a future terrain-snap/targeting fix only needs to
        // land once.
        private static IEnumerator SpawnLoop(SpawnAbility spawnAbility, int toSpawn, Func<int, int, GameObject> selectPrefab, Func<bool> shouldAbortAll, Action<GameObject, GameObject> onInstantiated, bool randomRotation, bool createSpawnEffect, int batchSize, Func<GameObject, bool> avoidsSafeZone)
        {
            if (spawnAbility.m_initialSpawnDelay > 0f)
                yield return new WaitForSeconds(spawnAbility.m_initialSpawnDelay);

            Skills skills = spawnAbility.m_owner ? spawnAbility.m_owner.GetSkills() : null;

            // SpawnSystem.GetNrOfInstances falls back to GameObject.FindGameObjectsWithTag("spawned")
            // for non-BaseAI prefabs (e.g. traps) - a full scene-wide scan. Track counts locally per
            // prefab instead of re-scanning the scene on every single spawn iteration.
            Dictionary<GameObject, int> instanceCounts = new Dictionary<GameObject, int>();
            int num3;
            for (int i = 0; i < toSpawn; num3 = i + 1, i = num3)
            {
                Vector3 targetPosition = spawnAbility.transform.position;
                bool foundSpawnPoint = false;
                int tries = (spawnAbility.m_targetType != TargetType.RandomPathfindablePosition) ? 1 : 5;

                for (int j = 0; j < tries; j++)
                {
                    bool flag;
                    foundSpawnPoint = (flag = spawnAbility.FindTarget(out targetPosition, i, toSpawn));
                    if (flag)
                        break;

                    if (spawnAbility.m_targetType == TargetType.RandomPathfindablePosition)
                    {
                        if (j == tries - 1)
                        {
                            Terminal.LogWarning($"SpawnAbility failed to pathfindable target after {tries} tries, defaulting to transform position.");
                            targetPosition = spawnAbility.transform.position;
                            foundSpawnPoint = true;
                        }
                        else
                        {
                            Terminal.Log("SpawnAbility failed to pathfindable target, waiting before retry.");
                            yield return new WaitForSeconds(0.2f);
                        }
                    }
                }

                if (!foundSpawnPoint)
                {
                    Terminal.LogWarning("SpawnAbility failed to find spawn point, aborting spawn.");
                    continue;
                }

                Vector3 spawnPoint = targetPosition;
                if (spawnAbility.m_targetType != TargetType.RandomPathfindablePosition)
                {
                    Vector3 vector = (spawnAbility.m_spawnAtTarget ? targetPosition : spawnAbility.transform.position);
                    Vector2 vector2 = UnityEngine.Random.insideUnitCircle * spawnAbility.m_spawnRadius;
                    if (spawnAbility.m_circleSpawn)
                        vector2 = spawnAbility.GetCirclePoint(i, toSpawn) * spawnAbility.m_spawnRadius;

                    spawnPoint = vector + new Vector3(vector2.x, 0f, vector2.y);
                    if (spawnAbility.m_snapToTerrain)
                    {
                        bool indoor = Player.m_localPlayer != null && Player.m_localPlayer.InInterior();

                        if (!TransformHelper.TryGetGroundHeight(spawnPoint, vector.y, indoor, out float height, spawnAbility.m_getSolidHeightMargin))
                            continue;

                        spawnPoint.y = height;
                    }

                    spawnPoint.y += spawnAbility.m_spawnGroundOffset;
                    if (Mathf.Abs(spawnPoint.y - vector.y) > 100f)
                        continue;
                }

                GameObject prefab = selectPrefab(i, toSpawn);

                if (avoidsSafeZone(prefab) && TwitchSafeZone.IsPointInSafeZone(spawnPoint))
                    continue;

                if (spawnAbility.m_maxSpawned > 0)
                {
                    if (!instanceCounts.TryGetValue(prefab, out int existingCount))
                    {
                        existingCount = SpawnSystem.GetNrOfInstances(prefab, targetPosition, 0f);
                        instanceCounts[prefab] = existingCount;
                    }

                    if (existingCount >= spawnAbility.m_maxSpawned)
                    {
                        if (spawnAbility.m_owner is Player player)
                            player.Message(MessageHud.MessageType.Center, spawnAbility.m_maxSummonReached);

                        continue;
                    }
                }

                if (shouldAbortAll != null && shouldAbortAll())
                    yield break;

                spawnAbility.m_preSpawnEffects.Create(spawnPoint, Quaternion.identity);
                if (spawnAbility.m_preSpawnDelay > 0f)
                    yield return new WaitForSeconds(spawnAbility.m_preSpawnDelay);

                Quaternion spawnRotation = randomRotation
                    ? Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f)
                    : Quaternion.identity;

                GameObject gameObject = ZNetViewHelper.Instantiate(prefab, spawnPoint, spawnRotation);

                if (spawnAbility.m_maxSpawned > 0)
                    instanceCounts[prefab] = instanceCounts[prefab] + 1;

                onInstantiated(gameObject, prefab);

                Projectile projectile = gameObject.GetComponent<Projectile>();
                if (projectile != null)
                    spawnAbility.SetupProjectile(projectile, targetPosition);

                if (spawnAbility.m_randomYRotation)
                    gameObject.transform.Rotate(Vector3.up, UnityEngine.Random.Range(-180, 180));

                if (skills)
                {
                    ZNetView netView = gameObject.GetComponent<ZNetView>();

                    if (spawnAbility.m_copySkill != 0 && spawnAbility.m_copySkillToRandomFactor > 0f)
                        netView.GetZDO().Set(ZDOVars.s_randomSkillFactor, 1f + skills.GetSkillLevel(spawnAbility.m_copySkill) * spawnAbility.m_copySkillToRandomFactor);

                    if (spawnAbility.m_levelUpSettings.Count > 0)
                    {
                        Character character = gameObject.GetComponent<Character>();
                        if ((object)character != null)
                        {
                            for (int num = spawnAbility.m_levelUpSettings.Count - 1; num >= 0; num--)
                            {
                                LevelUpSettings levelUpSettings = spawnAbility.m_levelUpSettings[num];
                                if (skills.GetSkillLevel(levelUpSettings.m_skill) >= (float)levelUpSettings.m_skillLevel)
                                {
                                    character.SetLevel(levelUpSettings.m_setLevel);
                                    int maxInstances = spawnAbility.m_setMaxInstancesFromWeaponLevel ? spawnAbility.m_weapon.m_quality : levelUpSettings.m_maxSpawns;
                                    if (maxInstances > 0)
                                        netView.GetZDO().Set(ZDOVars.s_maxInstances, maxInstances);

                                    break;
                                }
                            }
                        }
                    }
                }

                if (spawnAbility.m_commandOnSpawn)
                {
                    Tameable tameable = gameObject.GetComponent<Tameable>();
                    if ((object)tameable != null && spawnAbility.m_owner is Humanoid humanoid)
                    {
                        tameable.Command(humanoid, message: false);
                        if (humanoid == Player.m_localPlayer)
                            Game.instance.IncrementPlayerStat(PlayerStatType.SkeletonSummons);
                    }
                }

                if (spawnAbility.m_wakeUpAnimation)
                    gameObject.GetComponent<ZSyncAnimation>()?.SetBool("wakeup", value: true);

                BaseAI childAI = gameObject.GetComponent<BaseAI>();
                if (childAI != null)
                {
                    if (spawnAbility.m_alertSpawnedCreature)
                        childAI.Alert();

                    BaseAI ownerAI = spawnAbility.m_owner.GetBaseAI();
                    if (childAI.m_aggravatable && (bool)ownerAI && ownerAI.m_aggravatable)
                        childAI.SetAggravated(ownerAI.IsAggravated(), BaseAI.AggravatedReason.Damage);

                    if (spawnAbility.m_passiveAggressive)
                        childAI.m_passiveAggresive = true;
                }

                spawnAbility.SetupAoe(gameObject.GetComponent<Character>(), spawnPoint);

                if (createSpawnEffect)
                    spawnAbility.m_spawnEffects.Create(TransformHelper.NotBelowGround(spawnPoint), Quaternion.identity);

                if (spawnAbility.m_spawnDelay > 0f && (i + 1) % batchSize == 0)
                    yield return new WaitForSeconds(spawnAbility.m_spawnDelay);
            }
        }
    }
}
