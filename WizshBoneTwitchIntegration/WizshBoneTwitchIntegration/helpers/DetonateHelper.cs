using Jotunn.Managers;
using System.Collections;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal class DetonateHelper
    {
        private const float DelayBetweenDetonations = 0.05f;
        private const int MaxTargets = 100;

        public static void Enqueue(TwitchCustomRewards customRewards, RedeemData redeem, CustomRewardEvent customRewardEvent)
        {
            DetonateData data = redeem.detonateData;
            bool ignoreWard = redeem.ignoreWard;

            customRewards.GetQueue(RedeemType.Detonate).Enqueue(
                run => Detonate(run, data, customRewardEvent, ignoreWard), customRewardEvent, redeem);
        }

        // How far an explosion reaches from its center, read from the prefab itself: the areas it hits, and with
        // damageTerrain the crater it leaves (created at the same position, Aoe.OnHit).
        private static float GetExplosionReach(GameObject explosionPrefab, bool damageTerrain)
        {
            float reach = 0f;

            foreach (Aoe aoe in explosionPrefab.GetComponentsInChildren<Aoe>(true))
            {
                reach = Mathf.Max(reach, aoe.m_radius);

                if (!damageTerrain || aoe.m_spawnOnHitTerrain == null)
                    continue;

                foreach (Aoe craterAoe in aoe.m_spawnOnHitTerrain.GetComponentsInChildren<Aoe>(true))
                    reach = Mathf.Max(reach, craterAoe.m_radius);

                foreach (TerrainOp terrainOp in aoe.m_spawnOnHitTerrain.GetComponentsInChildren<TerrainOp>(true))
                    reach = Mathf.Max(reach, terrainOp.GetRadius());

                foreach (TerrainModifier terrainModifier in aoe.m_spawnOnHitTerrain.GetComponentsInChildren<TerrainModifier>(true))
                    reach = Mathf.Max(reach, terrainModifier.GetRadius());
            }

            return reach;
        }

        // Runs in the Detonate queue (RedeemQueue), which refunds the redeem when this throws before run.Started().
        // ignoreWard: the redeem ignores safe zones, it also detonates targets in or near one.
        private static IEnumerator Detonate(RedeemRun run, DetonateData detonateData, CustomRewardEvent customRewardEvent, bool ignoreWard)
        {
            if (detonateData.values.Count == 0)
                throw run.Reject("this redeem has nothing set to detonate!", "Detonate has no values configured");

            // Null from the moment the game removes the dead player (10 seconds after the death) until the respawn.
            // Only used up to run.Started(): the explosions themselves don't need the player.
            if (Player.m_localPlayer == null)
                throw run.Reject("the streamer is not alive at the moment!", "Player is not alive");

            int layerMask = 0;

            if (detonateData.type == DetonateType.Creature || detonateData.type == DetonateType.CreatureSpawned || detonateData.type == DetonateType.Fish)
                layerMask = LayerMask.GetMask("character");

            if (detonateData.type == DetonateType.ItemType)
                layerMask = LayerMask.GetMask("item");

            if (detonateData.type == DetonateType.Piece)
                layerMask = LayerMask.GetMask("piece");

            GameObject explosionFX = PrefabManager.Instance.GetPrefab("BlobLava_explosion");
            GameObject explosionSFX = PrefabManager.Instance.GetPrefab("sfx_bloblava_death");
            float explosionReach = GetExplosionReach(explosionFX, detonateData.damageTerrain);

            // A target is left alone when its explosion would reach into a safe zone. Checked while collecting, so these
            // don't use up MaxTargets, and again right before each explosion: that takes seconds, and fish swim.
            bool IsProtected(GameObject target) => !ignoreWard && TwitchSafeZone.OverlapsSafeZone(target.transform.position, explosionReach);

            Collider[] found = Physics.OverlapSphere(Player.m_localPlayer.transform.position, detonateData.radius, layerMask);

            List<GameObject> prefabList = new List<GameObject>();
            HashSet<GameObject> seenRoots = new HashSet<GameObject>();

            foreach (var item in found)
            {
                if (prefabList.Count >= MaxTargets)
                    break;

                GameObject rootObject = item.transform.root.gameObject;

                if (!seenRoots.Add(rootObject) || IsProtected(rootObject))
                    continue;

                if (detonateData.type == DetonateType.Creature || detonateData.type == DetonateType.CreatureSpawned)
                {
                    Humanoid humanoid = rootObject.GetComponent<Humanoid>();
                    MonsterAI monsterAI = rootObject.GetComponent<MonsterAI>();

                    if (monsterAI == null || humanoid == null)
                        continue;

                    if (detonateData.type == DetonateType.CreatureSpawned && !ClaimHelper.CountsAsRedeemCreature(rootObject))
                        continue;

                    if (detonateData.values.Contains(rootObject.name.Replace("(Clone)", "")))
                        prefabList.Add(rootObject);
                }

                if (detonateData.type == DetonateType.ItemType || detonateData.type == DetonateType.Fish)
                {
                    ItemDrop itemDrop = rootObject.GetComponent<ItemDrop>();

                    if (itemDrop != null && detonateData.values.Contains(itemDrop.m_itemData.m_shared.m_itemType.ToString()))
                        prefabList.Add(rootObject);
                }

                if (detonateData.type == DetonateType.Piece)
                {
                    Piece piece = rootObject.GetComponent<Piece>();

                    if (piece != null && detonateData.values.Contains(rootObject.name.Replace("(Clone)", "")))
                        prefabList.Add(rootObject);
                }
            }

            if (detonateData.announceMessage != null)
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, MessageHelper.ParseVariables("{{user}}", customRewardEvent.RedeemerName, detonateData.announceMessage), 3000);

            // Also without any targets: the redeem did what it does, there was just nothing around.
            run.Started();

            foreach (GameObject prefab in prefabList)
            {
                if (prefab == null)
                {
                    yield return new WaitForSeconds(DelayBetweenDetonations);
                    continue;
                }

                if (IsProtected(prefab))
                    continue;

                // The explosion is the damage carrier for Detonate: it goes through ZNetViewHelper
                // (marks it as a redeem spawn) and carries who redeemed it, so a death it causes
                // can be credited to them.
                GameObject explosionInstance = ZNetViewHelper.Instantiate(explosionFX, prefab.transform.position, prefab.transform.rotation);
                RedeemerTagHelper.Apply(explosionInstance, customRewardEvent);
                UnityEngine.Object.Instantiate(explosionSFX, prefab.transform.position, prefab.transform.rotation);

                if (!detonateData.damageTerrain)
                {
                    foreach (Aoe aoe in explosionInstance.GetComponentsInChildren<Aoe>(true))
                        aoe.m_spawnOnHitTerrain = null;
                }

                if (detonateData.damageData != null)
                    explosionInstance.AddComponent<TwitchPersistentDamage>().SetData(customRewardEvent, detonateData.damageData);

                // It can be the boat or floor the streamer is on.
                if (RedeemerTagHelper.TryResolve(customRewardEvent, out string redeemerId, out string rawTitle))
                    DeathCreditHelper.AnnounceDestroyed(prefab, new RedeemCredit(redeemerId, rawTitle));

                ZNetViewHelper.Destroy(prefab);

                yield return new WaitForSeconds(DelayBetweenDetonations);
            }
        }
    }
}
