# Performance TODO

Outliers found during the 2026-07-13 performance pass (follow-up to the Spawn2/SafeZone cleanup:
`55f0c439`, `5e0ffec4`, `df2fe920`).

**Status (checked against the code 2026-12-11):** 1-4 fixed. 5-7 not fixed on purpose (reasons under each). The
design gap and the minor items need nothing (reasons below). Nothing measured; all fixes need checking in-game.

## 1. `harmony/HudPatchesWBTI.cs:69-132` — `UpdateHuds_Postfix`
**Fixed 2026-12-11 (not measured).** Worse than written below: vanilla `EnemyHud.LateUpdate` calls `UpdateHuds` every
frame with only a main-camera check (decompiled), so the 2 template lookups ran every frame even with no enemy near,
and the 9 per HUD ran for every entry in `m_huds`, hidden ones included.
Now: a postfix on `EnemyHud.Awake` adds the stars to the template once (`HudHelper.GenerateLevels`), with a
`components/TwitchHudLevelStars` component that every HUD copy inherits. Each copy looks its stars up once (on first
use, not in `Awake`: a HUD made while the player hid the HUD has an inactive parent, so its `Awake` hasn't run yet) and
only switches them when the level changes. Per HUD per frame only a `GetComponent` is left (`HudHelper.UpdateLevels`).
- Considered: a `Dictionary<Character, ...>` of the star references. Not chosen: needs pruning when HUDs go; the
  component goes with its HUD.
- Considered: references stored on the template's component and copied by `Instantiate`. Not chosen: relies on Unity
  remapping serialized references to the copy's children; one lookup per HUD is cheap and needs no such assumption.

Original note:
Runs every frame, unconditionally (patches `EnemyHud.UpdateHuds`, called every frame any enemy is
on screen) — the only item here that's always-on regardless of whether a redeem is active. Does 2
`Transform.Find` string lookups up front, then up to 9 more `Transform.Find` calls per visible
enemy hud, every frame. With several nearby enemies (common after any bulk creature-spawn redeem)
that's 50-200+ string-walked hierarchy searches/frame.
**Gotcha:** `EnemyHud.HudData` is a vanilla type we don't own — can't just add a cache field to it.
**Fix idea:** keep our own `Dictionary<Character, CachedHudLevels>` (or a small marker component
added to `hudLevel3.parent` the first time it's seen, storing the 9 `level_custom_N` refs) so the
`Transform.Find` chain only runs once per hud instance instead of every frame. If using a
dictionary, prune entries no longer present in `__instance.m_huds` each pass (or on
`Character`/hud destroy) so it doesn't leak; a marker component self-cleans via `Destroy` instead.

## 2. `components/TwitchShieldDomeEffect.cs:192,197` — `OnRenderImage`
**Fixed 2026-12-11 (not measured).** Also found: `UploadBuffer` made a new data array per color per frame, and the one
shared `ComputeBuffer` was released and made again on every pass when the color groups had different sizes. Now the
groups, the upload array and one buffer per color are kept as fields; a frame regroups into them without creating
objects, and a color's buffer is only made again when its group's size changes (like vanilla
`ShieldDomeImageEffect.PrepareComputeBuffer`).
- The fix idea below (rebuild the grouping only on `SetDome`/`RemoveDome`) was not used: a time stop zone that follows
  a boat or tame calls `SetDome` every frame (`TwitchTimeStopZone.LateUpdate`), so the grouping would be rebuilt every
  frame anyway, and a missed "changed" flag would draw stale groups.
- Considered: one shared buffer that only grows, with `_DomeCount` telling the shader how many to read. Not chosen:
  whether the compiled shader copes with a larger buffer can't be checked; vanilla always uses the exact size.

Original note:
`m_domes.Values.GroupBy(d => d.color).ToList()` + a per-group `.ToArray()`, every rendered frame
while any dome is up (Ward or active TimeStop zone). Per-frame LINQ allocation/GC pressure.
**Key insight:** a *breaking* dome's radius shrinks every frame (`AdvanceBreakingDomes`), but its
`color` key doesn't change during that animation — so the grouping itself only needs to change on
`SetDome`/`RemoveDome`/`BreakDome`-finished (i.e. when `m_domes`' keys or colors actually change),
not every single frame just because a radius is animating.
**Fix idea:** cache the `Dictionary<Color, List<DomeEntry>>` grouping and only rebuild it from
`SetDome`/`RemoveDome`/the entry-removal path inside `AdvanceBreakingDomes`; every other frame,
reuse the cached grouping and just re-`UploadBuffer` the (possibly radius-updated) per-dome data.

## 3. `harmony/TimeStopPatchesWBTI.cs:73-103` — 4 prefixes on `Ship`/`Floating`/`ZSyncTransform`
**Fixed 2026-12-05 (not measured):** the prefixes call `TwitchPhysicsFreezeData.BlocksPhysics`, which first checks
`TwitchTimeStopZone.AnyRunning` and only then searches the parents. Correct because an object is only frozen while a
zone on the active list holds it (checked in code: a zone joins the list in `ApplyConfig` before its first poll,
`HoldNewHazard` only goes through listed zones, and `OnDestroy` releases everything before leaving the list). Simpler
than the frozen-object count below, which is no longer needed. Correction to the text below: the search ran on every
tick **always**, not only while a zone existed (the prefixes had no zone check).

`GetComponentInParent<TwitchPhysicsFreezeData>()` on every `Ship`/`Floating`/`ZSyncTransform` in
the loaded world, every physics tick, whenever a TimeStop zone exists anywhere — not scoped to
what's actually inside one. `ZSyncTransform` sits on nearly every networked physics object (logs,
debris, carts, in-flight arrows). Contrast with the already-fixed `ShipPatchesWBTI` idle-tick
throttle, which is scoped to redeem-spawned ships via `TwitchShipIdlePhysicsData`.
**Fix idea:** have `TwitchPhysicsFreezeData` keep a static count of frozen objects — the same
self-registration pattern `TwitchSafeZone.s_activeSafeZones` already uses. Each prefix can then start
with a cheap `if (s_activeFreezeCount == 0) return true;` and only fall through to the per-object
`GetComponentInParent` walk on the rare ticks where a freeze is actually active anywhere.
Since 2026-12-05 the component stays on an object after it unfreezes (`IsFrozen` is the state, see
`TIMESTOP_TODO.md`), so the count must follow `IsFrozen` (`FreezeDamage`/`Unfreeze`), not
`Awake`/`OnDestroy`. The prefixes now call `TwitchPhysicsFreezeData.IsFrozenObject`.

## 4. `components/TwitchTimeStopZone.cs:211-332` — `RefreshPhysicsObjectFreezes`
**Fixed 2026-12-05 (not measured):** a poll now creates no new objects; before, it created four every 0.1 s per zone
(a `HashSet`, the `OverlapSphere` array and two `FindObjectsByType` arrays). `stillPresent` and the overlap buffer
(`OverlapSphereNonAlloc`, doubled when full) are reused fields; `Aoe`s and `Projectile`s come from
`helpers/LiveHazardHelper.cs`, filled from their `Awake` (`Aoe_Awake_Postfix`, new `Projectile_Awake_Postfix`) and
walked by index. Not vanilla's `Aoe.Instances`: it only holds enabled `Aoe`s, and a frozen `Aoe` is disabled. The
work per poll is about the same; only the garbage is gone.

One `Physics.OverlapSphere` + two full-world `FindObjectsByType` scans (all live `Projectile`s,
all live `Aoe`s), every `PhysicsPollInterval` (0.1s) per active zone. Already throttled, but still
the most expensive recurring scan in the codebase; scales with concurrent active TimeStop zones.
**Fix idea:** `Aoe` already has a Harmony `Awake` postfix right in this same file
(`TimeStopPatchesWBTI.Aoe_Awake_Postfix`) — piggyback a self-registering static list of live `Aoe`
instances there (register in `Awake`, deregister on destroy/disable) instead of calling
`FindObjectsByType<Aoe>` every poll. `Projectile` has no such patch yet; would need a new
`Awake`/`OnDestroy` patch to do the same. Since projectiles are typically short-lived, that half of
the scan is lower priority than the `Aoe` half if only tackling one.

## 5. `helpers/CreatureHelper.cs:401-438` — `GetNrOfTwitchInstances`/`GetNrOfSpecificTwitchInstances`
**Not fixed, on purpose (checked 2026-12-11; now `CreatureHelper.cs:624-661`).** Still as described, but it only runs
when a SpawnCreature redeem fires: about 1 + 2 x (creature entries) walks of `BaseAI.BaseAIInstances` per redeem, never
per frame. Considered: the static `TwitchCreatureClaim` list below. Not chosen: a new registry to keep right (claims
are also added to and taken off vanilla creatures) for a cost paid once per redeem.

Original note:
Same bug class as the already-fixed `SpawnSystem.GetNrOfInstances` scan, just missed because it's
on the direct `SpawnCreature` redeem path rather than `SpawnAbility`/`Spawn2`. Iterates the full
`BaseAI.BaseAIInstances` list + `GetComponent<TwitchCreatureClaim>()` per creature — called once
per creature type in `HandleSpawnCreatureRedeem`, and again per candidate in `ResolveSpawnList`'s
`FindAll` when `random` is set. O(types × live creatures) per redemption.
**Fix idea:** `TwitchCreatureClaim` is already the marker component added to every Twitch-spawned
creature (see `CreatureHelper.SpawnCreature`). Same self-registration pattern as `TwitchSafeZone`
again: have it self-register into a static `List<TwitchCreatureClaim>` in `Awake`/`OnDestroy`, then
`GetNrOfTwitchInstances`/`GetNrOfSpecificTwitchInstances` iterate that list directly instead of
`BaseAI.BaseAIInstances` — skips every vanilla (non-Twitch) creature in the world entirely.

## 6. `helpers/SpawnAbilityHelper.cs:143-153`
**Not fixed, on purpose (checked 2026-12-11; now line 145).** One `SpawnSystem.GetNrOfInstances` per configured spawn
prefab, once per redeem. Considered: passing a shared count dictionary into `Spawn2`. Not chosen: more coupling for a
handful of scans per redeem.

Original note:
Residual uncached `SpawnSystem.GetNrOfInstances` (full scene tag-scan) call, once per prefab in
`spawnAbility.m_spawnPrefab`, right next to the code that already fixed this exact pattern inside
`Spawn2` via the `instanceCounts` dictionary.
**Fix idea:** simplest fix — this precheck loop is small (bounded by number of configured spawn
prefabs, not `toSpawn`), so it's low priority on its own. If tackling it anyway: build the same
`Dictionary<GameObject,int>` here and either reuse it for the precheck cap math or pass it into
`Spawn2` so it doesn't build a second, separate one immediately after.

## 7. `components/TwitchChatting.cs:154-156` — `ScanAndAssignUsers`
**Not an issue (checked 2026-12-11; now `TwitchChatting.cs:291-293`).** The loop ends at the first eligible creature
(`return` or `break` at :297/:311), so the user list is built once per scan. It is built again only when
`ContainsCreatureAssignment` (ignores capitals) matches a user that `RemoveAll` (exact match) left in. Hoisting it
would change nothing measurable.

Original note:
`GetUsersInChatHistory()` + a `.Select().ToList()` LINQ chain re-run once per nearby unclaimed
creature collider instead of once before the loop. Throttled by `m_scanInterval`, so lower
severity, but wasteful with several tamed/claimable creatures near the player.
**Fix idea:** hoist `List<string> users = m_chat.GetUsersInChatHistory();` and the
`assignedUsers`/`users.RemoveAll(...)` computation above the `foreach (Collider obj in objects)`
loop — nothing inside the loop body changes chat history or `m_creatureAssignments`, so it only
needs to be computed once per scan tick, not once per candidate collider.

## Design gaps (not performance, flagged here for follow-up)

### Dedicated server support — `Player.m_localPlayer` assumption
**Out of date, nothing to do (checked 2026-12-11).** The code does check `IsServer`/`IsDedicated` now
(`ProfileSyncHelper`, `ClaimRequestHelper`, `TwitchBuiltSettings`). Redeems never run on a dedicated server: a Twitch
login only starts from the Login button (`GUI/ShellTopBar.cs` `Login`), which nobody can press on a headless server,
so redemptions only arrive on a player's game, which has a local player. Not checked: whether Jötunn's GUI exists on a
dedicated server at all (doesn't matter, nobody can click it).

Original note:
No code anywhere in this mod currently checks `ZNet.instance.IsServer()` /
`ZNet.instance.IsDedicated()`. Several redeem paths assume a local player exists on whichever
machine is running the effect, which breaks on a true headless dedicated server (no
`Player.m_localPlayer`):
- `helpers/SpawnAbilityHelper.cs:49` — `SpawnAbility()` uses `Player.m_localPlayer.transform.position`
  as the spawn origin (would NPE with no local player).
- `components/TwitchSafeZone.cs` — `HandlePlayer`/zone-entry logic is gated on
  `Player.m_localPlayer`.
- Likely others; not yet audited exhaustively.
**Open question:** does the Twitch bot/redemption listener (`TwitchAuth`/`TwitchCustomRewards`) ever
run *on* a headless dedicated server, or is "host" always a player-hosted session in practice? That
determines whether this needs fixing at all, and what "spawn origin" should mean without a local
player if it does.
**Detection:** `ZNet.instance.IsServer() && ZNet.instance.IsDedicated()` for "is dedicated server";
`ZNet.instance.IsServer() && !ZNet.instance.IsDedicated()` for "is player-hosted". `IsDedicated()`
is hardcoded `false` in the regular client build (confirmed via decompile) — only meaningful when
this mod is actually loaded inside the dedicated server process.

## Minor / low severity (not worth prioritizing on their own)
**Checked 2026-12-11, nothing to do.** The FlashBang debug `GetComponentsInChildren<Component>` is gone (what's left
at `FlashBangHelper.cs:394` is the real code, 6 calls per flashbang). The `RecolorHelper` lookups run once per creature
in `Start` and on a claim change, never per frame. `DetonateHelper` (now :153) is unchanged and capped by `MaxTargets`.

Original notes:
- `helpers/FlashBangHelper.cs` `SpawnGroundExplosions` — debug-log `GetComponentsInChildren<Component>` call, bounded to 6 iterations, only fires once (`i == 0`).
- `helpers/RecolorHelper.cs` — per-spawn `transform.Find` chains, once per creature spawn (scales with bulk spawns, not per-frame).
- `helpers/DetonateHelper.cs:137` — per-target `GetComponentsInChildren<Aoe>`, bounded to `MaxTargets = 100`, coroutine-spread via `DelayBetweenDetonations`.

---

## Already fixed this session (2026-07-13), for reference
- `FlashBangHelper`/`DetonateHelper`: added `ResetQueue()`, wired into `GameAwake_Postfix`, fixing
  a stuck-forever queue if the coroutine's host GameObject was destroyed mid-effect (world
  reload/relog/logout) without ever reaching its `finally` block.
- `FlashBangHelper.AttachFlashBang`: added `flash == null` guards after each `yield` so an external
  `ClearUI()` call mid-effect (e.g. from `OnSpawned`) exits cleanly instead of throwing an uncaught
  `MissingReferenceException` that silently dropped the rest of `s_queue`.
- `harmony/FlashbangPatchesWBTI.cs`: removed the `OnDeath` cleanup by design — dying mid-flashbang
  now leaves the overlay up (intentional: adds suspense, player doesn't immediately know they
  died). Cleanup on `OnSpawned` (respawn) is kept and remains safe due to the guards above.
