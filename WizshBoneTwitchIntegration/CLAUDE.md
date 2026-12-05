# WizshBoneTwitchIntegration

BepInEx plugin for Valheim that integrates Twitch channel point redemptions and chat into the game. Built on the Jötunn modding framework (.NET 4.8).

## Project scope

All work is within `WizshBoneTwitchIntegration/` (the C# plugin). The sibling `Glimuleikar/` project is off-limits unless explicitly asked — ask for permission before reading it.

## Key files and structure

- `GUI/` — the in-game UI (opened with F3 by default).
- `TwitchApi/` — everything that talks to Twitch: Helix, EventSub, OAuth login, session.

## How redemptions work

1. `TwitchCustomRewards.cs` receives a channel point redemption event from Twitch's EventSub (`TwitchApi/TwitchEventSubClient.cs`).
2. It looks up the redeem type and delegates to a helper in `helpers/`.
3. Helpers apply the in-game effect (spawn creature, modify terrain, deal damage, etc.).
4. Adding a new redeem type requires both a handler in C# **and** a corresponding entry in the YAML schema (`resources/`).

## Where logic belongs

- `harmony/` classes should contain **only** Harmony patch methods (the `[HarmonyPrefix]`/`[HarmonyPostfix]`/`[HarmonyPatch]` methods themselves). No state, no standalone effect logic.
- State and logic that a patch depends on (e.g. "is the player currently frozen") belongs in the corresponding `helpers/` class, or in the `components/` class it is about (e.g. `TwitchTrapTimeStopHold.TryHold`), exposed via a small public property/method the patch reads or calls.
- Most game-effect logic belongs in `helpers/`; use a `components/` `MonoBehaviour` when the logic needs to live on a GameObject (e.g. Unity lifecycle callbacks, per-instance state on a spawned prefab).

## Multiplayer

Valheim is client-server. Every redeem effect must work correctly for players who are **not** the one who triggered it, not just the local/owning client — always think through the non-owner case, even though it can only be verified manually in-game.

- **Spawn a redeem's world object with `ZNetViewHelper.Instantiate(prefab, position, rotation)` (`helpers/ZNetViewHelper.cs`), not `UnityEngine.Object.Instantiate` directly, whenever the prefab has a `ZNetView`.** It wraps the instantiate call and tags the result via `TwitchBasePersistentData.MarkRedeemSpawn()` (`IsRedeemSpawn`, stored in the same `PersistentComponentFlags` bitmask other persistent components use via `SetFlag`). Remove commands (`commands/Remove*Command.cs`) rely on this tag to identify Twitch-spawned objects, because other components are often attached conditionally based on redeem config (e.g. a `duration <= 0`/indefinite setting or a missing `damage` block can mean no other persistent component ever gets added) — `IsRedeemSpawn` is the one marker that's always set regardless.
- **A spawned object with its own `ZNetView` that gets reparented under a longer-lived object (e.g. `transform.SetParent(...)`, or `Instantiate(prefab, parentTransform)`) must get its own explicit `ZNetViewHelper.Destroy()` call — never rely on the parent's eventual destruction to clean it up.** Vanilla `ZNetView.OnDestroy()` never unregisters itself from `ZNetScene`'s internal tracking dictionary (`m_instances`) — only `ZNetScene.Destroy()` (what `ZNetView.Destroy()`/`ZNetViewHelper.Destroy()` ultimately call) does that. A plain Unity destroy-cascade from a parent being destroyed skips that unregistration, leaving a dangling entry that NREs `ZNetScene.RemoveObjects()` on every tick forever afterward (`UnityEngine.Component.get_gameObject()` on an already-destroyed `ZNetView` still in `m_instances`) — this is exactly what happened with `TwitchPhysicsFreezeData.FreezeDamage()`'s reparented `fx_blobLava_explosion` effect before it got its own `ZNetViewHelper.Destroy(fx, delay)` call. `harmony/MiscPatchesWBTI.cs`'s `RemoveObjects_Prefix` is a throttled defensive/diagnostic patch that sanitizes and logs any such stale entry it finds, as a safety net — it is not a substitute for giving every reparented `ZNetView` object its own destroy call.
- **Networked config on spawned objects is usually replicated via ZDO fields.** Write it once into ZDO fields (hashed keys, e.g. `"WBTI_X_Y".GetStableHashCode()`) from an `Initialize()` method — called only on the client that spawned/triggered the object — and read it back in `Awake()`, which every replicated instance (other clients, and after a scene reload) runs identically to configure itself. This is the default pattern for new networked `components/` classes; custom RPCs are allowed where they fit better (e.g. one-shot events or changes made after spawn). See `TwitchTimeStopZone`, `TwitchFreezeData`, `TwitchWindmillPersistentData`.
- **Guard ongoing ZDO writes with `m_netView.IsOwner()`.** One-time config in `Initialize()` is safe to write unconditionally (the initializing client is always the owner at that point). Anything written on an ongoing basis after that (timers, position, changing state) must check `IsOwner()` first — a non-owner's write is not ignored: the game sends every ZDO it changed, owned or not (`ZDO.IncreaseDataRevision` → `ZDOMan.ClientChanged`, `ZDOMan.CreateSyncList`), and the server keeps whichever copy has the higher `DataRevision` (`ZDOMan.RPC_ZDOData`), so it can overwrite the owner's newer data, or be thrown away. Cache `IsOwner()` early if a teardown path (e.g. `OnDestroy` after `WearNTear.Destroy()`) might run after the ZDO is already gone — see `TwitchPersistentDestruction.m_isOwner`.
- **Never take ownership to write.** Send the change to the owner by RPC and let the owner check it against its own ZDO and write it (vanilla `Tameable.RPC_SetName`, `TerrainComp.RPC_ApplyOperation`; ours `WBTI_Creature_SetFollow`, `WBTI_SurpriseChest_RequestOpen`). Reason: `ClaimOwnership()` only changes this game's own copy. The old owner keeps writing (a moving creature's position, for example) until it hears about the change, and the server keeps whichever copy has the higher `DataRevision` (`ZDOMan.RPC_ZDOData`), so the write right after the claim can be thrown away. With equal revisions the two games can even stay out of sync. A routed RPC is dropped when the target game has left. The sender never resends: a resent older request can land after a newer one and overwrite it. How a lost request is handled depends on whether any game shows the change before the ZDO has it:
  - **No game shows it before the ZDO does** (every game applies it from the ZDO, the sender included): send it once and accept the loss. Nothing changes anywhere, so nobody is out of sync; the player sees it didn't work and tries again (e.g. `TwitchSafeZoneControls`, vanilla `Tameable.SetName`).
  - **The sender shows it at once** (e.g. a claim: `TwitchCreatureClaim.Init` sets the claim up locally before the request goes out): a lost request would leave the sender showing something the ZDO never gets. Send it once to the server instead, which hands it to the owner and, if the owner didn't apply it, again to the next owner, one request at a time per object (`helpers/ClaimRequestHelper.cs`).

  Exceptions:
  - `ZNetViewHelper.Destroy`: a destroy goes through `ZDOMan.DestroyZDO`'s own list, not the revision comparison.
