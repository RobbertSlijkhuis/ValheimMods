# Multiplayer - open issues

Open multiplayer issues. How things are solved is in the code; remove an entry once it is fixed. Rewritten 2026-12-05 (before that this file also described how each redeem object syncs; that
version is in git history, commit `499387e2`).

## Not checked yet

- **Box-shaped `Aoe` from a resized monster's attack, after an owner change:** the owner scales a non-trigger box
  (`m_useCollider.size`/`center`, `AttackScaleHelper.ScaleSpawnedAoe`), but other games only scale the transform and
  `m_radius` (`TwitchScaledSpawn.Awake`). If the owner leaves during the area's short life, the next owner hits with
  the unscaled box. Not checked whether any monster attack spawns such an `Aoe`.
- Whether Valheim's RPC layer accepts a 2 MB profile package (also listed in `SYNC_ISSUES.md`, issue 6).
- **Death credits with several players** (`RedeemSourceHelper`, `DeathCreditHelper`): reworked 2026-12-27 so they no
  longer depend on which game runs the trap, log, boat or terrain, but not tested in-game yet. To test with a second
  player who owns the area: a trap, a falling log, a boat broken by a redeem, a boat running out, a terrain reset, a
  detonated floor.

## Death credits: choices made

- **Settings are written on a leftover (fire, log part, poison cloud) when it is created.** Alternative: search for new
  fires near a hit, as before. Less code, but it guesses, and only works on the game that created the fire.
- **The redeemer travels inside the hit** (`HitData.Serialize`). Alternative: a separate message per hit. No change to the
  game's own message, but the two can arrive apart. Cost of this choice: every player needs the same build.
- **A destroyed boat or floor is announced by one message, just before it is destroyed.** Alternative: keep the last hitter
  in its ZDO. No message, but it gets stale: a boat that later breaks from wear would blame an old redeem.
- **Only what a redeem's own object creates gets the redeem's damage.** What comes out of an object that was hit (a falling
  tree) keeps its own damage and credits the redeemer for 10 s. Alternative: copy the damage there too. It isn't part of
  the redeem's attack, and it would only happen when one game owns both objects.
- **Not covered:**
  - A building that collapses later because a redeem broke part of it: needs tracking what supported what.
  - Falling off the edge of the world: rare, and the fall can take longer than the 5 s a cause counts.
  - A leftover without a `ZNetView`: it has no ZDO to write to; needs a second system that keeps the settings in memory.
  - Objects from creature animations (`AnimationEffect`) and offspring of redeem creatures: not looked into further; each
    needs its own patch.
