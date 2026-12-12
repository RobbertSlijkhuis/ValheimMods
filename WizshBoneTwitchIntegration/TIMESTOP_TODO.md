# Time stop - open issues and design notes

Written 2026-12-05. Covers the time stop zone (`components/TwitchTimeStopZone.cs`), the freeze of hazards and props
(`components/TwitchPhysicsFreezeData.cs`), creatures (`components/TwitchFreezeData.cs`), `helpers/FreezeSyncHelper.cs`
and `harmony/TimeStopPatchesWBTI.cs`. What has been built and tested is under "Current state". Line numbers are from
2026-12-05.

Goal for the fix: one proper design, with performance in mind (no searching every poll), not a quick patch.

## Current state

- **Changed and kept:** the ownership request for freezes is removed (`FreezeSyncHelper.RequestOwnership` /
  `RPC_RequestOwn`, the request loops in `TwitchFreezeData.Poll` and `TwitchPhysicsFreezeData`). The rule in
  `CLAUDE.md` ("Some things only happen on the owner's game") describes the new approach.
- **Done:** "Distant" is set on the `ZNetView` of `TimeStopZone_WBTI` in the Unity prefab
  (`WizshBoneTwitchIntegrationUnity/Assets/Custom/PrefabInstance/Redeems/TimeStopZone_WBTI.prefab`, `m_distant: 1`).
  The game only gets it through the rebuilt asset bundle.
- **Built and undone again:** two attempts at the hazard issues (see "Designs tried"). The hazard code was back to how
  it was before.
- **Built, tested in single player and multiplayer (later session, 2026-12-05; multiplayer tested 2026-12-06):** the
  hazard design under "Built: Hold/Release with paused timers" below. It fixes issues 2 to 5, and the per-game copies
  of frozen `Aoe` effects (issue 6). Issue 1 is untouched; issue 7 is left open on purpose. Line numbers in issues 2 to
  5 are from before this change.

## 1. The owner must have the zone loaded (distant flag)

Why the ownership request existed: some things only happen on the owner's game. Every other game freezes its own copy
but can't stop these:
- the AI (`BaseAI.UpdateAI`);
- `Aoe` damage (`Aoe.CustomFixedUpdate` returns when not the owner, `Aoe.cs:311`);
- moving a synced object (`ZSyncTransform.OwnerSync`; other games copy the owner's position).

Every game near a zone freezes what's inside it, with no owner check (`TwitchTimeStopZone.HandleCharacterEnter`,
`RefreshPhysicsObjectFreezes` from `FixedUpdate`, `Aoe_Awake_Postfix`). So it only goes wrong when the owner doesn't
have the zone loaded.

Verified:
- A game owns persistent objects in its own active area, and keeps them until they leave it or the owner is gone. Being
  closer doesn't count (`ZDOMan.ReleaseNearbyZDOS`, `ZDOMan.cs:967-992`, every 2 s, `:941`; area from
  `ZNetScene.PointInsideActiveArea`, `ZNetScene.cs:390-401`).
- A game receives and creates an object by the object's **position** only (`ZDOMan.CreateSyncList` →
  `FindSectorObjects`). The zone's position is its centre; its radius (default 10 m, `TimeStopData.radius`) doesn't
  count.
- Edge case: a game whose area ends between the zone's centre and a creature inside the zone owns the creature but
  never loads the zone, so the creature keeps walking/attacking there. Rare (owner 64-96 m away while someone else
  stands at the creature), but possible.
- Same for hazards: a game removes a non-persistent object it owns once it leaves its area (`ZNetScene.RemoveObjects`,
  `:309-317`), so a hazard's owner always has the hazard nearby.
- Distant objects are collected up to `TotalSimulationDistance`, beyond the near area (`ZDOMan.FindSectorObjects`,
  `:1241-1260`), and created by `ZNetScene.CreateDistantObjects` (`:185-194`). So with the flag on, every game that
  owns something inside a zone has the zone loaded.
- Zones already saved get the new flag from their owner when it loads them (`ZNetView.Awake` calls `SetDistant` when
  the saved value differs; checked in an earlier session, not re-checked).

Decision (user): the flag is set on the prefab, not in code.