- **Some things only happen on the owner's game:** `Aoe` timed and one-shot hits (`Aoe.CustomFixedUpdate`), the AI (`BaseAI.UpdateAI`), and moving a synced object (`ZSyncTransform.OwnerSync`; every other game follows the ZDO position). An effect that has to stop those must be applied on the owner's game itself, not by moving ownership to the game that applied it. A game loads an object by its position only, so an effect object whose area reaches past its own position (e.g. the time stop zone, `TimeStopZone_WBTI`) is a distant object (`ZNetView.m_distant`), loaded further out, so every game that owns something inside it has it loaded (`TwitchFreezeData`, `TwitchPhysicsFreezeData`).
- **A ZDO's position is set once at creation and never auto-updates.** Moving a networked object's Unity `transform` does not move its ZDO. Valheim uses the ZDO's registered position to decide which sector it belongs to, and therefore which peers even receive it at all — so anything that visually follows a moving target (e.g. `TwitchTimeStopZone` following a boat/tame) must have its **owner** call `zdo.SetPosition(transform.position)` on an ongoing basis, mirroring vanilla's `ZSyncTransform.OwnerSync()`. Skipping this makes the effect look perfect to the owner while silently never syncing to other clients.
- **Distinguish per-client-local effects from per-instance networked effects.** Some effects only ever affect the local viewer and need no ZDO sync at all (e.g. `ShieldDomeHelper`'s dome renders per-camera; `TimeStopHelper.FreezePlayer` only touches `Player.m_localPlayer`). Others are applied independently by every client's own copy of a synced object (e.g. `TwitchFreezeData`/`TwitchPhysicsFreezeData` disable local Unity components on each client's own instance of that networked GameObject, each driven by that client's own script reading the same replicated ZDO config — no RPC broadcast needed). Decide which category a new effect falls into before implementing it.
- **When Valheim's exact API/networking behavior is unclear, verify it in the real game code** rather than guessing — see `Environment.props` for the Valheim install path; `valheim_Data/Managed/assembly_valheim.dll` is the main game assembly and can be decompiled (e.g. with `ilspycmd`) to confirm method/field behavior before relying on it.

## Debugging

Use `Jotunn.Logger` (or BepInEx `Logger`) for debug output — prefer `LogWarning` so messages stand out in the BepInEx console/log without being noise-level info. Do not use `Debug.Log` directly.

```csharp
Jotunn.Logger.LogWarning($"[WBTI] SomeThing: {value}");
```

## Build and deploy

- Build in Visual Studio (solution: `WizshBoneTwitchIntegration.sln`).
- Set Valheim path in `Environment.props` before first build.
- `publish.ps1` copies the built DLL to the BepInEx plugins folder or packages for ThunderStore.
- No build step needed from Claude — the user builds and tests in-game.

## Live redeem profiles (on disk, outside the repo)

Redeem profiles created/edited in-game via the Redeems tab are **not** stored in this repo. `WizshBoneTwitchIntegration.customConfigPath` (`WizshBoneTwitchIntegration.cs`) is a hardcoded relative path (`"BepInEx/config/WizshBoneTwitchIntegration"`), resolved against `Environment.CurrentDirectory` at runtime — for a Steam-launched game that's the actual Valheim install directory (see `Environment.props` for the path), **not** whichever Thunderstore Mod Manager/r2modman profile folder is "active". This is intentional (confirmed with the user) — it means redeem config is independent of which mod-manager profile launched the game, rather than being duplicated per mod-manager profile.

Each saved redeem profile lives at:
```
<Valheim install>/BepInEx/config/WizshBoneTwitchIntegration/profiles/<profile name>/profile.yaml
```
This one file holds redeems, creatureGroups, and settings (`ModData`/`ProfileSettingsData`) — it was `redeems.yaml` before settings moved into it; `ProfileManager.GetRedeemPath()` auto-migrates any profile still on the old filename the first time its path is resolved, so this is transparent to every caller. There is no migration from the old pre-profiles top-level `redeems.yaml` (from before the `profiles/` folder existed) — too much has changed since; a fresh "default" profile is always seeded from the embedded `resources/profile_normal.yaml`.

When asked to inspect or edit a specific real redeem profile (as opposed to `resources/profile_normal.yaml`, the repo's embedded default-profile seed), look here rather than under the Thunderstore Mod Manager `DataFolder`.

## Testing

No automated tests. All testing is manual/in-game. Console commands in `commands/` are the primary debug tool.

## Code review

Every finding must be checked against the real source before it is reported, never reasoned from how a method looks or is named. A finding that was not verified is not reported as a bug.

- Read the code the finding is about, including the callers and the data it depends on.
- For Valheim behavior, decompile `valheim_Data/Managed/assembly_valheim.dll` and read the actual method (see "Multiplayer" above). Prefab contents (colliders, layers, children) are in the Unity project's `Assets/**/*.prefab` files and can be read directly.
- Say what was checked and what it showed. If something could not be verified, say so plainly and mark it as unverified; do not present a guess as a defect.
- Drop a finding if the code shows it cannot happen.
- Drop a finding if the behavior is intentional or was decided earlier (e.g. documented in a code comment or agreed with the user), and do not list dropped findings in the report. Real but minor findings (cosmetic, UX, a missing toast) are still reported.
- Do not report a style point that matches the surrounding code unless it breaks a rule written in a CLAUDE.md.

## What NOT to do

- Do not build or run the project.
- Do not read or modify sibling projects (`Glimuleikar/`, `JotunnModStub/`) without explicit permission.
- Do not add `Debug.Log` calls — use `Jotunn.Logger.LogWarning` instead.
