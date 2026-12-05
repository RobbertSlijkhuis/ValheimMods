# Multiplayer - how redeem objects sync

First written 2026-10-09, rewritten 2026-12-04 after objects from a redeem started carrying their own settings.
Profile **Sync** itself is covered in `SYNC_ISSUES.md`. Nothing here has been tested with a second client yet.
"Verified" below means read in code or in the decompiled game assembly, not tested in-game.

> **Linked to profile Sync:** spawned objects now carry their own settings, so a player without the redeem sees
> and uses them the same. Whether Sync is still needed, and in what form, is open; the Sync work in
> `SYNC_ISSUES.md` stays on hold until that is decided.

## The rule

An object from a redeem stores its settings in its own ZDO when it spawns. Every game reads them from there, so no
game depends on its own profile. Later redeem edits don't change objects that are already in the world.

- **Larger settings** are stored as YAML (`helpers/DataYamlHelper.cs`): `ToYaml` writes only the fields that differ
  from their default, by name (`RedeemData.MinimalDictionary`), so adding a field later never breaks saved objects.
  `FromYaml` ignores unknown fields and returns null, with a warning, when the text can't be read.
- **Anything that changes after spawning** gets its own ZDO key. Only the owner writes it.
- **One-off events** use an RPC: opening a chest, and the follow/stay emotes.
- **Version check:** `[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Patch)]`
  (`WizshBoneTwitchIntegration.cs`). Everyone needs the same version, because another version reads these keys
  differently or not at all.
- **Viewer colours, visual viewer effects, the flashbang and the Settings tab** (safe zones, indestructible) stay
  local: they come from each player's own files and are never saved on an object.

## Surprise chest (`components/TwitchSurpriseChest.cs`)

| Key | Type | Written |
|---|---|---|
| `WBTI_SurpriseChest_Data` | YAML of `SurpriseChestData`, loot already rolled | once |
| `WBTI_SurpriseChest_RedeemerName`, `WBTI_SurpriseChest_RedeemTitle` | string | once |
| `WBTI_SurpriseChest_IgnoreWard` | bool | once |
| `WBTI_SurpriseChest_Opened` | bool | when opened |
| `WBTI_SurpriseChest_NextItem` | int | per loot entry |

- Loot is rolled when the chest spawns (`SurpriseChestHelper.RollLoot`) and saved in the YAML.
- **Opening:** `TryTriggerOpen` sends the RPC `WBTI_SurpriseChest_RequestOpen`. Only the owner acts on it, and only
  while the chest is closed, so two players can't both spawn the loot. A lost request just means pressing again.
  Verified: `InvokeRPC` goes to everyone when there is no owner, hence the owner check in the handler.
- **Handing out loot:** the owner runs the steps from `Update`, based on `Opened` and `NextItem`. `NextItem` is
  raised before the entry spawns, so an error loses one entry at most and never repeats one. When the owner leaves,
  the next owner carries on. Waits are local and start over on an owner change.
- **Old chests (1.0.2 text):** a closed one is migrated by an owner that has the redeem. An open one despawns after
  10 seconds, no redeem needed.

## Creatures (`components/TwitchCreaturePersistentData.cs`)

