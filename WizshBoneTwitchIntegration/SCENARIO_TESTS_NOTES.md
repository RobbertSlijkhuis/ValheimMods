# Scenario test commands - notes (on hold)

Written 2026-12-05. Was task 2 of `NEXT_TASKS.md` (removed). Put on hold by the user: a lot of work for something
that may not be used much. Nothing is built. Line numbers are from 2026-12-05.

## Goal
Fewer manual tests. Claude writes a scenario command together with new code; the user builds and types one command;
each game writes a result file; Claude reads the files. A script can't judge how something looks or sounds; the user
still checks that. Afterwards the Testing section of `CLAUDE.md` gets updated.

## Decided with the user
- **Test profile:** each scenario builds a temporary `__wbti_s_*` profile in code with the redeems and
  `ProfileSettingsData` it needs. The runner switches to it, runs, switches back and deletes it (like
  `TestRedeemsCommand`). Leftover `__wbti_s_*` profiles are cleaned up at the start of every run (and on world load):
  a coroutine stopped by a logout or world change never reaches its `finally` (see `DetonateHelper.cs:26-31`).
- **Setup:** a dedicated server and two clients, each from its own Valheim install. A client can't join a client that
  hosts (user checked), so dedicated only. Only the clients write result files; the server has no player.
- **Start:** `WBTIScenario <name> [delay]` on client A. A sends an "arm" routed RPC to everybody (run id, scenario,
  delay); every other client with WBTI starts its observer and answers A (player name, mod version, or "unknown
  scenario" / "busy"). A waits the delay (default **10 s**), writes which connected players answered (a missing answer
  is a FAIL line, so a lost RPC is always visible), then fires. If A's run is refused or breaks off it sends an "abort"
  RPC; an observer that never hears it times out and still writes a result. No manual `observe` command.
