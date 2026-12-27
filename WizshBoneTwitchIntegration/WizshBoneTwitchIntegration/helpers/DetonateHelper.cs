using Jotunn.Managers;
using System.Collections;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal class DetonateHelper
    {
        private const float DelayBetweenDetonations = 0.05f;
        private const int MaxTargets = 100;

        private struct QueuedDetonation
        {
            public DetonateData data;
            public CustomRewardEvent customRewardEvent;
            public bool ignoreWard;
        }

        private static readonly Queue<QueuedDetonation> s_queue = new Queue<QueuedDetonation>();
        private static bool s_isRunning;

        // Called from GameAwake_Postfix so a fresh world load/relog doesn't inherit a queue stuck
        // forever by an abandoned coroutine: ProcessQueue/Detonate run on the TwitchCustomRewards
        // host attached to Game.instance.gameObject, and if that GameObject is destroyed mid-effect
        // (logout, world change), Unity silently kills the coroutine without ever reaching its
        // finally block - leaving s_isRunning stuck true and every future Enqueue() call
        // permanently skipping StartCoroutine. See FlashBangHelper.ResetQueue for the same pattern.
        public static void ResetQueue()
        {
            s_queue.Clear();
            s_isRunning = false;
        }

        /// <param name="ignoreWard">The redeem ignores safe zones: it also detonates targets in or near one.</param>
        public static void Enqueue(MonoBehaviour host, DetonateData detonateData, CustomRewardEvent customRewardEvent, bool ignoreWard)
        {
            s_queue.Enqueue(new QueuedDetonation { data = detonateData, customRewardEvent = customRewardEvent, ignoreWard = ignoreWard });

            if (!s_isRunning)
                host.StartCoroutine(ProcessQueue(host));
        }

        private static IEnumerator ProcessQueue(MonoBehaviour host)
        {
            s_isRunning = true;
            try
            {
                while (s_queue.Count > 0)
                {
                    QueuedDetonation next = s_queue.Dequeue();
                    yield return host.StartCoroutine(Detonate(next.data, next.customRewardEvent, next.ignoreWard));
                }
            }
            finally
            {
                s_queue.Clear();
                s_isRunning = false;
            }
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

        private static IEnumerator Detonate(DetonateData detonateData, CustomRewardEvent customRewardEvent, bool ignoreWard)
        {
            if (detonateData.values.Count == 0)
            {
                Jotunn.Logger.LogWarning($"[WBTI] DetonateHelper: '{customRewardEvent.CustomRewardTitle}' has no values configured, skipping detonation.");
                yield break;
            }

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