Checked (2026-12-05):
- The near loading area and the ownership area are not the same size, but the ownership area (up to 1.5 zones from
  the centre of the game's own zone, as a square; 1 zone at the lowest setting, `ZNetScene.PointInsideActiveArea`)
  always lies inside the near loading area (`ZDOMan.FindSectorObjects`), for every simulation distance setting.
- Distant objects load up to near + 2 zones (`SimulationDistance.TotalSimulationDistance`, far is always 2). Worked
  out per setting, the owner of a creature inside a zone has the zone loaded up to a radius of about 150 m (worst
  case, setting 1: near 2 / far 2, circle). The editor allowed 1000 m, so the radius is now limited to 1-50 m
  (`TimeStopData.MinRadius`/`MaxRadius`, applied in the editor, to saved zones and in `Covers`).
- Right after casting, before the zone has reached the owner's game, a creature can still take a step there (normal
  network delay).

What stays, and why:
- The zone question (`FreezeSyncHelper.AskZone` / `RPC_ZoneQuery` / `RPC_ZoneAnswer`, `TwitchTimeStopZone.Covers`):
  a creature restored frozen from its record must tell "zone gone" from "zone not loaded yet". Right after loading,
  objects are created a few per frame, near ones first, distant ones after (`ZNetScene.CreateObjects`), so "not loaded
  yet" still happens with the flag on. The record's end time can be 0 (unknown), so waiting for it is no answer.
- The record, and `ClearStaleRecord`.

## 2. The Smite rod disappears while frozen

Status: fixed by the built design, tested in single player. The rod's timer is paused the moment it starts
(`FrozenTimerHelper.OnTimerStarted` from the `TimedDestruction.Trigger` postfix), so the race below no longer matters.

