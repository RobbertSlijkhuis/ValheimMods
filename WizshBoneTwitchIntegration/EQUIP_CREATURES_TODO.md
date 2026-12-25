# Equipment on creatures: per-creature support

Started 2026-12-12. The redeem editor let any equip item be put on any creature ("Equip items" on a creature entry,
`CreatureData.equipItems`), but most creatures can't show or use them. A generic approach was built and tested in-game,
and it didn't hold up. Decided: support chosen creatures with their own implementation, shared where creatures are
alike.

## Goal (decided 2026-12-12)

1. **Per-creature support list.** Only listed creatures can get equipment. Creatures that are alike share one entry
   (e.g. `Skeleton`, `Skeleton_Poison`); others get their own.
2. **Their own attack animations.** An equipped weapon uses an attack animation of that creature, chosen per entry
   (e.g. Troll melee → `swing_logh`/`swing_logv`), not found by a search.
3. **Their own attacks, swapped.** Where it fits, replace a creature's own weapon visual with another item on the
   right object (e.g. the Troll's log becomes a huge hammer). Needs to know the creature's own objects, hence a
   per-creature implementation.
4. **Attach points added in code.** For a creature without the needed attach point (or without `VisEquipment`), add a
   child object under the right bone with a tuned offset/rotation and point `VisEquipment` at it (like PlayAsSkeleton's
   `*_attach` points, `PlayAsSkeleton/helpers/SkeletonHelper.cs:40-48`).
5. **Viewer config.** Equipment a creature supports (e.g. a helmet) can also be set per viewer, like the viewer color
   (`ViewerEntry`).

## Findings

### Which creatures can show gear (temporary log line, `LogOutput.log`, 2026-12-12)

From the `[WBTI] Gear:` lines (`RedeemPrefabCatalog.LogCreatureGear`):

| Creature | VisEquipment | Attach points | Skeleton = Player's | Own attacks (trigger:type) |
|---|---|---|---|---|
| Skeleton | yes | all, body model | **yes** | `attack`:Horizontal, `attack_bow`:Projectile |
| Skeleton_Poison | yes | all, body model | yes | `attack_mace`:Horizontal |
| Draugr | yes | all, body model | no | `attack`:Horizontal, `attack_bow`:Projectile |
| Draugr_Elite | yes | all, body model | no | `attack`:Horizontal |
| Goblin (Fuling) | yes | all, body model | no | `swing_longsword`:Horizontal, `spear_throw`:Projectile |
| Dverger | yes | all, body model | no | `attack_cast`:Projectile, `attack_poke`:Horizontal |
| Troll | yes | hands only (no helmet, no body model) | n/a | `punch`:Horizontal, `attack`:Vertical, `throw`:Projectile, `swing_logv`:Vertical, `swing_logh`:Horizontal |
| Abomination | yes | hands + helmet, no body model | n/a | `attack`:Horizontal, `attack2`/`attack3`:Area |
| Greydwarf (all kinds) | **no** | - | - | `attack`, `throw`, shaman `spray`/`heal` |
| Gjall | no | - | - | `attack_spit`, `attack_eggs` (Projectile) |

The Goblin's own Animator already has Player trigger names (`swing_longsword`, `spear_throw`), so player swords/clubs
already play its own matching animation.

### What was seen in-game (2026-12-12)

- **Skeleton** can do the most (its skeleton matches the Player's, so armor fits too).
- **Draugr** doesn't wear gear (armor): its skeleton differs from the Player's.
- **Troll** can't use melee weapons: the generic search gave every melee weapon `punch` (the first Horizontal attack in
  its list; the log swings come last, from `m_randomSets`). A bow got `throw`.
- **Abomination** does its normal attacks with a spear stuck to its leg: its right-hand attach point exists but isn't
  meant for gear.
- **Sledge** (`Area` attack) finds no matching attack on any creature.

### Game behavior (checked in the decompiled game code)

- **No `VisEquipment`:** the item is still equipped (it counts for attacks and equip status effects) but invisible:
  `Humanoid.SetupEquipment` skips visuals when `m_visEquipment` is null. `Humanoid.Awake` reads it with
  `GetComponent<VisEquipment>()`, so one added to the prefab is picked up.
- **NRE:** `Humanoid.EquipItem` reads `m_visEquipment.m_leftHand` for a `TwoHandedWeaponLeft` without a null check.
  `VisEquipment.AttachArmor` reads `m_bodyModel` for an `attach_skin` part of a utility/trinket item without a check.
- **Missing joint:** `VisEquipment.AttachItem` with a null joint parents the item to nothing (loose in the world).
  Chest/legs/cape do nothing without `m_bodyModel`.
- **Skinned armor** (`attach_skin`) takes over the creature's `m_bodyModel.bones` as-is, so it only fits a skeleton
  like the Player's.
- **Attacks:** `Attack.Start` only fires the trigger name and counts as an attack even when the Animator lacks it. The
  hit comes from the clip's `Hit` animation event (`CharacterAnimEvent.Hit` → `Humanoid.OnAttackTrigger` → the current
  attack), so a borrowed animation still uses the equipped item's damage, range and projectile.