| Key | Type | Changes later |
|---|---|---|
| `WBTI_Creature_Data` | YAML of `CreatureData` | no |
| `WBTI_Creature_RedeemerName`, `WBTI_Creature_RedeemTitle` | string | no |
| `WBTI_Creature_IgnoreWard`, `WBTI_Creature_SameFaction` | bool | no |
| `WBTI_Creature_MaxHealth`, `WBTI_Creature_DamageMultiplier` | float, worked out at spawn | no |
| `WBTI_Spawner_Scaling`, `WBTI_Spawner_DamageScale`, `WBTI_Spawner_HealthScale` | the spawner's general settings at spawn (`models/SpawnerSettings.cs`) | no |
| `ZDOVars.s_follow` (the game's own) | name of the followed player, empty means stay | yes |

- `Awake` applies the YAML on every game, without a redeem lookup.
- **Profile settings** (same faction, scaling, general scales) are resolved at spawn and saved, so games on
  different profiles agree. A chest and a summoner pass theirs on to the creatures they spawn.
- **Level, max health and the damage multiplier** are set once, at spawn. `Start` (owner only) puts the saved max
  health back, because `Character.Awake` resets the max health of a creature at full health when its owner loads it.
- **Follow/stay emotes:** the RPC `WBTI_Creature_SetFollow`, one per friendly creature in range. Only the owner saves
  it.
- **Old creatures (1.0.2 text `viewer|title|prefab|ignoreWard|following|summonedPrefab`):** a game with the redeem
  applies it as before; once it owns the creature it writes the new keys.

## Monster attack / AI range scaling

- `helpers/AttackScaleHelper.cs` + `harmony/EntityScalePatchesWBTI.cs` multiply a resized Twitch creature's
  attack geometry by its root `localScale.x` (set from `CreatureData.size`):
  - `Attack.DoMeleeAttack` and `Attack.DoAreaAttack`: range, height, offset, ray widths (temporary, restored in a
    finalizer).
  - `Attack.GetProjectileSpawnPoint`: height, range, offset.
  - `MonsterAI.UpdateAI`: every inventory weapon's `m_aiAttackRange` / `m_aiAttackRangeMin`, so a shrunk monster
    does not start swinging from outside its reach (restored in a finalizer, de-duplicated by `SharedData`).
- The local player uses `PlayerScaleHelper.CurrentScale`; other players are ignored (their attacks are never
  simulated on this client).
- Level effects are **not** included: `LevelEffects` scales a child transform, not the root, so a levelled
  monster keeps vanilla reach. Intended, matches vanilla.
- **Multiplayer:** only the creature's owner runs `UpdateAI` / `Attack`, so only the owner's scale matters. Every
  game applies the size from `WBTI_Creature_Data`, so the reach is right whichever game owns the creature.

## Manual claims (`!claim`, `claim:`) (`models/ClaimData.cs`)

| Key | Type |
|---|---|
| `WBTI_Claim_UserName` | string, empty means not claimed |
| `WBTI_Claim_DisplayName` | string |
| `WBTI_Claim_ChannelId` | string, Twitch ID of the streamer who manages the claim, empty for an unstamped `claim:` |
| `WBTI_Claim_Permanent` | bool |

- `ClaimData` is the only place that knows these keys. Verified: `ZDO.Serialize` sends all keys of a ZDO together,
  so the four can't arrive separately.
- Other games see a change through `TwitchBasePersistentData.WatchClaim`, which polls the claim once a second (a ZDO
  has no change event).
- **A creature spawned by a redeem** stays the claim of its redeemer until it dies or is removed. `!unclaim`,
  `WBTIUnclaim`, `unclaim:` and `claim:` do nothing on it (`TwitchCreatureClaim.IsRedeemCreature`).
- **Old claims (1.0.2 text `Name|||False|<following>|`)** are converted by the owner, no redeem needed.

## Damage objects and placed pieces

| Key | Type | Component |
|---|---|---|
| `WBTI_Damage_Data` | YAML of `DamageData` | `TwitchPersistentDamage` |
| `WBTI_Piece_AllowDrops` | bool | `TwitchPiecePersistentData` |
| `WBTI_Impact_Landed` | bool | `TwitchImpactSettings` (flag `ImpactSettings`) |

- Verified: `ImpactEffect`, `Aoe` and `Fire` only deal damage on the owner's game, which can be any player's. The
  saved damage makes that the same for everyone.
- Damage based on max health and armor is worked out once, at spawn, from the spawner's player, and saved.
- A fire lit by a damage object copies its YAML (`PropagateToFire`).
- **Falling objects** (`TwitchImpactSettings`, patch `harmony/ImpactPatchesWBTI.cs`): while falling they can hurt
  players and deal the redeem's damage, scaled by speed up to `m_maxVelocity` 30 (the game scales impact damage
  between `m_minVelocity` and `m_maxVelocity`; first impacts measured at 40+ m/s). The first real impact lands them:
  the owner saves `WBTI_Impact_Landed` after that hit (postfix), and from then on they have their prefab's own damage
  and `m_maxVelocity`, read from the prefab. Hits slower than `m_minVelocity` and hits on another shower object that is
  still falling don't count. The prefix checks the saved flag before every hit, so a game that takes control later
  uses the landed settings too.
- **Old objects (1.0.2 text `redeemerName|title`):** migrated by an owner that has the redeem. Old falling objects
  with that text count as landed.

## Timers (`components/TwitchPersistentDestruction.cs`, `components/TwitchTerrainReset.cs`)

