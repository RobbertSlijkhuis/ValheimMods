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
| 16 | **Ownership request for freezes removed;** `TimeStopZone_WBTI` is a distant object so the owner always has the zone loaded. | `FreezeSyncHelper.cs`, `TwitchFreezeData.cs`, `TwitchPhysicsFreezeData.cs`, prefab + asset bundle | Unchecked: near loading area vs ownership area size; radius above 64 m. See `TIMESTOP_TODO.md`. | fixed, to test (2026-12-05; the time stop part tested in-game 2026-12-06): the ownership area always lies inside the near loading area. A large zone wasn't always loaded by a creature's owner (safe up to ~150 m with the lowest setting); the radius is now 1-50 m in the editor and when the zone is applied (also saved zones, and `Covers`). Limits now live on the data class that holds the value, the same for time stop (`TimeStopData`), windmill speed (`SpawnAbilityData`) and item quality (`ItemData`); the ward has none, so its limit is in `TwitchSafeZoneControls`, now 1-100 m. Each field shows its range. |
| 17 | **`SetRedeemId`** no longer takes ownership; the owner writes the id. | `TwitchBasePersistentData.cs` | Each game looks up the redeem in its own list; two players with the same title but different ids write the owner's id. | ok (2026-12-05): covered by the item 8 fix (every game takes the owner's id). |
| 18 | **`CLAUDE.md`:** rule for lost requests (send once, or through the server queue) and for owner-only effects. | `CLAUDE.md` | | ok (2026-12-05): vanilla example corrected to `Tameable.SetText`; the distant-object rule now names the radius limit. |
| 19 | **Notes moved** to the project root; `TIMESTOP_TODO.md` added. | `MULTIPLAYER.md`, `SYNC_ISSUES.md`, `TIMESTOP_TODO.md` | | ok (2026-12-05): references fine. |

## Tests to run in-game

Collected during the review so everything can be tested in one go. Remove a line once it has passed.

| Item | Test | Setup |
|------|------|-------|
| 4 | A fire-damage shower object (projectile) lights a fire: the fire and the lingering ground fire still deal the redeem's damage and credit the redeemer, also when another player owns the area. **Failed (2026-12-06):** once the fire starts it deals about 4 damage to a player who doesn't own the area, and about 45 to the owner. Not investigated yet. | Multiplayer |
| 8 | A world with redeem objects from 1.0.2 (creatures, chests, traps, pieces), loaded by two players, the second one not the owner: the objects keep their settings and no errors appear in either log. | Multiplayer, a 1.0.2 save |
| 8 | Same world, with a different color for the redeemer in each player's viewers file: once the owner has converted a creature or claim, both players see the owner's colors without reloading (see `VIEWER_COLOR_TODO.md`, item 6). | Same |
| 8 | Commandable migration (2026-12-09): a 1.0.2 profile with a friendly wolf redeem (`commandable: false`) and a friendly wolf from it in the world. Existing wolf near the spawn point: commandable. A newly redeemed wolf: commandable. After the first spawn, `profile.yaml` has `version: 3` and `commandable: true`. Also run `WBTITestProfiles` in a world (no 1.0.2 save needed). | A 1.0.2 save and profile |
