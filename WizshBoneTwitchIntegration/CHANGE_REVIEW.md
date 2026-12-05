# Review of the changes from 2026-12-03 to 2026-12-05

Purpose: go over every change of these three days and check that it is fixed properly, not patched on because it was
quick or easy. For each item: is the design right, is it correct by construction (multiplayer included), does it
duplicate something the code already solves elsewhere, and what does it cost (performance, complexity)?

Status per item: **open** (not reviewed), **ok** (reviewed, proper), **redo** (reviewed, needs a proper fix).
Nothing below has been built or tested in-game.

## Commit `a10606d0` (2026-12-04): objects from a redeem carry their own settings

Items 1-9 come from the commit message; item 10 lists files the message doesn't cover.

| # | Change | Main files | Status |
|---|--------|------------|--------|
| 1 | **Surprise chest:** loot rolled at spawn, opened through an RPC to the owner, loot handed out step by step by whoever owns it. | `TwitchSurpriseChest.cs`, `SurpriseChestHelper.cs`, `SurpriseChestForm.cs` | ok (2026-12-05): a closed chest with unreadable settings stays on purpose (comment added); spawn/loot/despawn effects confirmed visible to all players in-game. |
| 2 | **Creatures:** settings saved as YAML on the ZDO; health/scaling/faction fixed at spawn; follow state through the game's own field; commandable setting. | `TwitchCreaturePersistentData.cs` (+805/-), `CreatureHelper.cs`, `DataYamlHelper.cs`, `SpawnerSettings.cs`, `CreatureEntryFields.cs` | fixed, to test (2026-12-05): chest loot follows the opener; world size settings kept. See the tests below. |
| 3 | **Claims (data):** own ZDO keys (`ClaimData`), streamer saved by Twitch ID, redeem creatures can't be released or renamed, claim effect on release. | `TwitchCreatureClaim.cs`, `ClaimData.cs`, `HudPatchesWBTI.cs`, `RemoveCreaturesCommand.cs` | fixed, to test (2026-12-05): the claim and release effects are played only by the game that makes the change. See the tests below. |
| 4 | **Damage objects and pieces:** damage and "Allow drops" saved on the object. | `TwitchPersistentDamage.cs`, `TwitchPiecePersistentData.cs`, `DamageHelper.cs`, `DamagePatchesWBTI.cs`, `CharacterDropPatchesWBTI.cs` | fixed, to test (2026-12-05): `PropagateToFire` only tags a fire this game owns. See the tests below. |
| 5 | **Falling objects land on their first impact.** | `TwitchImpactSettings.cs` (new), `ImpactPatchesWBTI.cs` (new), `ImpactEffectExtension.cs`, `SpawnAbilityExtension.cs` | fixed, to test (2026-12-05): a landed object gets its prefab's "damage players" back. Landing on any solid hit (not only on layers in the impact's trigger mask) is on purpose: terrain may not be in that mask. |
| 6 | **Timers in world time;** a time stop pauses every timer inside it; traps don't fire in a time stop. | `TwitchPersistentDestruction.cs`, `TwitchTimeStopZone.cs` (`IsInsideAnyZone`), `TwitchTrapTimeStopHold.cs` (new), `TimeStopPatchesWBTI.cs` | ok (2026-12-05). Accepted: sleeping skips world time, so redeem timers lose that time, like vanilla's own world-time processes. Hazards in a time stop: see `TIMESTOP_TODO.md`. |
| 7 | **Weather:** the newest zone wins. | `TwitchWeatherZone.cs`, `WeatherHelper.cs` | ok (2026-12-05) |
| 8 | **Migration of objects from 1.0.2** (old timers, old settings, redeem id by title). | spread over the persistent components; `TwitchBasePersistentData.SetRedeemId` | fixed, to test (2026-12-05): a game that isn't the owner takes the id the owner saved (`WriteRedeemIdWhenOwner`). Terrain reset migration: see item 14. |
| 9 | **Creature list:** missing creatures and animals added, sorted per biome; no `_sleeping` variants in the dropdown. | `ValheimCreatureType.cs`, `RedeemPrefabCatalog.cs` | ok (2026-12-05) |
| 10 | **Not described in the commit message** - check what changed and why: `TwitchAuth.cs` (+50), `TwitchEventSubClient.cs` (+61), `TwitchCustomRewards.cs` (+100), `CustomRewardEvent.cs`, `TwitchRewardSync.cs`, `StatusEffectForm.cs`, `GuiFieldBuilder.cs`, `Step2RowLayout.cs`, `ExtraConfigHelper.cs`, `SpecialRedeemPatchesWBTI.cs` (+14), `MiscPatchesWBTI.cs` (-20: check whether `RemoveObjects_Prefix`, which `CLAUDE.md` still describes, was removed), `WizshBoneTwitchIntegration.cs`, the new TODO files and `CHANGELOG.md`. | | ok (2026-12-05): no findings; `RemoveObjects_Prefix` is still there. |

