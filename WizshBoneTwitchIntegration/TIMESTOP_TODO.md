# Time stop - open issues and design notes

Written 2026-12-05. Covers the time stop zone (`components/TwitchTimeStopZone.cs`), the freeze of hazards and props
(`components/TwitchPhysicsFreezeData.cs`), creatures (`components/TwitchFreezeData.cs`), `helpers/FreezeSyncHelper.cs`
and `harmony/TimeStopPatchesWBTI.cs`. Nothing here has been built or tested in-game. Line numbers are from
2026-12-05.

Goal for the fix: one proper design, with performance in mind (no searching every poll), not a quick patch.

## Current state

- **Changed and kept:** the ownership request for freezes is removed (`FreezeSyncHelper.RequestOwnership` /
  `RPC_RequestOwn`, the request loops in `TwitchFreezeData.Poll` and `TwitchPhysicsFreezeData`). The rule in
  `CLAUDE.md` ("Some things only happen on the owner's game") and `MULTIPLAYER.md` describe the new approach.
- **Done:** "Distant" is set on the `ZNetView` of `TimeStopZone_WBTI` in the Unity prefab
  (`WizshBoneTwitchIntegrationUnity/Assets/Custom/PrefabInstance/Redeems/TimeStopZone_WBTI.prefab`, `m_distant: 1`).
  The game only gets it through the rebuilt asset bundle.
- **Built and undone again:** two attempts at the hazard issues (see "Designs tried"). The hazard code is back to how
  it was before.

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

Still to check:
- Whether the near loading area (`FindSectorObjects` with `NearSimulationDistance`) and the ownership area
  (`InActiveArea`) are exactly the same size.
- Whether a zone radius above 64 m (more than one zone between centre and creature) is still inside the distant ring.
  This depends on the server's simulation distance setting.
- Right after casting, before the zone has reached the owner's game, a creature can still take a step there (normal
  network delay).

What stays, and why:
- The zone question (`FreezeSyncHelper.AskZone` / `RPC_ZoneQuery` / `RPC_ZoneAnswer`, `TwitchTimeStopZone.Covers`):
  a creature restored frozen from its record must tell "zone gone" from "zone not loaded yet". Right after loading,
  objects are created a few per frame, near ones first, distant ones after (`ZNetScene.CreateObjects`), so "not loaded
  yet" still happens with the flag on. The record's end time can be 0 (unknown), so waiting for it is no answer.
- The record, and `ClearStaleRecord`.

## 2. The Smite rod disappears while frozen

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
- A player running through a frozen rod takes no damage: `FreezeDamage` sets `m_hitCharacters = false` and
  `Aoe.ShouldHit` refuses every character then (`Aoe.cs:499-502`). The Aoe is also disabled, but Unity still sends
  trigger events to a disabled component (Unity behaviour, not visible in the code), so `m_hitCharacters` is what
  counts. So the bug costs the damage after the time stop, not damage during it.

## 3. A hazard can stay frozen for good

Verified:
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
- `m_pendingAoeFreezeTimers` keeps an entry for a hazard that was destroyed before its wait ended.

## 4. Overlapping zones

Verified:
- `RegisterPhysicsObject` returns before `m_registeredPhysicsObjects.Add` when the object is already `VisualFrozen`,
  so a second zone never registers a hazard another zone already froze.
- When the first zone ends (or the hazard leaves it), it unfreezes the hazard even though the second zone still covers
  it; the second freezes it again at its next poll. In between (up to 0.1 s) the hazard may be able to deal damage
  (not seen in-game).
- Creatures already solve this: every zone covering one calls `TwitchFreezeData.Hold`, the creature keeps
  `m_holdingZones`, and only unfreezes when the last zone calls `Release` (`TwitchFreezeData.cs:183`).

## 5. `Unfreeze` starts every timer

`TwitchPhysicsFreezeData.Unfreeze` calls `Trigger()` on every `TimedDestruction` in the object (`~:228`), also ones
that were never running. An object with a timer the game only starts later would be removed after unfreeze. Not
checked whether such a hazard exists.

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
    object is unfrozen until that zone's next poll.
- **Search for timers only until `VisualFrozen`.** Cheaper, but would miss a timer added to an already fully frozen
  object. Rejected by the user as not a proper fix.
- **Proposed, not built: patch `TimedDestruction.Trigger`** (both overloads, `Trigger()` and `Trigger(float)`), so no
  searching at all. A timer started on a frozen object is held by `TwitchPhysicsFreezeData` and kept in a list; timers
  already running at the first freeze are stopped once (`IsInvoking("DestroyNow")`) and added to the same list; on
  unfreeze only those are restarted (also fixes issue 5). The Harmony prefix only asks the component, like
  `TwitchTrapTimeStopHold.TryHold`. The prefix must check "frozen right now", not "component exists", because
  `Unfreeze` restarts the timers before `Destroy(this)` takes effect. The user stopped here and had everything undone.

## Process notes

- Check first whether the same problem is already solved elsewhere in the code (it was, for creatures).
- Show every design change and its cost to the user before building; don't switch designs during the edit.