Also changed: `FreezeDamage` no longer sets `m_hitCharacters = false` (last point below). In a single-player test
Smite's area `Aoe` no longer hit characters after a time stop: `Aoe.Awake` builds its hit mask once from
`m_hitCharacters` (`Aoe.cs:212-216`), and `FreezeDamage` (from the first `Aoe`'s `Awake`) could run before the area
`Aoe`'s own `Awake`, so its mask left out characters for good; restoring `m_hitCharacters` on unfreeze didn't fix the
mask. Now no `Aoe` setting is changed: a frozen `Aoe` is only disabled, and its trigger/collision damage is blocked by
a prefix on `Aoe.CauseTriggerDamage` (where `OnTriggerEnter/Stay` and `OnCollisionEnter/Stay` all go), which skips
while the `Aoe` is frozen (`TwitchPhysicsFreezeData.BlocksTriggerDamage`, a cheap `TwitchTimeStopZone.AnyRunning`
check first). Tested in single player: the area hits after the time stop, and nothing hits during it.

Verified:
- `SpawnAbilityExtension.cs:139-143` adds a `TimedDestruction` (0.5 s) to the rod right after spawning it and sets
  `aoeRod.m_useTriggers = true`.
- `TimedDestruction.Trigger` = `InvokeRepeating("DestroyNow", timeout, 1f)`; `DestroyNow` destroys on the owner.
- Order: rod spawns → `Aoe_Awake_Postfix` → `FreezeDamage` (`m_damageFrozen = true`, no timer yet) → the timer is
  added → the zone's poll calls `Initialize` → `FreezeDamage` returns at once (`if (m_damageFrozen) return;`), so the
  timer is never cancelled. The rod is destroyed after 0.5 s while frozen; its postponed damage is lost.
- History: `1094ed04` added the early return; `70f46b34` ("Fixed Smite and Detonate freezing properly in TimeStop")
  added the re-scan on every call (comment "Re-scanned on every call", `TwitchPhysicsFreezeData.cs` ~`:121-125`), which
  never worked because of that early return.
- Timing: the zone waits 0.3 s before freezing Smite (`s_aoeGraceDelayByRootName`) and polls every 0.1 s
  (`PhysicsPollInterval`), so its second call comes 0.3-0.5 s after spawn, right around the rod's 0.5 s. Fixing only
  the early return leaves that race.
- (Before the change above.) A player running through a frozen rod takes no damage: `FreezeDamage` sets `m_hitCharacters = false` and
  `Aoe.ShouldHit` refuses every character then (`Aoe.cs:499-502`). The Aoe is also disabled, but Unity still sends
  trigger events to a disabled component (Unity behaviour, not visible in the code), so `m_hitCharacters` is what
  counts. So the bug costs the damage after the time stop, not damage during it.

## 3. A hazard can stay frozen for good

Status: fixed by the built design, tested in single player. `TwitchTimeStopZone.HoldNewHazard` (from `Aoe_Awake_Postfix`)
registers and holds a new hazard with every zone covering it at spawn; only the particle pause waits. The zone's end
always releases it. This matters more now: with paused timers, a hazard that is never unfrozen would keep its rod or
effect forever.

Verified (before the change):
- `Aoe_Awake_Postfix` freezes a hazard's damage the moment it spawns inside a zone (`IsPositionFrozen`).
- The zone only registers it later: Smite/Detonate after their wait (0.3 / 0.2 s, `m_pendingAoeFreezeTimers`), other
  hazards at the next poll (within 0.1 s).
- When a zone ends it only unfreezes registered objects (`OnDestroy`, `TwitchTimeStopZone.cs:543-552`). The only
  callers of `TwitchPhysicsFreezeData.Unfreeze` are `:345` and `:548`, both for registered objects.
- So a hazard that spawns shortly before a zone ends is never unfrozen: no damage ever again.
- "For good" only for hazards without their own removal: a redeem hazard with a duration is still removed by its
  `TwitchPersistentDestruction`, which resumes after the zone ends (`TwitchPersistentDestruction.cs:200`).
- The wait exists only for the look (comment `:308-310`, `:24-35`): the strike/explosion must be visible before its
  particles are paused. The damage is already blocked at spawn. Registering doesn't need to wait; only the particle
  pause does. Today both are delayed together.
- `m_pendingAoeFreezeTimers` keeps an entry for a hazard that was destroyed before its wait ended. Fixed along with
  the rest: every entry now belongs to a registered object and is removed when it leaves or the zone ends.

## 4. Overlapping zones

Status: fixed by the built design, tested in single player. `TwitchPhysicsFreezeData.Hold`/`Release`: every zone covering
an object holds it, and it unfreezes only when the last one lets go, like creatures.

Verified (before the change):
- `RegisterPhysicsObject` returns before `m_registeredPhysicsObjects.Add` when the object is already `VisualFrozen`,
  so a second zone never registers a hazard another zone already froze.
- When the first zone ends (or the hazard leaves it), it unfreezes the hazard even though the second zone still covers
  it; the second freezes it again at its next poll. In between (up to 0.1 s) the hazard may be able to deal damage
  (not seen in-game).
- Creatures already solve this: every zone covering one calls `TwitchFreezeData.Hold`, the creature keeps
  `m_holdingZones`, and only unfreezes when the last zone calls `Release` (`TwitchFreezeData.cs:183`).

## 5. `Unfreeze` starts every timer

Status: fixed by the built design, tested in single player. Only timers that were running when frozen
(`IsInvoking("DestroyNow")`) are paused, and only those continue.

`TwitchPhysicsFreezeData.Unfreeze` called `Trigger()` on every `TimedDestruction` in the object (`~:228`), also ones
that were never running. An object with a timer the game only starts later would be removed after unfreeze. Not
checked whether such a hazard exists.

## 6. Frozen `Aoe` effects were created once per game

Status: fixed by the built design, tested in single player and multiplayer (one copy per player).

Verified:
- `FreezeDamage` creates each frozen `Aoe`'s own `m_initiateEffect` itself (so it can be shown frozen) and runs on
  every game (`Aoe_Awake_Postfix` and the zone's poll, no owner check).
- Vanilla `EffectList.Create` uses a plain `Instantiate`; an effect with a `ZNetView` (`fx_blobLava_explosion`, checked
  in-game: `ZNetView`, `TimedDestruction`, particles) then creates a ZDO in `ZNetView.Awake`. So every game sent its own
  networked copy to everyone; each player saw one copy per player, only their own paused.
- In vanilla only the owner creates it (`Aoe.Initiate`, called only from `Aoe.CustomFixedUpdate`, owner only).

Fix: `Create` runs with `ZNetView.m_forceDisableInit` set (cleared in a `finally`), as vanilla does around
`Instantiate` (`Humanoid.PickupPrefab`, `Inventory`, the placement ghost). The `ZNetView` removes itself, so each game
keeps its own local copy, parented and paused. The old `ZNetViewHelper.Destroy(fx, 5s)` is gone: without a `ZNetView`
the copy goes with its root, or through its own `TimedDestruction`, which is now paused while frozen. Applies to every
frozen `Aoe` (user's choice); an effect that needs the network would break, none known. Smite has no
`m_initiateEffect` (checked in Unity), so this doesn't touch it.

Found in a single-player test: the paused explosion vanished at once when the zone ended, instead of playing on. Cause:
on unfreeze the owner's `Aoe.CustomFixedUpdate` fires the `Aoe` and counts down `m_ttl` in the same tick; Detonate's
`Ttl` is 0.01, so vanilla removes `BlobLava_explosion` at once (`Aoe.cs:315-321`, `:400-414`), and Unity takes the
parented effect with it. Not new: the old code parented it too. Fix (tested in single player): `TwitchPhysicsFreezeData`
remembers the effects it created (`m_createdEffects`) and `Unfreeze` takes them out from under the object
(`SetParent(null)`), after their particles play again and their `TimedDestruction` is resumed. While frozen the effect
stays a child, so it still goes along if the object is removed during the freeze. `fx_blobLava_explosion`'s
`TimedDestruction` has Trigger On Awake (checked in Unity), so the effect removes itself after playing out.

## 7. Open, left for later on purpose

- **An effect can play twice:** `FreezeDamage` creates the effect without checking whether the `Aoe` already fired.
  A zone that catches an `Aoe` after it fired shows the effect again. Only the owner knows it fired (`m_initRun`;
  `Aoe.CustomFixedUpdate` returns at once elsewhere, `Aoe.cs:311`). Practically never for Detonate: its `Ttl` is 0.01
  (checked in Unity), so on the owner it is destroyed in the tick it fires, and on other games its copy is usually gone
  before the 0.2 s grace delay ends. Could matter for other `Aoe`s with a longer `Ttl`. Two options discussed: the owner
  marks "fired" in the `Aoe`'s ZDO (simple; a game whose zone catches it before the mark arrives still duplicates), or
  the owner marks "show it" when it freezes an `Aoe` that hasn't fired (no duplicates; others see the effect slightly
  later). Both need the `Aoe` to have its own `ZNetView`; Detonate's root has one (checked in Unity). The user decided
  to wait and see whether it shows up.
- **Effect rotation:** we create the effect with the `Aoe`'s rotation, vanilla `Aoe.Initiate` uses
  `Quaternion.identity` (`Aoe.cs:420`). Minor.
- **Creature freeze, one-frame cases** (accepted 2026-12-05, chance almost zero, never seen in-game):
  - `TwitchFreezeData.Unfreeze` and `Start` remove the component with `Destroy(this)`, which Unity applies at the end
    of the frame. A zone that touches the creature for the first time in that same frame (just cast, just loaded, or
    moving onto it) holds the dying component and freezes the creature on it. Unlike hazards, the creature then stays
    frozen until it reloads (AI off if this game owns it): the zone registers a creature once, by ZDOID
    (`TwitchTimeStopZone.HandleCharacterEnter`), and its `Release` finds no component. A zone that already covered the
    creature holds it, so `Release` keeps it frozen; only a first touch in that frame hits this.
  - A creature restored on load is frozen one frame later (`RestoreAnimAndFreeze`). If `Poll` unfreezes it in that
    frame (its zone's end time passes exactly then), `Unfreeze` sets the rigidbody constraints to the not yet saved
    `m_originalConstraints` (`None`). Effect not verified (depends on the prefab's constraints).
  - Fix if it ever shows up: keep the component (`m_frozen` as the state, like `TwitchPhysicsFreezeData`), apply and
    undo only what `ApplyFreeze` changed, stop `Poll` while unfrozen; `FreezeSyncHelper.ClearStaleRecord` (`:94`) and
    `TwitchPhysicsFreezeData` (`:238`) then must check "frozen" instead of "has the component".
- **A zone removed early unfreezes its creatures late** (found 2026-12-12, with the new `WBTIRemoveTimeStop` command,
  `commands/RemoveTimeStopCommand.cs`). This is a real problem for that command. The command removes zones with
  `ZNetViewHelper.Destroy`, the same call a normal end makes (`TwitchPersistentDestruction.Expire`). The difference is
  on the creature: its record keeps the zone's end time (`TwitchTimeStopZone.HandleCharacterEnter`, `freeze.Hold(...)`),
  and on `Release` it unfreezes at once only when that time has passed (`TwitchFreezeData.Poll`, the `m_zoneEndAt`
  check). At a normal end it has; after an early removal it hasn't, so the owner has to ask the server
  (`FreezeSyncHelper.AskZone`). The first question goes out at once, but if the server hasn't processed the destroy
  yet the next one comes only after `ZoneQueryInterval` (5 s). Players and physics objects are released at once
  (`TwitchTimeStopZone.OnDestroy`); only creatures with a saved record wait.
  Options:
  - Leave it (current state): up to ~5 s late, but it does always unfreeze. No extra code.
  - Proper fix: `TwitchTimeStopZone.OnDestroy` tells a destroyed zone (its ZDO is gone) from an unloaded one (its ZDO
    still exists) and releases its creatures as ended, so they unfreeze at once on every game that has the zone loaded
    (the zone is distant, so the creatures' owners have it). Not verified yet: that on a destroy the ZDO is already gone
    from `ZDOMan` when `OnDestroy` runs, and on an unload it isn't (decompile `ZNetScene.Destroy` /
    `ZNetScene.RemoveObjects` / `ZDOMan` to check). Cost: a change in `TwitchTimeStopZone.OnDestroy` and
    `TwitchFreezeData.Release`, and a multiplayer retest of zone end, unload and removal.
  - Calling `TwitchPersistentDestruction.Expire` (or anything else the normal end calls) from the command doesn't help:
    a normal end also comes down to the same `ZNetViewHelper.Destroy`; only the creature's record decides.
  Left as is for now (user's choice, 2026-12-12); the command only uses `ZNetViewHelper.Destroy`.
- **`CharacterTimedDestruction`** (a creature's lifetime) is not paused while frozen. Left out on purpose: no game code
  adds or calls it (prefabs not checked), and its `Trigger()` picks a random time we can't see.

## Designs tried and considered

- **A: no rod timer inside a zone** (`SpawnAbilityExtension`, start it only if not frozen; `Unfreeze` starts it).
  Not built. With issue 3 unfixed it would make things worse: a stuck rod (no unfreeze) would then never be removed.
  With "register at once" + the early-return fix it is redundant.
- **Only fix the early return in `FreezeDamage`** (damage part once, timer cancel every call). Not enough on its own
  (the 0.3-0.5 s race). Cancelling twice is harmless (`TimedDestruction` only has `DestroyNow`).
- **Register at once, wait only for the particle pause** (`IsPositionFrozen` → a method registering with every zone
  covering the hazard; poll always registers, `pauseNow` only after the wait). Built, then undone.
- **Overlap check by position vs by registration.** Position ("another zone's area covers it") can leave an object
  frozen for good: physics props are found through their collider (`Physics.OverlapSphere`), so a zone can cover an
  object's centre without ever registering it. Registration ("another zone has it registered") can't get stuck, and
  with registering at once and in every poll the remaining gap is only a zone attached to a moving boat reaching a
  hazard between two polls. Switched to registration without asking the user first; undone.
- **`Hold`/`Release` on `TwitchPhysicsFreezeData`, like `TwitchFreezeData`.** Built, then undone. Fixes 3 and 4 with
  the same design as creatures (one source of truth on the frozen object). Problem: with the timer cancel in every
  `Hold`, every zone searches every frozen object's children for timers every 0.1 s.
  - Edge case, also in the creature version: `Unfreeze` uses `Destroy(this)`, which Unity only applies at the end of
    the frame; a zone that picks the object up for the first time in that same frame holds a dying component, and the
    object is unfrozen until that zone's next poll. For creatures it is worse: they stay frozen (see section 7).
- **Search for timers only until `VisualFrozen`.** Cheaper, but would miss a timer added to an already fully frozen
  object. Rejected by the user as not a proper fix.
- **Proposed, not built: patch `TimedDestruction.Trigger`** (both overloads, `Trigger()` and `Trigger(float)`), so no
  searching at all. A timer started on a frozen object is held by `TwitchPhysicsFreezeData` and kept in a list; timers
  already running at the first freeze are stopped once (`IsInvoking("DestroyNow")`) and added to the same list; on
  unfreeze only those are restarted (also fixes issue 5). The Harmony prefix only asks the component, like
  `TwitchTrapTimeStopHold.TryHold`. The prefix must check "frozen right now", not "component exists", because
  `Unfreeze` restarts the timers before `Destroy(this)` takes effect. The user stopped here and had everything undone.

- **Built: Hold/Release with paused timers** (later session, 2026-12-05; tested in single player and multiplayer). The two designs above
  combined, so the timer search cost that stopped `Hold`/`Release` is gone:
  - `TwitchPhysicsFreezeData`: `Hold(zone)`/`Release(zone)`, unfreezes when the last zone lets go. The component is no
    longer destroyed on unfreeze (`IsFrozen` is the state), which removes the `Destroy(this)` edge case above.
    `FreezeDamage` and `Unfreeze` are private; `Initialize` is now `FreezeVisual`. `IsFrozenObject(component)` is what the
    `Ship`/`Floating`/`ZSyncTransform` prefixes and `DoorExtension` check.
  - `TwitchTimeStopZone.HoldNewHazard` replaces `IsPositionFrozen`: every zone covering a new hazard holds it at spawn,
    measured from the root's position like the poll. The poll holds everything inside every time; for Smite/Detonate
    only `FreezeVisual` waits for the grace delay. Damage is now also blocked during the grace delay when a zone
    appears after the hazard spawned (before, only after it).
  - `helpers/FrozenTimerHelper.cs`: postfixes on `TimedDestruction.Trigger()`, `Trigger(float)` and `Ragdoll.Awake`
    record when each timer is due (weak table, no search). On freeze a running timer (`IsInvoking("DestroyNow")`) is
    cancelled and keeps the time left; on unfreeze it continues with that time, like `TwitchPersistentDestruction`
    (user's choice). A timer started while frozen is paused at once. A ragdoll's timer pauses while any part of it is
    frozen (the zone freezes ragdolls, checked in-game) and continues when none is.
  - Differs from the proposal above: the timers live in the helper, not in a list on the component, because their due
    time has to be known from the moment they start, before anything is frozen.
  - Frozen `Aoe` damage: the `Aoe` is disabled (no `CustomFixedUpdate`), and the `Aoe.CauseTriggerDamage` prefix blocks
    trigger/collision damage. No `Aoe` setting is changed (see issue 2 for why `m_hitCharacters` no longer is).
  - Fixed after a code review (2026-12-05, tested in single player, no errors):
    - `FrozenTimerHelper.OnTimerStarted` first checks `TwitchTimeStopZone.AnyRunning`, not the timer's own position:
      zones hold an object by its root's position, so a timer on a child at a zone's edge was not paused.
    - `LiveHazardHelper`'s lists (see `PERFORMANCE_TODO.md` #4) are cleaned by every poll before the "freeze
      projectiles" check, and every 256 additions except while a poll walks them (`LiveHazardHelper.Walking`, cleared
      in a `finally`). Before, a zone that doesn't freeze projectiles (or freezes nothing) stopped all cleanup while it
      ran.
    - `TwitchPhysicsFreezeData.IsFrozenObject` checks every freeze component above the object, not only the nearest:
      since the component stays after unfreezing, an unfrozen inner one could hide a frozen outer one. `FrozenTimerHelper`
      uses it too, and `ResumeUnder` only continues a timer when nothing above it is still frozen. A guard: not checked
      whether any object gets two nested freeze targets.
  - Considered, kept as is (user's choice): leave a frozen `Aoe` enabled and block it with a prefix on
    `Aoe.CustomFixedUpdate`. That would remove the `m_initRun` snapshot and the own `Aoe` list (`Aoe.Instances` would
    do), but `Aoe.Update` keeps counting down `m_activationTimer` while frozen, and it needs a full retest.

## Process notes

- Check first whether the same problem is already solved elsewhere in the code (it was, for creatures).
- Show every design change and its cost to the user before building; don't switch designs during the edit.
