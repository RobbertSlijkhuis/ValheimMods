# Spawn animals with the creature redeem (todo)

Found 2026-12-04, left for later. Animals (Deer, Deer_White, Hare, Chicken, Hen, Seal, Seal_Pup) already have an entry in
`CreatureHelper.BuildValheimCreatures` and a constant in `ValheimCreatureType`, but they can't be spawned by a redeem.

## Why not today

- The creature dropdown (`GUI/editors/RedeemPrefabCatalog.cs`) only lists prefabs with a `Humanoid` and a `MonsterAI`.
  Animals have `AnimalAI` (a `BaseAI`) and no `Humanoid`.
- `CreatureHelper.SpawnCreature` destroys a spawned creature without a `MonsterAI` or `Humanoid` and throws.

## The change

1. **Dropdown:** list every prefab with a `Character` and a `BaseAI`, except the `Player`. This can also bring in other
   creatures that have a `Character` but no `Humanoid`.
2. **`CreatureHelper.SpawnCreature`:** require a `Character` and a `BaseAI`. `WakeUpAfterDelay` only with a `MonsterAI`;
   `LookAt` is on `BaseAI` (protected in the game, the publicized assembly makes it callable).
3. **`components/TwitchCreaturePersistentData.cs`:**
   - `ApplyHumanoid` (name, faction, group, boss settings) and `ApplySpawnStats` (level, max health, scaling) on
     `Character` instead of `Humanoid`. Verified in the game code: `m_name`, `m_group`, `m_faction`, `m_boss`,
     `m_bossEvent`, `m_defeatSetGlobalKey`, `SetLevel` and `SetMaxHealth` are all on `Character`.
   - `ApplyMonsterAI` (mist vision, idle sounds) on `BaseAI` instead of `MonsterAI`: `m_mistVision`,
     `m_idleSoundChance`, `m_idleSoundInterval`, `m_alertedEffects` and `DoIdleSound` are on `BaseAI`.
   - `ApplyTameable`: skip with a warning when there is no `MonsterAI`. `tameable.m_monsterAI.MakeTame()` would throw
     (`Tameable.Awake` sets `m_monsterAI = GetComponent<MonsterAI>()`).

## What an animal ignores or how it behaves

- Friendly, commandable, follow, "Always follow owner": need a `MonsterAI`, skipped.
- Gear (equip / remove items): needs a `Humanoid`; `CreatureGearHelper.Apply` already does nothing without one.
- Talk: works, through `TwitchCreatureClaim.SetupSimpleTalk` (no `MonsterAI`).
- Damage scaling: animals don't attack.
- Max spawned (`GetNrOfSpecificTwitchInstances` counts every `BaseAI`), `WBTIRemoveCreatures` (checks for a `Character`)
  and claims already handle `AnimalAI` creatures.
- Summoned children (`ApplyInheritedScaling`): unchanged, animals summon nothing.
- Surprise chest: spawns through `SpawnCreature` and picks from the same dropdown, so animals work there too.
- The redeem form still shows settings that do nothing for an animal (friendly, commandable, gear, mist vision). Hiding
  them is a separate GUI change.

## Not verified

- Whether `Hen` and `Chicken` have a `MonsterAI` (`Hen` has a `Tameable`). The change works either way.
- The tiers of the animals in `BuildValheimCreatures` are guesses (Deer 1.0, Hare/Chicken/Hen 5.0, Seal 8.0;
  `Deer_White` 1.0 because its biome is unknown).