| Key | Type |
|---|---|
| `WBTI_Destruction_EndAt` | long, world time in ms, 0 means no timer |
| `WBTI_Destruction_PausedLeft` | long, ms left while a time stop holds the object, 0 means not paused |
| `WBTI_Destruction_Effect` | int, `DestructionEffect` (none, small, medium) |
| `PersistentBreakOnDestroy_WBTI` | bool |
| `WBTI_TerrainReset_EndAt` | long, world time in ms |

- World time (`ZNet.GetTimeSeconds()`) is sent by the server to everyone, so every game shows the same countdown.
  Verified in `ZNet.UpdateNetTime`: it stands still while a server has no players, and while single player is
  paused. Sleeping skips it ahead.
- Each timed object checks its end time every 0.25 s. Only the owner pauses, resumes and ends it, and plays the
  effect. Without an owner, the server gives the object to a player in range (`ZDOMan.ReleaseNearbyZDOS`).
- **Time stop:** a timer pauses while its object is inside any running time stop zone, whatever the zone's settings
  and whether or not the zone freezes the object (the boat it is anchored to, weather, mist, traps and pieces are
  never frozen). A time stop zone's own timer never pauses. The owner checks the zones loaded in its own game
  (`TwitchTimeStopZone.IsInsideAnyZone`) and saves the time left; after the zone ends it waits 2 s before resuming,
  so a time stop zone that is still loading can pause it again first.
- **Traps in a time stop:** a trap inside a running zone doesn't fire (`TimeStopPatchesWBTI.Trap_OnTriggerEnter_Prefix`).
  `TwitchTrapTimeStopHold` remembers who stepped on it and fires it once the zone ends for whoever is still on it. The
  game only fires a trap in the game of the player or creature standing on it, and that game checks its own zones.
- **Boat death credit:** every game calls `DeathCreditHelper.NoteBoatExpiring` once less than 1 s is left. It can
  still miss when a game's world time runs more than about 0.75 s behind the owner's (decided to leave it).
- **Terrain edits:** the marker carries the edit itself (`WBTI_TerrainEdit_Data`: settings and stamps). Only the owner
  of a piece of terrain can save it (`TerrainComp.Save`), so every game applies the edit to the pieces it owns, and
  records the marker's ZDOID in that piece's ZDO (`WBTI_TerrainEdits_Applied`) in the same step, so an edit is never
  applied twice or missed. Only the spawning game creates a `TerrainComp` where there is none, at the redeem. Once the
  reset time has passed, every game resets the pieces it owns within the radius and records it
  (`WBTI_TerrainEdits_Reset`, the last 32); the marker's owner removes the marker once every piece in the area,
  loaded on its game, has. Other games get the terrain change through the game's own sync (verified:
  `TerrainComp.CheckLoad` reloads, redraws and resets the grass when the data changes) and the removal through the
  ZDO's destroy. `WBTIRemoveTerrainEdit` sets the reset time to now (from another game: asked of the owner by RPC,
  once; a lost request changes nothing anywhere, and the command can be run again).
- **Old timers (1.0.2 PC clock text):** converted once by the owner, on its own clock. Until then other games show
  the countdown but don't remove the object or reset the terrain.

## Weather zones (`components/TwitchWeatherZone.cs`)

- `Initialize(weathers, interval, force, height, radius, followTarget, frostResist)` on the spawning client writes
  everything plus a `Configured` flag to the ZDO. `Awake()` on every copy reads it back and applies it to `EnvZone`
  and the capsule. A single weather is a one-entry list.
- **Cycle:** with more than one weather, `Update()` picks the current one from world time minus the stored start
  time, so every game agrees without per-switch sync.
- **Follow player:** the redeemer's player ZDOID is stored. Every client moves its own copy onto that player in
  `LateUpdate()`, and the owner also calls `zdo.SetPosition()` so other peers keep receiving the zone.
- **The newest zone wins**, whichever streamer it belongs to: every game keeps a list of its loaded zones and
  removes the older ones (`WBTI_WeatherZone_StartMs`, then the ZDOID on a tie). Zones far apart are only compared
  once one game has both loaded.
- `OnDestroy()` clears a forced environment and the frost protection on every game, except when another loaded
  zone holds the local player and sets the same thing (a newer zone replacing this one).
- **Zones from 1.0.2** never saved their weather and do nothing after loading (`EnvZone_WBTI.prefab`:
  `m_environment` empty, `m_force` 0), but they can take turns with a newer unforced zone as `EnvZone.s_triggered`.
  Any game that loads one removes it.
