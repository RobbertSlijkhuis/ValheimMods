# Multiplayer - open issues

Open multiplayer issues. How things are solved is in the code; remove an entry once it is fixed. Rewritten 2026-12-05 (before that this file also described how each redeem object syncs; that
version is in git history, commit `499387e2`).

## Not checked yet

- **Box-shaped `Aoe` from a resized monster's attack, after an owner change:** the owner scales a non-trigger box
  (`m_useCollider.size`/`center`, `AttackScaleHelper.ScaleSpawnedAoe`), but other games only scale the transform and
  `m_radius` (`TwitchScaledSpawn.Awake`). If the owner leaves during the area's short life, the next owner hits with
  the unscaled box. Not checked whether any monster attack spawns such an `Aoe`.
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
