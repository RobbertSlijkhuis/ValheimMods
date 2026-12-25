# Viewer colors are not synced

Found during the item 3 claim tests in `CHANGE_REVIEW.md` (2026-12-06). Built and tested in-game (2026-12-09), except
old saves (item 6 below): no 1.0.2 save was at hand. That test is in `CHANGE_REVIEW.md`, item 8.

## Problem (fixed)

Every game looked up a viewer's color by name in its own viewers file (`ExtraConfigHelper.ReadViewersConfig`,
`RecolorHelper.GetViewer`, now `ViewerStore.Find`). Nothing on the creature stored the color. A player who had the viewer with a different
color in their file saw that color. A player who didn't have the viewer saw no recolor.

## Decided (2026-12-06)

- The color is saved on the creature, for any claim and any spawned creature, and used for its ragdoll too.
- The color comes from the viewers file of the game that makes the claim or spawn. If Bob claims at streamer A, A's
  color for Bob is shown to everyone. If Bob later claims another creature at streamer B, that one gets B's color.
- A `claim:` rename uses the viewers file of the player who makes it.

## Done

1. **Read the color once:** `ViewerColors.Lookup` (`models/ViewerColors.cs`) reads the viewer's colors from the local
   viewers file, only on the game that spawns or claims.
2. **Redeem creatures:** `SpawnerSettings.viewerColors`, set by `SpawnerSettings.Local`. Chest loot
   (`TwitchSurpriseChest`) and summoned creatures get them through the spawner settings, so loot from a chest that
   player B opens still gets streamer A's color.
3. **Claims:** `ClaimData.colors`. The claim request (`ClaimRequestHelper`) carries them and the owner writes them.
   Claiming the same creature again takes the new claimer's colors. `ClaimData.SameAs` includes them, so every game
   recolors when the saved colors change (`TwitchCreaturePersistentData.OnZdoChanged`).
4. **Ragdolls:** `TwitchRagdollRecolor` saves the colors. A ragdoll saved before this still looks them up by the old
   redeemer key.
5. **`RecolorHelper`:** takes `ViewerColors` instead of a name. The zebra materials were removed (code only, the Unity
   assets are untouched).
6. **Old saves:** `MigrateOldCreature` and `ClaimHelper.MoveOldClaim` (was `ConvertOldClaim`, moved 2026-12-12) give creatures and claims from 1.0.2 the colors of the
   game that migrates them. A save without the new keys falls back to the local file
   (`TwitchCreaturePersistentData.RedeemerColors`). Games that had the creature loaded before it was migrated switch to
   the saved colors (`MigrateOldCreature`), fixed after the code review of 2026-12-09.
7. **No color, no recolor:** a viewer without a `color` isn't recolored (`ViewerEntry.color` defaults to `""`,
   `ViewerColors.HasColors`); before, the default was white. The viewer editor has a "No color" button, and an emission
   color is only saved with a main color. `ViewerStore.Find` matches names ignoring capitals. Tested 2026-12-09.

## Claim effect and color at the same time (done)

The claim and release effects are created local-only (`TwitchCreatureClaim.PlayClaimEffect`,
`ZNetView.m_forceDisableInit`). Every game plays the claim effect itself when it recolors, and only when the claimant
changes. The release effect plays in `TwitchCreatureClaim.OnDestroy`, remote releases included. The effect prefabs
remove themselves (`TimedDestruction` on awake).

## Not covered

- **Delay:** player B sees the claim effect and color together, but up to about a second after the claim. B only
  learns about a claim by checking the claim data once a second (`TwitchBasePersistentData.WatchClaim`,
  `ClaimWatchInterval`).