- An empty weather list uses "Clear" for that spawn only; the redeem isn't changed.

## Writes through the owner

No game takes ownership to write (see "Never take ownership to write" in `CLAUDE.md`).

- **Claims** (`helpers/ClaimRequestHelper.cs`): a claim, the numbered name (with the adoption of an unstamped claim)
  and a release are sent once to the server (global RPCs with the ZDOID), also by the owner itself. The server keeps
  one queue per creature and hands only the first request to the owner, which checks it against its own ZDO, writes
  the claim keys, the Creature flag and the Tameable's saved name in one step, and replies. A request the owner did
  not apply (it left, or said it isn't the owner) goes again to the next owner once the server sees one; after
  "applied" the server waits until its own copy shows the change (an owner that crashed first gets replaced), then
  hands out the next request. Nothing is resent by the sender, so an older request can't overwrite a newer one. A game
  goes by its own view of the claim (`HoldsClaim` reads `m_claim`); a request based on an outdated view is turned
  down by the owner. A request for a creature the server doesn't know yet waits up to 10 s (a game that spawned
  it sends its ZDO later than an RPC). A "claim:" rename skips vanilla's own rename: `Init` writes the name (plain,
  or numbered on a streamer's game).
- **Twitch Ward** (`TwitchSafeZoneControls`): the mode and radius are sent to the owner once (exact values), never
  resent. No game applies a change before the ZDO shows it, so a request lost to an owner that has just left changes
  nothing anywhere; the player tries again. Alt+use cycles on from the ZDO's mode.
- **Time stop freezes** (`TwitchFreezeData`, `TwitchPhysicsFreezeData`, `helpers/FreezeSyncHelper.cs`): every game
  freezes its own copy. The AI, `Aoe` hits and moving the object happen only on the owner's game, so the owner must
  freeze it itself: the zone prefab (`TimeStopZone_WBTI`) is a distant object, loaded further out than a game's own
  area, so every game that owns something inside a zone has that zone. No ownership changes hands. A creature's freeze record names its zone and
  that zone's end time; only the owner writes and removes it. On load a creature with a record is frozen at once in
  its saved pose, and its zone takes it over. Until then the record decides: unfrozen once the end time has passed, or
  once the owner removed the record after asking the server whether the zone still exists and covers the creature.
  A record left behind (no owner when it should have been removed) is removed by the owner before the AI acts
  (`BaseAI.UpdateAI` prefix). Records from before this (no zone) unfreeze.

## Not checked yet

- **Does the scaled player size show on other clients?** `PlayerScaleHelper` sets `localScale` on
  `Player.m_localPlayer` and writes nothing to a ZDO; whether remote players see the change was not
  investigated.
- Whether `speedMultiplier` (applied with `*=` on `m_speed` / `m_runSpeed`) can stack if
  `ApplyVariables` runs more than once on one instance.
- Whether Valheim's RPC layer accepts a 2 MB profile package (also listed in `SYNC_ISSUES.md`, issue 6).
- **All death credits need a multiplayer review** (`DeathCreditHelper`, `harmony/DeathCreditPatchesWBTI.cs`).
  They are most likely not all working in multiplayer: the causes are noted in static fields on the game where
  something happens (a hit, a boat expiring, a terrain reset, ...), and only count when that is the streamer's game.
  Known gaps (found 2026-12-04, left as they are until the review):
  - Boat broken by damage: `NoteShipHit` runs on the attacker's game and `NoteShipDestroyed` on the game that owns
    the boat, so a hit from a trap or creature owned by another player's game is missed.
  - Boat running out: every game notes it once less than 1 s is left, which misses when that game's world time runs
    more than about 0.75 s behind the owner's.
  - Terrain reset: `NoteTerrainReset` is called in `TwitchTerrainReset.Poll` on a game that resets a piece of the
    terrain (the owner of that piece), so it misses when that isn't the streamer's game.

## Test checklist (two clients)

The full list is in the plan's Verification section. For attack reach:

1. Spawn a size 0.5 and a size 2 monster. Both clients see the scaled monster, also a client without the redeem.
2. Stand next to the monster on client B, then move client A away so ownership moves to B. Check the monster
   still swings at its scaled reach: a size 0.5 monster should only swing when the target is close and should hit;
   a size 2 monster should swing from further out and hit.
3. Area attacks (e.g. a stomping monster) at size 0.5 / 2.
4. Ranged attackers: projectile spawn point is sensible at both sizes.
