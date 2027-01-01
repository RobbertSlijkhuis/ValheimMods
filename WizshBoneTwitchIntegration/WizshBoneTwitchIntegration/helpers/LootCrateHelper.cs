using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using WizshBoneTwitchIntegration.Configs;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Collects loose items into crates when too many lie around: every loose item costs frame time, whatever its stack
    /// size. Each game only collects items it owns, into a crate it has just created, so nothing has to be sent or asked.
    /// Existing crates are never topped up: another game can own one or have it open.
    /// </summary>
    internal static class LootCrateHelper
    {
        private const string PrefabName = "LootCrate_WBTI";
        private const string VanillaPrefabName = "CargoCrate";
        private const string HazeMaterialName = "light_glow";

        // The same purple as the Twitch Ward's glow.
        private static readonly Color s_lightColor = new Color(0.907f, 0.684f, 1f);
        private static readonly Color s_hazeColor = new Color(0.797f, 0f, 1f, 0.078f);

        // How many items are tried as the center of a crate, at most: each is compared with every other item.
        private const int MaxCentersTried = 100;

        // Seconds after loading before an item can be collected. A swimming fish counts as out of the water until the game
        // has set its water level (Fish.m_inWater).
        private const float MinLoadedTime = 1f;

        private static readonly int s_prefabHash = PrefabName.GetStableHashCode();

        // On an item a player dropped or threw, or that came off a stand. Vanilla's own flag (ItemDrop.m_autoPickup) isn't
        // saved or sent to other games, and is only set for a dropped item.
        private static readonly int s_playerDroppedHash = "WBTI_PlayerDropped".GetStableHashCode();

        // Above 0 while a game method runs that puts a player's own item on the ground.
        private static int s_creatingPlayerItem;

        /// <summary>The game's ship crate, bigger and unbreakable. Null (and no crates) if the game's prefab isn't as expected.</summary>
        public static GameObject CreatePrefab()
        {
            GameObject prefab = PrefabManager.Instance.CreateClonedPrefab(PrefabName, VanillaPrefabName);
            Container container = prefab != null ? prefab.GetComponent<Container>() : null;
            ZNetView netView = prefab != null ? prefab.GetComponent<ZNetView>() : null;

            if (container == null || netView == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] '{VanillaPrefabName}' is missing or has no Container or ZNetView, so loose items are not collected into crates.");
                return null;
            }

            netView.m_persistent = true;

            container.m_name = "Loot crate";
            container.m_privacy = Container.PrivacySetting.Public;
            container.m_checkGuardStone = false;
            container.m_autoDestroyEmpty = true;
            container.m_defaultItems = new DropTable();

            // Without these nothing can damage it. Broken, it would drop its loot, which could be collected right away again.
            RemoveComponent<Destructible>(prefab);
            RemoveComponent<WearNTear>(prefab);

            // Without a WearNTear the hammer would delete it, loot included (Player.RemovePiece).
            Piece piece = prefab.GetComponent<Piece>();
            if (piece != null)
                piece.m_canBeRemoved = false;

            AddGlow(prefab);

            return prefab;
        }

        // A purple light and haze, so a crate stands out nearby. Part of the prefab, so every game shows it by itself. In the
        // middle of the crate, so it also shows when the crate has tipped over.
        private static void AddGlow(GameObject prefab)
        {
            GameObject glow = new GameObject("Glow");
            glow.transform.SetParent(prefab.transform, false);
            glow.transform.localPosition = GetModelCenter(prefab);

            Light light = glow.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = s_lightColor;
            light.intensity = 2.77f;
            light.range = 3f;
            light.shadows = LightShadows.None;

            // The game's own component: turns the light off when it is far away.
            LightLod lightLod = glow.AddComponent<LightLod>();
            lightLod.m_lightDistance = 40f;
            lightLod.m_shadowLod = false;

            Material material = PrefabManager.Cache.GetPrefab<Material>(HazeMaterialName);

            if (material == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Material '{HazeMaterialName}' not found, so loot crates have no haze.");
                return;
            }

            // One particle that stays for good.
            ParticleSystem haze = glow.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = haze.main;
            main.maxParticles = 1;
            main.startLifetime = float.PositiveInfinity;
            main.startSpeed = 0f;
            main.startSize = 5f;
            main.startColor = s_hazeColor;

            // Without this it would appear at a random spot around the center.
            ParticleSystem.ShapeModule shape = haze.shape;
            shape.enabled = false;

            // Without the higher maximum it would shrink when the camera is close.
            ParticleSystemRenderer renderer = glow.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.maxParticleSize = 999f;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // In the prefab's local space. From the meshes, because colliders have no bounds on an inactive prefab.
        private static Vector3 GetModelCenter(GameObject prefab)
        {
            Bounds? model = null;

            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                    continue;

                Matrix4x4 toPrefab = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                Bounds mesh = filter.sharedMesh.bounds;
                Vector3 corner = toPrefab.MultiplyPoint3x4(mesh.min);
                Bounds bounds = model ?? new Bounds(corner, Vector3.zero);
                bounds.Encapsulate(corner);
                bounds.Encapsulate(toPrefab.MultiplyPoint3x4(mesh.max));
                model = bounds;
            }

            return model?.center ?? Vector3.zero;
        }

        private static void RemoveComponent<T>(GameObject prefab) where T : Component
        {
            T component = prefab.GetComponent<T>();

            if (component != null)
                UnityEngine.Object.DestroyImmediate(component);
        }

        public static bool IsLootCrate(ZDO zdo) => zdo.GetPrefab() == s_prefabHash;

        /// <summary>On the game that owns the item: it stays on the ground.</summary>
        public static void MarkPlayerDrop(ItemDrop item)
        {
            if (item.m_nview != null && item.m_nview.IsValid() && item.m_nview.IsOwner())
                item.m_nview.GetZDO().Set(s_playerDroppedHash, true);
        }

        /// <summary>A thrown weapon that lands, so it lies on the ground as an item again. Creatures can throw one too.</summary>
        public static bool IsThrownByPlayer(Projectile projectile)
        {
            return projectile.m_spawnItem != null && projectile.m_owner != null && projectile.m_owner.IsPlayer();
        }

        /// <summary>Until <see cref="EndPlayerItem"/>, every item that is created counts as dropped by a player.</summary>
        public static void BeginPlayerItem() => s_creatingPlayerItem++;

        public static void EndPlayerItem() => s_creatingPlayerItem--;

        /// <summary>For every new or loaded item.</summary>
        public static void OnItemCreated(ItemDrop item)
        {
            if (s_creatingPlayerItem > 0)
                MarkPlayerDrop(item);
        }

        /// <summary>
        /// One check: starts collecting above the start limit, goes on until below the stop limit, and fills one crate at most.
        /// </summary>
        public static void Tick(ref bool collecting)
        {
            if (WizshBoneTwitchIntegration.Instance.prefabs.LootCrate == null || ZNet.instance == null || ZNetScene.instance == null)
                return;

            List<ItemDrop> loose = new List<ItemDrop>();

            foreach (ItemDrop item in ItemDrop.s_instances)
            {
                if (IsLoose(item))
                    loose.Add(item);
            }

            int startLimit = PluginConfig.configLootCrateStartLimit.Value;
            int stopLimit = Mathf.Min(PluginConfig.configLootCrateStopLimit.Value, startLimit);

            if (loose.Count > startLimit)
                collecting = true;
            else if (loose.Count < stopLimit)
                collecting = false;

            if (!collecting)
                return;

            List<ItemDrop> collectable = loose.FindAll(CanCollect);
            List<ItemDrop> nearby = FindBusiestSpot(collectable, out Vector3 center);

            if (nearby.Count == 0 || nearby.Count < PluginConfig.configLootCrateMinItems.Value)
                return;

            FillCrate(nearby, center, loose.Count);
        }

        // What counts towards the limits, whoever owns it: all of it costs frame time here.
        private static bool IsLoose(ItemDrop item)
        {
            if (item == null || item.m_nview == null || !item.m_nview.IsValid() || item.IsPiece())
                return false;

            Fish fish = item.GetComponent<Fish>();
            if (fish != null && !fish.IsOutOfWater())
                return false;

            // A warm egg is hatching. A cold or stacked one isn't (EggGrow.GrowUpdate).
            return item.GetComponent<EggGrow>() == null || item.m_nview.GetZDO().GetFloat(ZDOVars.s_growStart) <= 0f;
        }

        private static bool CanCollect(ItemDrop item)
        {
            ZDO zdo = item.m_nview.GetZDO();

            if (!zdo.IsOwner() || zdo.GetBool(s_playerDroppedHash))
                return false;

            // When it loaded on this game, not when it dropped.
            if (Time.time - item.m_spawnTime < MinLoadedTime)
                return false;

            // Without its prefab it can't be saved in a crate. A quest item gives its key to whoever picks it up.
            if (item.m_itemData.m_dropPrefab == null || item.m_itemData.m_shared.m_questItem)
                return false;

            return GetAge(zdo) >= PluginConfig.configLootCrateItemAge.Value && !item.InTar();
        }

        private static double GetAge(ZDO zdo)
        {
            DateTime spawned = new DateTime(zdo.GetLong(ZDOVars.s_spawnTime, 0L));
            return (ZNet.instance.GetTime() - spawned).TotalSeconds;
        }

        // The items within range of the item that has the most of them around it, nearest first. With many items only some
        // are tried as the center, starting at a random one, so a spot that is missed now gets its turn in a later check.
        private static List<ItemDrop> FindBusiestSpot(List<ItemDrop> items, out Vector3 center)
        {
            center = Vector3.zero;

            if (items.Count == 0)
                return new List<ItemDrop>();

            List<Vector3> positions = items.ConvertAll(item => item.transform.position);
            float range = PluginConfig.configLootCrateRange.Value;
            float rangeSquared = range * range;
            int step = Mathf.CeilToInt(items.Count / (float)MaxCentersTried);
            int mostFound = 0;

            for (int i = UnityEngine.Random.Range(0, step); i < positions.Count; i += step)
            {
                Vector3 candidate = positions[i];
                int found = 0;

                foreach (Vector3 position in positions)
                {
                    if ((position - candidate).sqrMagnitude <= rangeSquared)
                        found++;
                }

                if (found > mostFound)
                {
                    mostFound = found;
                    center = candidate;
                }
            }

            Vector3 busiest = center;
            List<ItemDrop> nearby = items.FindAll(item => (item.transform.position - busiest).sqrMagnitude <= rangeSquared);
            nearby.Sort((a, b) => (a.transform.position - busiest).sqrMagnitude.CompareTo((b.transform.position - busiest).sqrMagnitude));
            return nearby;
        }

        // All in one frame: an empty crate removes itself at its first check (Container.CheckForChanges).
        private static void FillCrate(List<ItemDrop> items, Vector3 center, int looseCount)
        {
            // Not ZNetViewHelper.Instantiate: its redeem marker would make WBTIRemoveAll delete the crate with the loot in it.
            GameObject crate = UnityEngine.Object.Instantiate(
                WizshBoneTwitchIntegration.Instance.prefabs.LootCrate,
                center + Vector3.up * 0.5f,
                Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));

            Container container = crate.GetComponent<Container>();
            Inventory inventory = container.GetInventory();

            if (inventory == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] The loot crate has no inventory, so nothing was collected.");
                ZNetScene.instance.Destroy(crate);
                return;
            }

            SetSize(container, PluginConfig.configLootCrateWidth.Value, PluginConfig.configLootCrateHeight.Value);

            int collected = 0;

            foreach (ItemDrop item in items)
            {
                // Same order as the game's own pickup (Humanoid.Pickup).
                item.Load();

                if (!HasRoom(inventory, item.m_itemData))
                    continue;

                if (inventory.AddItem(item.m_itemData))
                {
                    ZNetScene.instance.Destroy(item.gameObject);
                    collected++;
                }
                else
                {
                    // Part of the stack went in, and AddItem left the rest in m_stack: save that on the ground item.
                    item.SetStack(item.m_itemData.m_stack);
                }
            }

            Jotunn.Logger.LogWarning($"[WBTI] Loot crate: collected {collected} of {items.Count} items in range, {looseCount} were lying around.");
        }

        // Saved on the crate with the game's own per-object fields, which every game applies before the Container creates
        // its inventory (ZNetView.LoadFields). Without that a crate would load with the prefab's size, and the items beyond
        // its width would be lost (Inventory.AddItem). On this game both have already run, so it is also set directly.
        private static void SetSize(Container container, int width, int height)
        {
            ZDO zdo = container.m_nview.GetZDO();
            zdo.Set(ZNetView.CustomFieldsStr, true);
            zdo.Set(ZNetView.CustomFieldsStr + nameof(Container), true);
            zdo.Set($"{nameof(Container)}.{nameof(Container.m_width)}", width);
            zdo.Set($"{nameof(Container)}.{nameof(Container.m_height)}", height);

            container.m_width = width;
            container.m_height = height;
            container.m_inventory.m_width = width;
            container.m_inventory.m_height = height;
        }

        // Checked up front, because AddItem logs a warning for every item that doesn't fit.
        private static bool HasRoom(Inventory inventory, ItemDrop.ItemData item)
        {
            if (inventory.HaveEmptySlot())
                return true;

            return item.m_shared.m_maxStackSize > 1
                && inventory.FindFreeStackItem(item.m_shared.m_name, item.m_quality, item.m_worldLevel) != null;
        }
    }
}
