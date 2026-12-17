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

Claims by Twitch ID (2026-12-16, `TWITCH_IDS_TODO.md`):

7. `WBTITestClaims` passes.
8. `!claim`: the creature shows the viewer's display name; bubbles, `!heal`, `!unclaim` and `!unclaim 2` work.
9. A viewer changes their display name on Twitch, then chats: the creature's name follows (the `[n]` number stays), and
   their chat still reaches it.
10. A claim made with the build before this change: it works by name; after the viewer chats, it has their ID (relog,
    then chat still reaches it).
11. `claim: <real login>` while logged in: a claim with the display name. `claim: notatwitchuser123`: a plain rename to
    "claim: notatwitchuser123". `claim:` by a player not logged in to Twitch: a plain rename. `claim: <real login>`
    while logged in but with the internet off: a toast to try again, the name stays unchanged.
12. A creature from a redeem by a viewer whose display name differs from their login: shows their chat. The streamer's
    own redeem creature: shows the streamer's chat. A creature summoned by a redeem creature (Warlock): shows the
    redeemer's chat.
13. The streamer's own Twitch redeem: on the leaderboard with its points; a death to its creature is credited to the
    streamer. A test redeem while logged in: from the streamer, 0 points, counted, death credited; logged out:
    "WizshBone", not counted. A death while not logged in to Twitch: not credited (log line). Two streamers: B dying to
    A's own redeem credits A.
14. Multiplayer: a second player sees claims and name updates; with two streamers only the managing one numbers and
    updates.
