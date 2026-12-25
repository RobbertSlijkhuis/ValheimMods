using Jotunn.Managers;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Helpers
{
    // Changes what a spawned creature wears/holds: removes parts of its default loadout
    // (CreatureData.removeEquipment) and equips vanilla items on top (CreatureData.equipItems).
    // Removing works for any creature with a Humanoid, whether or not it is passive; equipping only
    // for supported creatures and the slots their family allows (CanEquip, SupportedCreatures).
    //
    // The creature's inventory is the source of truth: MonsterAI re-picks the creature's weapon from
    // its inventory (Humanoid.EquipBestWeapon) whenever it has a target. So equipped items are added
    // to the inventory, and removed items are removed from it too - merely unequipping a default
    // weapon would let the AI equip it again. Consequences worth knowing:
    // - A weapon added via equipItems sits alongside the creature's default weapons unless those are
    //   also removed, and the AI chooses between them.
    // - Removing "Weapon"/"All" also removes natural-attack items, which can leave a creature unable
    //   to attack.
    // - A held tool-type item (e.g. a tankard) can be replaced by a weapon once the creature has a
    //   target. Armor and helmets are never touched by that logic.
    //
    // Uses the real equip route (Humanoid.EquipItem) rather than parenting a bare mesh to a bone, so
    // vanilla VisEquipment/ZDO sync replicates it to other clients. Humanoid.SetupEquipment only
    // pushes visuals into the ZDO on the owning client, so what other clients see comes from the
    // owner's copy. Every client still applies this to its own copy of the creature (spawn and
    // rehydration alike), so whichever client becomes the owner later already has the gear in its
    // local equipment state instead of its default loadout.
    internal static class CreatureGearHelper
    {
        // How many frames EquipItem is retried for while the creature is mid-attack/mid-dodge, which
        // Humanoid.EquipItem refuses.
        private const int EquipRetryFrames = 60;

        // Special removeEquipment values on top of the plain ItemDrop.ItemData.ItemType names.
        private const string RemoveAll = "All";
        private const string RemoveWeapon = "Weapon";

        // Deferred a frame rather than applied immediately - MonsterAI.Start() (unconditionally
        // calls Humanoid.EquipBestWeapon(null,...)) and Humanoid.Start() (GiveDefaultItems(),
        // force-equips the prefab's default shield/armor) both run after the creature is created,
        // since Unity defers Start() on a freshly Instantiate()'d object until after the current
        // Update pass. Applying synchronously would let that vanilla arm-up logic silently overwrite
        // our gear with the creature's own default loadout. Waiting one frame guarantees both
        // Start() calls have already run, so our gear is applied last and wins the slot.
        public static void Apply(Humanoid humanoid, CreatureData creatureData)
        {
            if (humanoid == null || creatureData == null || !HasGear(creatureData))
                return;

            humanoid.StartCoroutine(ApplyNextFrame(humanoid, creatureData));
        }

        private static bool HasGear(CreatureData creatureData)
        {
            return (creatureData.removeEquipment != null && creatureData.removeEquipment.Count > 0)
                || (creatureData.equipItems != null && creatureData.equipItems.Count > 0);
        }

        private static IEnumerator ApplyNextFrame(Humanoid humanoid, CreatureData creatureData)
        {
            yield return null;

            // The creature may have been destroyed/despawned during that one frame of delay - bail
            // out instead of touching a dead object.
            if (humanoid == null)
                yield break;

            // Remove first so e.g. removing "Shield" can never strip a shield we are about to equip.
            RemoveEquipment(humanoid, creatureData.removeEquipment);

            yield return EquipItems(humanoid, creatureData.equipItems);
        }

        // VisEquipment.AttachItem (held/sheathed items, helmet, hair, beard) parents the new instance
        // with SetParent's keep-world-transform default, so it ends up at the item prefab's own world
        // scale whatever the creature's current scale is. A creature resized before it equips (the
        // normal redeem order) would therefore hold full-size gear, redeem-equipped or its own.
        // Multiply by the creature's size factor (current root scale / native, same as its attack
        // scale) to make the gear match. Relative on purpose: if the creature is resized after the
        // item was attached, the hierarchy scales the item by itself, so the factor is still 1 at
        // attach time. Visual only - attack reach never reads the item instance (the origin is a
        // character bone, the ranges are scaled by EntityScalePatchesWBTI, item colliders are
        // disabled), so this doesn't scale reach a second time. Body armor is skinned to the
        // skeleton and follows it already. Players are handled by PlayerScaleHelper.
        public static void ScaleAttachedItem(VisEquipment vis, GameObject item)
        {
            if (vis == null || item == null)
                return;

            Character character = vis.GetComponentInParent<Character>();

            if (character == null || character.IsPlayer())
                return;

            float scale = AttackScaleHelper.GetAttackScale(character);

            if (scale != 1f)
                item.transform.localScale *= scale;
        }

        // Unequips and drops from the creature's inventory every item matching the given types.
        // Vanilla GiveDefaultItem adds weapons to the inventory without equipping them, so "Weapon"
        // and "All" sweep the whole inventory; plain item-type entries (Shield, Helmet, ...) only
        // touch what is currently equipped. Works off the inventory rather than Humanoid's protected
        // slot fields, so every slot is covered without reflection.
        private static void RemoveEquipment(Humanoid humanoid, List<string> types)
        {
            if (types == null || types.Count == 0)
                return;

            RemovalFilter filter = RemovalFilter.Parse(types);
            Inventory inventory = humanoid.GetInventory();

            // Copy: GetAllItems returns the live list and we remove from it while iterating.
            foreach (ItemDrop.ItemData item in new List<ItemDrop.ItemData>(inventory.GetAllItems()))
            {
                if (!filter.Matches(item))
                    continue;

                humanoid.UnequipItem(item, triggerEquipEffects: false);
                inventory.RemoveItem(item);
            }
        }

        // The removeEquipment list parsed once up front, so an unknown entry is warned about a single
        // time per creature instead of once per inventory item.
        private class RemovalFilter
        {
            private bool m_all;
            private bool m_weapon;
            private readonly HashSet<ItemDrop.ItemData.ItemType> m_equippedTypes = new HashSet<ItemDrop.ItemData.ItemType>();

            public static RemovalFilter Parse(List<string> types)
            {
                RemovalFilter filter = new RemovalFilter();

                foreach (string type in types)
                {
                    string trimmed = type?.Trim();

                    if (string.Equals(trimmed, RemoveAll, StringComparison.OrdinalIgnoreCase))
                        filter.m_all = true;
                    else if (string.Equals(trimmed, RemoveWeapon, StringComparison.OrdinalIgnoreCase))
                        filter.m_weapon = true;
                    else if (TryParseItemType(trimmed, out ItemDrop.ItemData.ItemType itemType))
                        filter.m_equippedTypes.Add(itemType);
                    else
                        Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: unknown removeEquipment type '{type}', skipping.");
                }

                return filter;
            }

            public bool Matches(ItemDrop.ItemData item)
            {
                if (m_all)
                    return true;

                if (m_weapon && item.IsWeapon())
                    return true;

                return item.m_equipped && m_equippedTypes.Contains(item.m_shared.m_itemType);
            }

            // Exact (case-insensitive) name match only - Enum.TryParse would also accept numbers and
            // comma-separated lists, which could silently match unintended item types.
            private static bool TryParseItemType(string name, out ItemDrop.ItemData.ItemType itemType)
            {
                foreach (ItemDrop.ItemData.ItemType candidate in Enum.GetValues(typeof(ItemDrop.ItemData.ItemType)))
                {
                    if (string.Equals(candidate.ToString(), name, StringComparison.OrdinalIgnoreCase))
                    {
                        itemType = candidate;
                        return true;
                    }
                }

                itemType = default;
                return false;
            }
        }

        [Flags]
        private enum GearSlots
        {
            None = 0,
            Hands = 1,
            Helmet = 2,
            // Chest, legs, cape, utility and trinket: skinned to (or attached around) the body, so
            // they only fit a skeleton like the Player's.
            Body = 4,
        }

        // The creatures that can get equipment, and which slots. A fixed list: a creature only works
        // with gear when its attach points sit where gear belongs and its own attack animations suit
        // a held weapon, which only an in-game check shows (EQUIP_CREATURES_TODO.md). The Skeleton's
        // skeleton matches the Player's, so armor fits; the Draugr's doesn't, so it gets held items
        // and helmets only. The "_sleeping" variants aren't listed (not offered in the editor either).
        private static readonly Dictionary<string, GearSlots> SupportedCreatures = BuildSupportedCreatures();

        private static Dictionary<string, GearSlots> BuildSupportedCreatures()
        {
            const GearSlots skeleton = GearSlots.Hands | GearSlots.Helmet | GearSlots.Body;
            const GearSlots draugr = GearSlots.Hands | GearSlots.Helmet;

            return new Dictionary<string, GearSlots>
            {
                { ValheimCreatureType.Skeleton, skeleton },
                { ValheimCreatureType.Skeleton_aspect, skeleton },
                { ValheimCreatureType.Skeleton_DeepNorth, skeleton },
                { ValheimCreatureType.Skeleton_Friendly, skeleton },
                { ValheimCreatureType.Skeleton_Hildir, skeleton },
                { ValheimCreatureType.Skeleton_Hildir_nochest, skeleton },
                { ValheimCreatureType.Skeleton_Meadows, skeleton },
                { ValheimCreatureType.Skeleton_Meadows_noarcher, skeleton },
                { ValheimCreatureType.Skeleton_Mountains, skeleton },
                { ValheimCreatureType.Skeleton_Mountains_noarcher, skeleton },
                { ValheimCreatureType.Skeleton_NoArcher, skeleton },
                { ValheimCreatureType.Skeleton_Poison, skeleton },
                { ValheimCreatureType.Skeleton_Swamps, skeleton },
                { ValheimCreatureType.Skeleton_Swamps_noarcher, skeleton },

                { ValheimCreatureType.Draugr, draugr },
                { ValheimCreatureType.Draugr_Elite, draugr },
                { ValheimCreatureType.Draugr_Ranged, draugr },
            };
        }

        /// <summary>Whether the creature prefab can get equipment at all.</summary>
        public static bool IsGearSupported(string creaturePrefab)
        {
            return !string.IsNullOrEmpty(creaturePrefab) && SupportedCreatures.ContainsKey(creaturePrefab);
        }

        // Whether the creature can use the item: it is a supported creature, its family allows the
        // item's slot, and it can show it (CanShowItem). Used by the editor (on the creature prefab,
        // RedeemPrefabCatalog) and at spawn (on the instance), so both agree.
        public static bool CanEquip(string creaturePrefab, VisEquipment vis, ItemDrop item)
        {
            if (item == null || item.m_itemData?.m_shared == null)
                return false;

            if (string.IsNullOrEmpty(creaturePrefab) || !SupportedCreatures.TryGetValue(creaturePrefab, out GearSlots slots))
                return false;

            GearSlots slot = GetSlot(item.m_itemData.m_shared.m_itemType);

            return slot != GearSlots.None && (slots & slot) == slot && CanShowItem(vis, item);
        }

        private static GearSlots GetSlot(ItemDrop.ItemData.ItemType itemType)
        {
            switch (itemType)
            {
                case ItemDrop.ItemData.ItemType.Tool:
                case ItemDrop.ItemData.ItemType.Torch:
                case ItemDrop.ItemData.ItemType.OneHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft:
                case ItemDrop.ItemData.ItemType.Shield:
                case ItemDrop.ItemData.ItemType.Bow:
                    return GearSlots.Hands;

                case ItemDrop.ItemData.ItemType.Helmet:
                    return GearSlots.Helmet;

                case ItemDrop.ItemData.ItemType.Chest:
                case ItemDrop.ItemData.ItemType.Legs:
                case ItemDrop.ItemData.ItemType.Shoulder:
                case ItemDrop.ItemData.ItemType.Utility:
                case ItemDrop.ItemData.ItemType.Trinket:
                    return GearSlots.Body;

                default:
                    return GearSlots.None;
            }
        }

        // Whether this creature can show the item, judged the way VisEquipment attaches it: a held
        // item or helmet needs its joint (VisEquipment.AttachItem), body armor needs the body model,
        // and armor parts named "attach_<bone>" need that bone (VisEquipment.AttachArmor). Part of
        // CanEquip, as a safety check under the fixed support list. Also keeps out items vanilla
        // can't equip on this creature without an NRE: e.g.
        // Humanoid.EquipItem reads m_visEquipment.m_leftHand for a TwoHandedWeaponLeft without a null
        // check, and AttachArmor reads m_bodyModel for an "attach_skin" utility/trinket part.
        private static bool CanShowItem(VisEquipment vis, ItemDrop item)
        {
            if (vis == null || item == null || item.m_itemData?.m_shared == null)
                return false;

            switch (item.m_itemData.m_shared.m_itemType)
            {
                case ItemDrop.ItemData.ItemType.Tool:
                case ItemDrop.ItemData.ItemType.OneHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeapon:
                    return CanAttachItem(vis, item, vis.m_rightHand);

                // Humanoid.EquipItem puts a torch in the left hand next to a one-handed weapon,
                // otherwise in the right hand.
                case ItemDrop.ItemData.ItemType.Torch:
                    return CanAttachItem(vis, item, vis.m_rightHand) && CanAttachItem(vis, item, vis.m_leftHand);

                case ItemDrop.ItemData.ItemType.Shield:
                case ItemDrop.ItemData.ItemType.Bow:
                case ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft:
                    return CanAttachItem(vis, item, vis.m_leftHand);

                case ItemDrop.ItemData.ItemType.Helmet:
                    return CanAttachItem(vis, item, vis.m_helmet);

                // VisEquipment.SetChestEquipped/SetLegEquipped/SetShoulderEquipped do nothing
                // without a body model.
                case ItemDrop.ItemData.ItemType.Chest:
                case ItemDrop.ItemData.ItemType.Legs:
                case ItemDrop.ItemData.ItemType.Shoulder:
                    return vis.m_bodyModel != null && CanAttachArmor(vis, item);

                case ItemDrop.ItemData.ItemType.Utility:
                case ItemDrop.ItemData.ItemType.Trinket:
                    return CanAttachArmor(vis, item);

                default:
                    return false;
            }
        }

        // Mirrors VisEquipment.AttachItem (not a back attach): it uses the item's first child named
        // "attach" (parented to the joint) or "attach_skin" (skinned to the body model).
        private static bool CanAttachItem(VisEquipment vis, ItemDrop item, Transform joint)
        {
            Transform itemRoot = item.transform;

            for (int i = 0; i < itemRoot.childCount; i++)
            {
                string name = itemRoot.GetChild(i).name;

                if (name == "attach")
                    return joint != null;

                if (name == "attach_skin")
                    return vis.m_bodyModel != null;
            }

            return false;
        }

        // Mirrors VisEquipment.AttachArmor: every child named "attach_<x>" is one part, "attach_skin"
        // skinned to the body model, any other attached to the bone named <x> under the creature's
        // "Visual" child (or its root without one, as VisEquipment.Awake finds it). A missing bone
        // only skips that part in vanilla, but then the item doesn't show as made, so every part has
        // to fit.
        private static bool CanAttachArmor(VisEquipment vis, ItemDrop item)
        {
            Transform visual = vis.transform.Find("Visual");

            if (visual == null)
                visual = vis.transform;

            Transform itemRoot = item.transform;
            int parts = 0;

            for (int i = 0; i < itemRoot.childCount; i++)
            {
                string name = itemRoot.GetChild(i).name;

                if (!name.StartsWith("attach_", StringComparison.Ordinal))
                    continue;

                parts++;
                string joint = name.Substring("attach_".Length);

                if (joint == "skin")
                {
                    if (vis.m_bodyModel == null)
                        return false;
                }
                else if (Utils.FindChild(visual, joint) == null)
                {
                    return false;
                }
            }

            return parts > 0;
        }

        // Equips each prefab in order. Humanoid.EquipItem picks the slot from the item's own type
        // and unequips whatever it replaces, so no per-slot handling is needed here. An item this
        // creature can't use (CanEquip) is skipped: the editor already removes those, so this only
        // catches a profile that wasn't opened in the editor since, or was edited by hand.
        private static IEnumerator EquipItems(Humanoid humanoid, List<string> prefabNames)
        {
            if (prefabNames == null)
                yield break;

            foreach (string prefabName in prefabNames)
            {
                ItemDrop itemDrop = ResolveItemDrop(prefabName);

                if (itemDrop == null)
                    continue;

                if (!CanEquip(Utils.GetPrefabName(humanoid.gameObject), humanoid.GetVisEquipment(), itemDrop))
                {
                    Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: {humanoid.name} can't use '{prefabName}', skipping.");
                    continue;
                }

                ItemDrop.ItemData itemData = AddItem(humanoid, itemDrop, prefabName);

                if (itemData == null)
                    continue;

                AdaptAttackAnimation(humanoid, itemData);
                EnsureAmmo(humanoid, itemData);
                AdaptRangedWeapon(itemData);

                yield return EquipWithRetry(humanoid, itemData, prefabName);
            }
        }

        // Attack.Start fires the weapon's m_attackAnimation (plus a chain/random index) as an Animator
        // trigger and reports success even when the Animator has no such trigger - the creature then
        // "attacks" without any swing or hit event. Monster Animators don't have the player weapon
        // triggers (e.g. swing_longsword0), they use their own: "attack" for swords and the like,
        // "attack_mace" for clubs, "attack_bow" for bows. When the creature's Animator lacks the
        // weapon's own trigger, point this item's attack at the matching monster trigger instead.
        // Safe to mutate: PickupPrefab instantiates the item, so m_shared/m_attack are this instance's
        // own copy, not the prefab's. Chain/random indices are zeroed because the monster triggers
        // are plain names without an index suffix.
        private static void AdaptAttackAnimation(Humanoid humanoid, ItemDrop.ItemData itemData)
        {
            Attack attack = itemData.m_shared.m_attack;

            // Armor, shields etc. have no attack animation - skip before the Animator lookup.
            if (attack == null || string.IsNullOrEmpty(attack.m_attackAnimation))
                return;

            Animator animator = humanoid.GetComponentInChildren<Animator>();

            if (animator == null)
                return;

            if (AnimatorHasAttackTrigger(animator, attack))
                return;

            string monsterTrigger;

            if (itemData.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Bow)
                monsterTrigger = "attack_bow";
            else if (itemData.m_shared.m_skillType == Skills.SkillType.Clubs)
                monsterTrigger = "attack_mace";
            else
                monsterTrigger = "attack";

            if (!AnimatorHasTrigger(animator, monsterTrigger))
            {
                Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: {humanoid.name}'s Animator has neither '{attack.m_attackAnimation}' nor '{monsterTrigger}', '{itemData.m_shared.m_name}' will not be able to attack.");
                return;
            }

            Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: remapping '{itemData.m_shared.m_name}' attack animation '{attack.m_attackAnimation}' -> '{monsterTrigger}' for {humanoid.name}.");

            attack.m_attackAnimation = monsterTrigger;
            attack.m_attackChainLevels = 1;
            attack.m_attackRandomAnimations = 0;
        }

        // How close a target must be before a ranged weapon's AI starts shooting. MonsterAI walks up
        // to m_aiAttackRange before attacking, and player weapons keep the 2 m default meant for
        // melee, so a creature with a player bow would close to melee distance first.
        private const float RangedAiAttackRange = 30f;

        // Two things differ between a player and a creature firing a drawn bow:
        // - The AI range above.
        // - Draw: a player's draw time scales projectile velocity, accuracy and damage by the draw
        //   percentage (Attack.m_bowDraw). A creature never draws (Humanoid.m_attackDrawTime stays 0),
        //   so the percentage is 0 and the arrow leaves at minimum velocity with its damage scaled
        //   down to nothing. Clearing m_bowDraw on this item's own copy makes it fire at full power,
        //   like a monster bow.
        private static void AdaptRangedWeapon(ItemDrop.ItemData itemData)
        {
            Attack attack = itemData.m_shared.m_attack;

            if (attack == null || (!attack.m_bowDraw && string.IsNullOrEmpty(itemData.m_shared.m_ammoType)))
                return;

            attack.m_bowDraw = false;

            if (itemData.m_shared.m_aiAttackRange < RangedAiAttackRange)
                itemData.m_shared.m_aiAttackRange = RangedAiAttackRange;
        }

        // Player weapons that use ammo (bows, crossbows) have no projectile of their own: Attack.Start
        // refuses to fire without a matching ammo item in the shooter's inventory (HaveAmmo), and the
        // projectile, velocity and ammo damage come from that item. Vanilla monster bows avoid this
        // with an empty m_ammoType, which a player bow doesn't have. So give the creature a full stack
        // of a basic ammo item matching the weapon's m_ammoType. Each shot consumes one; a full stack
        // outlasts any redeem. Skipped when the inventory already holds matching ammo.
        private static readonly Dictionary<string, string> DefaultAmmoByType = new Dictionary<string, string>
        {
            { "arrow", "ArrowWood" },
            { "bolt", "BoltBone" },
        };

        private static void EnsureAmmo(Humanoid humanoid, ItemDrop.ItemData weapon)
        {
            string ammoType = weapon.m_shared.m_ammoType;

            if (string.IsNullOrEmpty(ammoType))
                return;

            if (humanoid.GetInventory().GetAmmoItem(ammoType) != null)
                return;

            GameObject ammoPrefab = FindAmmoPrefab(ammoType);

            if (ammoPrefab == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: no ammo prefab found for ammo type '{ammoType}', '{weapon.m_shared.m_name}' will not be able to fire.");
                return;
            }

            int maxStack = ammoPrefab.GetComponent<ItemDrop>().m_itemData.m_shared.m_maxStackSize;
            ItemDrop.ItemData ammo = humanoid.PickupPrefab(ammoPrefab, maxStack, autoequip: false);

            if (ammo == null)
                Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: could not add '{ammoPrefab.name}' ammo to {humanoid.name}'s inventory, '{weapon.m_shared.m_name}' will not be able to fire.");
        }

        private static GameObject FindAmmoPrefab(string ammoType)
        {
            if (DefaultAmmoByType.TryGetValue(ammoType, out string prefabName))
            {
                GameObject prefab = PrefabManager.Instance.GetPrefab(prefabName);

                if (prefab != null && prefab.GetComponent<ItemDrop>() != null)
                    return prefab;
            }

            // Unknown ammo type (modded weapon): take any ammo item that matches it.
            if (ObjectDB.instance == null)
                return null;

            foreach (GameObject candidate in ObjectDB.instance.m_items)
            {
                ItemDrop itemDrop = candidate != null ? candidate.GetComponent<ItemDrop>() : null;

                if (itemDrop != null
                    && itemDrop.m_itemData.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Ammo
                    && itemDrop.m_itemData.m_shared.m_ammoType == ammoType)
                    return candidate;
            }

            return null;
        }

        // Mirrors the trigger name Attack.Start builds: base + chain index, base + random index, or
        // the plain base name.
        private static bool AnimatorHasAttackTrigger(Animator animator, Attack attack)
        {
            string name = attack.m_attackAnimation;

            if (attack.m_attackChainLevels > 1)
                return AnimatorHasTrigger(animator, name + "0");

            if (attack.m_attackRandomAnimations >= 2)
                return AnimatorHasTrigger(animator, name + "0");

            return AnimatorHasTrigger(animator, name);
        }

        // Animator.parameters allocates a new array on every access. The trigger names only depend on
        // the controller, which every creature of a kind shares, so collect them once per controller.
        private static readonly Dictionary<RuntimeAnimatorController, HashSet<string>> s_triggerNamesByController =
            new Dictionary<RuntimeAnimatorController, HashSet<string>>();

        private static bool AnimatorHasTrigger(Animator animator, string name)
        {
            RuntimeAnimatorController controller = animator.runtimeAnimatorController;

            if (controller == null)
                return false;

            if (!s_triggerNamesByController.TryGetValue(controller, out HashSet<string> triggerNames))
            {
                triggerNames = new HashSet<string>();

                foreach (AnimatorControllerParameter parameter in animator.parameters)
                {
                    if (parameter.type == AnimatorControllerParameterType.Trigger)
                        triggerNames.Add(parameter.name);
                }

                s_triggerNamesByController[controller] = triggerNames;
            }

            return triggerNames.Contains(name);
        }

        // Humanoid.EquipItem refuses while the creature is mid-attack or mid-dodge (plausible for a
        // creature that spawns next to a player), so keep trying for a bounded number of frames. Any
        // other refusal (durability, missing DLC) won't resolve by waiting and fails right away. On
        // failure the item is dropped from the inventory again so it can't be picked up later by
        // MonsterAI's weapon selection.
        private static IEnumerator EquipWithRetry(Humanoid humanoid, ItemDrop.ItemData itemData, string prefabName)
        {
            for (int attempt = 0; ; attempt++)
            {
                if (humanoid == null)
                    yield break;

                // No equip effects: this re-runs on every client each time the creature loads, and
                // would otherwise replay the equip sound/VFX for gear it was already wearing.
                if (humanoid.EquipItem(itemData, triggerEquipEffects: false))
                    yield break;

                bool busy = humanoid.InAttack() || humanoid.InDodge();

                if (!busy || attempt >= EquipRetryFrames)
                    break;

                yield return null;
            }

            Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: could not equip '{prefabName}' on {humanoid.name}.");
            humanoid.GetInventory().RemoveItem(itemData);
        }

        // The item prefab's ItemDrop, or null (logged) if it can't be resolved or equipped. A
        // missing/unresolvable item is logged and skipped, not thrown - cosmetic gear failing to
        // resolve shouldn't abort the whole creature spawn.
        private static ItemDrop ResolveItemDrop(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
                return null;

            GameObject itemPrefab = PrefabManager.Instance.GetPrefab(prefabName);

            if (itemPrefab == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: could not find item prefab '{prefabName}' to equip, skipping.");
                return null;
            }

            ItemDrop itemDrop = itemPrefab.GetComponent<ItemDrop>();

            if (itemDrop == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: prefab '{prefabName}' has no ItemDrop component, cannot equip.");
                return null;
            }

            // Checked before touching the inventory: Inventory.AddItem merges a stackable item into an
            // existing stack and returns true without adding the picked-up instance itself, so a
            // stackable item can never be equipped this way and must not mutate the inventory.
            if (itemDrop.m_itemData.m_shared.m_maxStackSize > 1)
            {
                Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: '{prefabName}' is a stackable item and cannot be equipped, skipping.");
                return null;
            }

            return itemDrop;
        }

        // Adds the item to the humanoid's own inventory via Humanoid.PickupPrefab - the same route
        // vanilla GiveDefaultItem uses for a monster's default loadout. It instantiates the prefab (so
        // ItemDrop.Awake runs and m_dropPrefab is set, which Humanoid.SetupVisEquipment needs) and
        // moves its ItemData into the inventory. Humanoid.EquipItem requires the item to already be a
        // member of the inventory. Returns null if the item could not be added.
        private static ItemDrop.ItemData AddItem(Humanoid humanoid, ItemDrop itemDrop, string prefabName)
        {
            ItemDrop.ItemData itemData = humanoid.PickupPrefab(itemDrop.gameObject, 0, autoequip: false);

            // What Humanoid.EquipItem needs is this exact instance being in the inventory, so verify
            // that rather than trusting PickupPrefab's result alone.
            if (itemData == null || !humanoid.GetInventory().ContainsItem(itemData))
            {
                Jotunn.Logger.LogWarning($"[WBTI] CreatureGearHelper: could not add '{prefabName}' to {humanoid.name}'s inventory (inventory full?), skipping.");
                return null;
            }

            return itemData;
        }
    }
}