## Commit `78d125fa` (2026-12-04): stop tracking the assemblies in the Unity project

| # | Change | Status |
|---|--------|--------|
| 11 | The DLLs in `WizshBoneTwitchIntegrationUnity/Assets/Assemblies` are no longer tracked (they stay on disk; builds copy them in). They remain in older commits. Accepted as is (2026-12-05). | ok |

## Commit `499387e2` (2026-12-05): write through the owner instead of taking ownership

| # | Change | Main files | Known points to check | Status |
|---|--------|------------|-----------------------|--------|
| 12 | **Claims through the server:** each request goes once to the server, which keeps one queue per creature and hands it to the owner, and again to the next owner if not applied. | `ClaimRequestHelper.cs` (new, 528 lines), `TwitchCreaturePersistentData.cs`, `TwitchCreatureClaim.cs`, `TwitchChatting.cs` (`TickClaimRequests`), `LoginPatchesWBTI.cs` | The queue exists because a routed RPC to a game that left is dropped and Valheim has no acknowledgement. The alternative is vanilla's send-once, which can lose a claim. 10 s wait for a ZDO the server doesn't know yet. `HoldsClaim` reads `m_claim`. Display requests are always sent. `Splatform` use in `LocalAuthor` not compile-checked. | fixed, to test (2026-12-05): a request also counts as done once the server's copy has the owner's `DataRevision` from the write on, so a vanilla rename in between can't block the creature's queue. `Splatform` is referenced through JotunnLib. |
| 13 | **Ward:** mode and radius sent once to the owner; no game applies a change before the ZDO shows it. | `TwitchSafeZoneControls.cs` | A lost request is accepted (the player tries again). | ok (2026-12-05) |
| 14 | **Terrain edits:** the marker carries the edit and is the single source of truth; every game applies and resets the parts it owns; `WBTIRemoveTerrainEdit` asks the owner once. | `TerrainEditHelper.cs` (+383/-), `TwitchTerrainReset.cs` | | fixed, to test (2026-12-05): a timed edit from 1.0.2 is only reset after its owner has converted the time; other games wait (`TwitchTerrainReset.Poll`). |
| 15 | **Freezes (creatures):** saved freeze record, zone question to the server, `ClearStaleRecord` before the AI acts; `Hold`/`Release` per zone. | `TwitchFreezeData.cs` (+338/-), `FreezeSyncHelper.cs` (new), `TwitchTimeStopZone.cs`, `TimeStopPatchesWBTI.cs`, `TwitchPersistentDestruction.cs` | | ok (2026-12-05). Two one-frame cases accepted, noted in `TIMESTOP_TODO.md` section 7. |
| 16 | **Ownership request for freezes removed;** `TimeStopZone_WBTI` is a distant object so the owner always has the zone loaded. | `FreezeSyncHelper.cs`, `TwitchFreezeData.cs`, `TwitchPhysicsFreezeData.cs`, prefab + asset bundle | Unchecked: near loading area vs ownership area size; radius above 64 m. See `TIMESTOP_TODO.md`. | fixed, to test (2026-12-05): the ownership area always lies inside the near loading area. A large zone wasn't always loaded by a creature's owner (safe up to ~150 m with the lowest setting); the radius is now 1-50 m in the editor and when the zone is applied (also saved zones, and `Covers`). Limits now live on the data class that holds the value, the same for time stop (`TimeStopData`), windmill speed (`SpawnAbilityData`) and item quality (`ItemData`); the ward has none, so its limit is in `TwitchSafeZoneControls`, now 3-100 m. Each field shows its range. |
| 17 | **`SetRedeemId`** no longer takes ownership; the owner writes the id. | `TwitchBasePersistentData.cs` | Each game looks up the redeem in its own list; two players with the same title but different ids write the owner's id. | ok (2026-12-05): covered by the item 8 fix (every game takes the owner's id). |
| 18 | **`CLAUDE.md`:** rule for lost requests (send once, or through the server queue) and for owner-only effects. | `CLAUDE.md` | | ok (2026-12-05): vanilla example corrected to `Tameable.SetText`; the distant-object rule now names the radius limit. |
| 19 | **Notes moved** to the project root; `TIMESTOP_TODO.md` added. | `MULTIPLAYER.md`, `SYNC_ISSUES.md`, `TIMESTOP_TODO.md` | | ok (2026-12-05): references fine. |