- **AI weapon choice:** `Humanoid.EquipBestWeapon` picks among all inventory weapons by range and interval only, at
  random among the ones in range. It doesn't check whether the Animator has the trigger, so a weapon without a usable
  animation is still picked and "attacks" without effect.
- **Own weapons on the prefab:** `Humanoid.m_defaultItems`, `m_randomWeapon`, `m_randomSets[].m_items`,
  `m_randomItems[].m_prefab`. The Troll with/without a log is `m_randomSets`.

### Player animator on a creature

PlayAsSkeleton gives its own skeleton model the Player's `runtimeAnimatorController` (`SkeletonHelper.cs:89`). That
works because the model has the Player's bone paths. Unity plays clips by bone path (generic rig), so this only fits
creatures built like the Player: from the log, only the Skeleton for sure. It also replaces all of the creature's
animations (walk, idle, hit), and its own attack triggers are then gone, so its natural weapons would have to go too.
Adding a single attack to a creature's Animator isn't possible at runtime (only swapping a clip in an existing state,
`AnimatorOverrideController`), and Unity can't tell at runtime which clip a trigger plays.

## Editor: Skeleton and Draugr only (decided 2026-12-12)

- **Families, fixed list** (`CreatureGearHelper.SupportedCreatures`, names from `types/ValheimCreatureType.cs`; none
  come from another mod, the only file in the profile that contains them is WBTI's own DLL):
  - Skeleton family: `Skeleton`, `Skeleton_aspect`, `Skeleton_DeepNorth`, `Skeleton_Friendly`, `Skeleton_Hildir`,
    `Skeleton_Hildir_nochest`, `Skeleton_Meadows`(`_noarcher`), `Skeleton_Mountains`(`_noarcher`),
    `Skeleton_NoArcher`, `Skeleton_Poison`, `Skeleton_Swamps`(`_noarcher`). All slots.
  - Draugr family: `Draugr`, `Draugr_Elite`, `Draugr_Ranged`. Held items and helmets only.
  - `_sleeping` variants not listed (not offered in the creature dropdown either).
  - Alternative: match by name prefix (`Skeleton*`, `Draugr*`). Would also cover modded variants without code
    changes, but a mod could reuse the name for a creature with another rig. Chosen against: a fixed list only
    contains creatures checked in-game.
- **Checked items first in every checklist** (`SearchableChecklist.SelectedFirst`), on open and when the search
  changes, not on each click (rows would jump under the cursor). Alternative: only the creature lists, or live on each
  click; chosen against by the user.

## Current code (uncommitted, 2026-12-12)

- **Keep:** `CreatureGearHelper.CanEquip` (support list + family slots + `CanShowItem`, which mirrors how
  `VisEquipment` attaches an item and keeps out the NREs above), skip at spawn in `CreatureGearHelper.EquipItems`, and
  the editor part in `CreatureEntryFields.RefreshEquipItems`: "Equip items" disabled for creatures not on the list,
  lists only items the creature can use, removes saved items it can't use when a creature is opened or its prefab
  changes. "Remove equipment" stays enabled for every creature (the Normal profile's Balloon uses `All` on a Gjall to
  take its attacks away). `RedeemPrefabCatalog`: `CanEquip`, `GetEquippableItemsFor`.
- **Attack animations: reverted to the committed version (2026-12-12).** `CreatureGearHelper.AdaptAttackAnimation`
  again remaps a weapon whose trigger the Animator lacks to `attack_bow` (bows), `attack_mace` (clubs) or `attack`,
  when the Animator has that trigger. The generic donor search (borrow the first matching attack from the creature's
  own weapons) was removed: the code review found it broke Skeleton/Draugr variants that the old fallback handled -
  no own bow (`Skeleton_NoArcher`, `Skeleton_Poison`, `Skeleton_DeepNorth`, `*_noarcher`, `Draugr_Elite`), no own
  melee weapon (`Draugr_Ranged`), the fire nova as "bow" animation on `Skeleton_Hildir`, and the sword swing for clubs.
  The per-family animation choice (To do 2) replaces the fallback once more families are added. A weapon with no
  matching trigger at all is still left as is (logged), as decided for testing.
- **Remove:** the temporary log line (`RedeemPrefabCatalog.LogCreatureGear`, `GetPlayerBoneNames`, `SetOrNull`,
  marked `// TEMP`), once it's no longer needed for adding families.

## Left as is (code review, 2026-12-12)

Both left as is because the current behavior worked well enough in-game, and changing it would mean testing it again.

- **Texture-only chest/legs armor is rejected.** `CreatureGearHelper.CanAttachArmor` requires at least one `attach_`
  part, but vanilla also shows chest/legs through `m_armorMaterial` on the body model (`VisEquipment.SetChestEquipped`/
  `SetLegEquipped`). Such armor isn't offered for Skeletons, is removed from saved entries and skipped at spawn.
  Alternative: allow chest/legs whenever the creature has a body model (one line in `CanShowItem`); cost: a new
  in-game test of armor on every Skeleton variant. Unverified which vanilla armors are texture-only.
- **Draugr can get a skinned (`attach_skin`) helmet or held item.** `CanAttachItem` accepts `attach_skin` whenever
  there's a body model; vanilla gives the part the Draugr's own bones, so it would show distorted. Alternative: accept
  `attach_skin` only for families with `GearSlots.Body`; cost: a new in-game test. Unverified whether any vanilla
  helmet or held item uses `attach_skin`. Before this work there was no check at all, so this isn't a regression.

## To do

1. Next families to consider: Goblin (own Player-named triggers), Dverger, Troll (own log swings, maybe swap the log).
2. Extend the support entry (now creature prefabs + slots) with: attack animation per weapon kind (melee, ranged);
   added attach points (bone path, offset, rotation); optional own-weapon swap.
3. ~~Editor: filter "Equip items" by the entry's slots; keep the automatic removal.~~ Done for Skeleton/Draugr.
4. Viewer config: which equipment a viewer can set, how it's chosen per creature (only slots the creature supports).
   Store it on the creature when it spawns, like the viewer color (`VIEWER_COLOR_TODO.md`): looking it up by name on
   every game goes out of sync.
5. Decide what to do with a weapon a supported creature has no animation for (hide it, or let the AI never pick it via
   a high `m_aiAttackRangeMin` on the item's own copy).

## Alternatives considered

- **Editor follows `VisEquipment` instead of a support list (built, rejected 2026-12-12).** No list to maintain, but
  the Abomination and Troll have a `VisEquipment` with attach points that aren't meant for gear.
- **Generic: borrow the first matching attack from the creature's own weapons (built, rejected 2026-12-12).** No
  per-creature work, but the first match is often the wrong animation (Troll `punch`/`throw`) and attach points that
  exist aren't always meant for gear (Abomination). Chosen against after the in-game test.
- **Player animator on every creature.** Gives real player swings, but only fits creatures with the Player's bone
  paths (Skeleton), and replaces all their animations. Still possible per entry for the Skeleton family.
- **Swap single clips (`AnimatorOverrideController`).** Can only replace an existing state's clip, needs a hardcoded
  trigger-to-clip map, and the clip must fit the skeleton (same problem as above). Not pursued.
- **Retargeting skinned armor to other skeletons.** Would need re-rigging each item per creature in Unity. Not pursued.
- **Add attach points by changing the vanilla prefab vs. cloning it as our own creature (open).** Changing it is one
  creature in the list and is the same on every client, but affects every creature of that kind, not just redeem
  spawns. A clone (e.g. `Greydwarf_WBTI`) leaves vanilla alone but adds a separate creature to the list.
- **Hide weapons a creature can't attack with vs. allow them (open, see To do 5).** Allowed for now, for testing.
