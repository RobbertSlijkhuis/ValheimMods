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
| 1 | **Surprise chest:** loot rolled at spawn, opened through an RPC to the owner, loot handed out step by step by whoever owns it. | `TwitchSurpriseChest.cs`, `SurpriseChestHelper.cs`, `SurpriseChestForm.cs` | open |
| 2 | **Creatures:** settings saved as YAML on the ZDO; health/scaling/faction fixed at spawn; follow state through the game's own field; commandable setting. | `TwitchCreaturePersistentData.cs` (+805/-), `CreatureHelper.cs`, `DataYamlHelper.cs`, `SpawnerSettings.cs`, `CreatureEntryFields.cs` | open |
| 3 | **Claims (data):** own ZDO keys (`ClaimData`), streamer saved by Twitch ID, redeem creatures can't be released or renamed, claim effect on release. | `TwitchCreatureClaim.cs`, `ClaimData.cs`, `HudPatchesWBTI.cs`, `RemoveCreaturesCommand.cs` | open |
| 4 | **Damage objects and pieces:** damage and "Allow drops" saved on the object. | `TwitchPersistentDamage.cs`, `TwitchPiecePersistentData.cs`, `DamageHelper.cs`, `DamagePatchesWBTI.cs`, `CharacterDropPatchesWBTI.cs` | open |
| 5 | **Falling objects land on their first impact.** | `TwitchImpactSettings.cs` (new), `ImpactPatchesWBTI.cs` (new), `ImpactEffectExtension.cs`, `SpawnAbilityExtension.cs` | open |
| 6 | **Timers in world time;** a time stop pauses every timer inside it; traps don't fire in a time stop. | `TwitchPersistentDestruction.cs`, `TwitchTimeStopZone.cs` (`IsInsideAnyZone`), `TwitchTrapTimeStopHold.cs` (new), `TimeStopPatchesWBTI.cs` | open |
| 7 | **Weather:** the newest zone wins. | `TwitchWeatherZone.cs`, `WeatherHelper.cs` | open |
| 8 | **Migration of objects from 1.0.2** (old timers, old settings, redeem id by title). | spread over the persistent components; `TwitchBasePersistentData.SetRedeemId` | open |
| 9 | **Creature list:** missing creatures and animals added, sorted per biome; no `_sleeping` variants in the dropdown. | `ValheimCreatureType.cs`, `RedeemPrefabCatalog.cs` | open |
| 10 | **Not described in the commit message** - check what changed and why: `TwitchAuth.cs` (+50), `TwitchEventSubClient.cs` (+61), `TwitchCustomRewards.cs` (+100), `CustomRewardEvent.cs`, `TwitchRewardSync.cs`, `StatusEffectForm.cs`, `GuiFieldBuilder.cs`, `Step2RowLayout.cs`, `ExtraConfigHelper.cs`, `SpecialRedeemPatchesWBTI.cs` (+14), `MiscPatchesWBTI.cs` (-20: check whether `RemoveObjects_Prefix`, which `CLAUDE.md` still describes, was removed), `WizshBoneTwitchIntegration.cs`, the new TODO files and `CHANGELOG.md`. | | open |

## Commit `78d125fa` (2026-12-04): stop tracking the assemblies in the Unity project

| # | Change | Status |
|---|--------|--------|
| 11 | The DLLs in `WizshBoneTwitchIntegrationUnity/Assets/Assemblies` are no longer tracked (they stay on disk; builds copy them in). They remain in older commits. Accepted as is (2026-12-05). | ok |

## Commit `499387e2` (2026-12-05): write through the owner instead of taking ownership

| # | Change | Main files | Known points to check | Status |
|---|--------|------------|-----------------------|--------|
| 12 | **Claims through the server:** each request goes once to the server, which keeps one queue per creature and hands it to the owner, and again to the next owner if not applied. | `ClaimRequestHelper.cs` (new, 528 lines), `TwitchCreaturePersistentData.cs`, `TwitchCreatureClaim.cs`, `TwitchChatting.cs` (`TickClaimRequests`), `LoginPatchesWBTI.cs` | The queue exists because a routed RPC to a game that left is dropped and Valheim has no acknowledgement. The alternative is vanilla's send-once, which can lose a claim. 10 s wait for a ZDO the server doesn't know yet. `HoldsClaim` reads `m_claim`. Display requests are always sent. `Splatform` use in `LocalAuthor` not compile-checked. | open |
| 13 | **Ward:** mode and radius sent once to the owner; no game applies a change before the ZDO shows it. | `TwitchSafeZoneControls.cs` | A lost request is accepted (the player tries again). | open |
| 14 | **Terrain edits:** the marker carries the edit and is the single source of truth; every game applies and resets the parts it owns; `WBTIRemoveTerrainEdit` asks the owner once. | `TerrainEditHelper.cs` (+383/-), `TwitchTerrainReset.cs` | | open |
| 15 | **Freezes (creatures):** saved freeze record, zone question to the server, `ClearStaleRecord` before the AI acts; `Hold`/`Release` per zone. | `TwitchFreezeData.cs` (+338/-), `FreezeSyncHelper.cs` (new), `TwitchTimeStopZone.cs`, `TimeStopPatchesWBTI.cs`, `TwitchPersistentDestruction.cs` | | open |
| 16 | **Ownership request for freezes removed;** `TimeStopZone_WBTI` is a distant object so the owner always has the zone loaded. | `FreezeSyncHelper.cs`, `TwitchFreezeData.cs`, `TwitchPhysicsFreezeData.cs`, prefab + asset bundle | Unchecked: near loading area vs ownership area size; radius above 64 m. See `TIMESTOP_TODO.md`. | open |
| 17 | **`SetRedeemId`** no longer takes ownership; the owner writes the id. | `TwitchBasePersistentData.cs` | Each game looks up the redeem in its own list; two players with the same title but different ids write the owner's id. | open |
| 18 | **`CLAUDE.md`:** rule for lost requests (send once, or through the server queue) and for owner-only effects. | `CLAUDE.md` | | open |
| 19 | **Notes moved** to the project root; `TIMESTOP_TODO.md` added. | `MULTIPLAYER.md`, `SYNC_ISSUES.md`, `TIMESTOP_TODO.md` | | open |

## Already known to need a proper fix

- Hazards in a time stop (rod timer, stuck hazards, overlapping zones, `Unfreeze` starting every timer): see
  `TIMESTOP_TODO.md`.