## Tests to run in-game

Collected during the review so everything can be tested in one go. Remove a line once it has passed.

| Item | Test | Setup |
|------|------|-------|
| 2 | Player B (not the streamer) opens a chest with Interact on: its commandable and "Always follow owner" creatures follow B. | Multiplayer |
| 2 | A chest with Interact off: its commandable and "Always follow owner" creatures follow the streamer. | Multiplayer |
| 2 | A redeem creature at Size 1 is as big as a wild one of the same kind. | World with the Enemy speed/size setting changed |
| 2 | That creature's ragdoll is as big as its body. | Same world |
| 2 | That creature's attacks hit at normal range. | Same world |
| 3 | A viewer with their own color claims a creature (`!claim`, and `claim:` by another player): every player sees the claim effect once. | Multiplayer, 3 players if possible |
| 3 | That claim is released (`!unclaim`, `unclaim:`, and expiry): every player sees the effect once. | Same |
| 3 | Same two checks with a Rocky (small effect). | Same |
| 4 | A fire-damage shower object (projectile) lights a fire: the fire and the lingering ground fire still deal the redeem's damage and credit the redeemer, also when another player owns the area. | Multiplayer |
| 5 | A shower object (e.g. a log) hurts a player while falling; once it lies on the ground it doesn't hurt players unless its prefab normally does. | Single player is enough |
| 12 | On a host (the streamer hosts, player B joins): a viewer claims a tamed creature that player B owns (B stands next to it); right after, B renames it with the vanilla rename. Then `!unclaim` and a new claim on the same creature still go through. | Multiplayer, host |
| 12 | A claim, rename and release on a creature whose owner walks away or logs out in between: the claim ends up the same on every game. | Multiplayer, dedicated server if possible |
| 14 | A terrain edit (raise and dig, Circle and Rectangle) where player B owns part of the terrain: every part changes, and every part is reset when the timer runs out. `WBTIRemoveTerrainEdit` from B undoes it too. | Multiplayer |
| 14 | A timed terrain edit from 1.0.2 that is still running: it resets once, at the end of its time, on every game. | Multiplayer, a 1.0.2 save |
| 16 | The time stop radius field only accepts 1 to 50; a profile with a larger radius gives a 50 m zone (dome and freeze area). | Single player is enough |
| 16 | The windmill speed (0-10), item quality (1-10) and ward radius (3-100) fields show their range and don't accept values outside it. A ward saved with a radius above 100 shows a 100 m dome and area after loading, and its radius text box opens with 100. | Single player is enough |
| 16 | Player B stands at the edge of a 50 m time stop zone, the streamer at the center: creatures near B (owned by B) are frozen on both games and don't move or attack. | Multiplayer, lowest simulation distance if possible |
| 8 | A world with redeem objects from 1.0.2 (creatures, chests, traps, pieces), loaded by two players, the second one not the owner: the objects keep their settings and no errors appear in either log. | Multiplayer, a 1.0.2 save |

## Already known to need a proper fix

- Hazards in a time stop (rod timer, stuck hazards, overlapping zones, `Unfreeze` starting every timer): see
  `TIMESTOP_TODO.md`.
