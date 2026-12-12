# Claims

## Tests still to run in-game

1. 1.0.2 save with a claim: the creature loads with the claim (name, colors), the owner moves it to the new keys, and
   it can be released.
2. Same 1.0.2 save, with a different color for the claimant in each player's viewers file: once the owner has moved the
   claim, both players see the owner's colors without reloading. *(Multiplayer.)*
3. A claim made with the build from before the refactor (commit `162a463e` or earlier): it loads with the new build and
   can be released.
4. A Rocky claim: the bubble sits just above it, and a release gives it its piece name back (or its earlier name).
   *(Needs a spawn ability that spawns a Rocky.)*
5. A creature that finishes taming after it was offered, then `!claim`: no claim.
6. Two streamers both `!claim` the same creature at once: the first viewer gets it, and only that streamer's chat shows
   "Creature Boar is now claimed by Alice!".
