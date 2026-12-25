# Redeem duration - Rain and Root

Written 2026-12-10. Open: not checked in-game, nothing changed for these two yet.

## The issue

The Rain and Root forms hide the Duration field and always save a fixed value from `ApplyDefaults`:

- Rain (fish rain): 1800 s (`GUI/editors/Redeems/RainForm.cs`, `DefaultDuration`).
- Root (roots on the line, `TentaRoot`): 60 s (`GUI/editors/Redeems/RootForm.cs`, `DefaultDuration`).

So the streamer can't change how long they last. Trap had the same problem; its form shows Duration since
2026-12-10 (`TrapForm.cs`).

## What decides whether the value does anything

A spawned object only gets a removal timer (`TwitchPersistentDestruction.SetStarted(duration)`) in three cases
(`extensions/SpawnAbilityExtension.cs`, the `onInstantiated` callback):

1. It has an `ImpactEffect` and no `MonsterAI` (the falling objects: logs, boats).
2. It has a `Trap`.
3. It has a `Piece` (doors, windmills).

A creature (`MonsterAI` + `Humanoid`) never gets one. Fish and `TentaRoot` are vanilla prefabs, so which case they
fall in can't be read from the code or the Unity project.

## To check in-game

1. Rain: do the rained fish disappear after the duration? (Set a short one in the yaml, e.g. 30 s.)
2. Root: do the roots disappear after the duration?

## Then decide, per type

- The value works: show Duration in the form, like Trap.
- It does nothing: leave the field hidden, and drop the meaningless value from `ApplyDefaults`. Or, if a time limit
  is wanted, add one for that kind of object (e.g. a timer on creatures), which is more work.