- **Live guard:** refuse to start while the game is receiving Twitch redeems; `--force` overrides. (While the test
  profile is active a real redeem isn't found and is left unresolved.)
- **Damage:** redeems keep normal damage; the user turns on god mode on both clients.
- **Result file:** `<ConfigPathHelper.GetEffectiveRoot()>/selftest/<player>-<scenario>.log`, overwritten each run,
  time and run id in the header. Lines are written as they happen (a crash still leaves a partial file). PASS/FAIL is
  also logged to the BepInEx log.
- **First scenarios:** `TimeStopDetonate` and `TimeStopSmite`, the open multiplayer tests in `TIMESTOP_TODO.md`
  ("Current state", issue 6).

## Framework sketch (not worked out in detail)
- `WBTIScenario list | <name> [delay] [--force]`, registered with the other test commands (`WizshBoneTwitchIntegration.cs`).
- A scenario is one class: name, description, test profile (redeems + settings), a fire coroutine and an observe
  coroutine.
- Runner: one scenario at a time; profile setup/restore; arm/answer/abort RPCs (register like
  `FreezeSyncHelper.RegisterRpc`, called from the GameStart postfix in `harmony/LoginPatchesWBTI.cs`).
- Report (replaces or extends `commands/SelfTestReport.cs`, which only logs and has `Check(bool, string)`):
  `Step(text)`, `Check(name, expected, actual)`, `WaitUntil(condition, timeout, description)` (a timeout is a FAIL).
- Fire through `TestRedeemEventHelper.Create` → `TwitchCustomRewards.HandleRedeem` directly, not
  `UseRedeemCommand.FireRedeem` (matches by title, returns nothing, applies `FakeRedeemerCommand`). Afterwards check
  the event: with `autoResolveRedeems` on, `Status == Fulfilled`; `Canceled`, a `RejectReason` or `IsUnknown` is a FAIL.
- Live guard: no public property yet; the check would be `m_eventSub.IsRunning && IsLoggedIn`
  (`TwitchCustomRewards.cs:245`).

## Verified in the code
- `TestRedeemEventHelper.Create(redeem, cost)` is used by `UseRedeemCommand.cs:71` and `RedeemsTab.cs:763`.
  `TestCommand` doesn't call it directly; it runs `WBTIUseRedeem` (`TestCommand.cs:88,101`).
- `HandleRedeem` only finds redeems in the active profile (`TwitchCustomRewards.cs:304`).
- A test redeem: the leaderboard skips it (`RedeemerId` is `""`, `LeaderboardHelper.cs:185`), resolving it doesn't
  touch Twitch (`TwitchCustomRewards.cs:589`), it does get a history entry (`:270`).
- `ProfileManager.SelectProfile` (`:432-443`) doesn't sync to Twitch: it reloads redeems and settings and raises
  `ActiveProfileDataReplaced` (GUI refresh; closes an open redeem wizard without saving).
- `rejectWhenPaused` uses `MenuStateHelper.IsInMenu` (`Game.IsPaused`, `Menu`, the WBTI GUI); the test profile should
  turn the `rejectWhen*` settings off.
- `ZRoutedRpc` (decompiled): a call to `Everybody` also runs on the sending game; the server passes it to every ready
  peer except the sender; a peer that is still connecting is skipped; a game that doesn't know the RPC name ignores it
  without an error. Hence the answer step.
- `TwitchBasePersistentData` is added to every `ZNetScene` prefab (`WizshBoneTwitchIntegration.cs:212-220`, on
  `OnPrefabsRegistered`), and `IsRedeemSpawn` is read in `Awake` on every game (`TwitchBasePersistentData.cs:160`).
- **The redeem id is not stored for every redeem spawn.** Only `TwitchPersistentDamage`, `TwitchPiecePersistentData`,
  `TwitchCreaturePersistentData` and `TwitchSurpriseChest` call `SetRedeemId`. `TimeStopHelper.Apply` doesn't, so the
  time stop zone has no id (the comment above `TwitchBasePersistentData.RedeemId` said "stored for every redeem"; fixed
  2026-12-05). Detonate's explosion and Smite's `lightningAOE` do get it (both get a `TwitchPersistentDamage`). An observer
  has to find the zone another way (a `TwitchTimeStopZone` with `IsRedeemSpawn` that is new since arming), or the zone
  must store its id.
- Detonate finds targets with `Physics.OverlapSphere` around the local player (`DetonateHelper.cs:83`); type `Fish`
  matches `ItemType.Fish` (= 21). Not checked: that the `Fish1` prefab's item type is `Fish`.
- Smite: `SpawnAbilityNormalizer.Smite` forces `lightningAOE`; the rod (`AOE_ROD`) gets a 0.5 s `TimedDestruction`
  (`SpawnAbilityExtension.cs:142-149`). `toSpawn = Random.Range(min, max)` on ints (max exclusive, min == max gives min).
- Freeze state that can be checked: `TwitchPhysicsFreezeData.IsFrozen` and `VisualFrozen`; the created effects are in
  the private `m_createdEffects` (needs a read-only accessor, or a search by name).

## Scenario sketches
- **TimeStopDetonate** (client A): time stop (radius 10, duration ~12 s, `freezePlayer` off), wait ~2 s, spawn a
  `Fish1` a few metres in front, fire Detonate (type `Fish`, small radius). Checks on every client: the zone exists with
  `IsRedeemSpawn` and its ZDO config fields equal the profile's values (on B this also shows the settings travel in the
  ZDO); the explosion is frozen (`IsFrozen`, `VisualFrozen` after the 0.2 s grace); exactly one
  `fx_blobLava_explosion(Clone)` on this game, without a `ZNetView`, paused; after the zone ends the effect still exists,
  is unparented and plays, then is gone; the explosion and the fish are gone; the zone is gone after its duration.
- **TimeStopSmite** (client A): time stop, then Smite with one strike (`minToSpawn` = `maxToSpawn` = 1, small spawn
  radius). Checks on every client: `lightningAOE` frozen; the rod still exists well past 0.5 s; after the zone ends
  the rod is gone within ~0.5 s plus a margin.
- Not covered by these two: the ragdoll that should stay, and a monster's area attack.
