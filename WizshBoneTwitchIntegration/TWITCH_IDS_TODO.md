# Twitch IDs instead of names for claims and redeem creatures - work for later

Noted 2026-12-02. The proposal is not approved in detail.

**Done (2026-12-04, plan part 4):** the streamer is saved by Twitch ID (`TwitchUserInfo.channelId`) in `WBTI_Claim_ChannelId`. The viewer part below is still open.

## Wanted

Claims should not depend on Twitch names anymore (decided by the user): after a name change nobody can update them.

## Problem today (checked in code, not in-game)

- **Viewer changes name:** `TwitchCreatureClaim.CheckChatForMessage` and `TwitchChatting.UnclaimForUser` compare names. The creature no longer shows the viewer's chat or listens to `!unclaim` and `!heal`.
- **Streamer changes name:** a claim is stamped with the channel name (`TwitchChatting.ClaimChannel`). Claims under the old name never expire and are never numbered again (`IsManagedByThisClient`, `IsNumberedBy`).
- **Redeem creatures:** they match chat with `CustomRewardEvent.RedeemerName` (Twitch's `user_name`), while chat gives the login name. Not verified: that `user_name` is the display name. If it is, and the two differ by more than capitals (for example a Japanese display name), the creature never shows the viewer's chat, and user input finds no message (`CreatureHelper.HandleSpawnCreatureRedeem`, `TwitchChat.GetLastMessageOfUser`).

## Proposal

- **Streamer:** save the channel ID (`TwitchUserInfo.channelId`, known after login) instead of the channel name.
- **Viewer:** save the viewer's ID with the claim. Chat messages don't have it yet: `TwitchChat` has to request `CAP REQ :twitch.tv/tags`, and `HandleLine` has to read `user-id` from the tags in front of a line. Not verified: how all lines look with tags on (also the NOTICE for a failed login).
- **Matching:** by ID when both are known, otherwise by name.
- **Name on the creature:** saved only for showing. The managing streamer's game updates it when a renamed viewer chats.
- **Redeem creatures:** use the viewer ID that is already saved on most of them (`WBTI_Redeemer` on the base data).

## Keep in mind

- A `claim:` rename is a typed name and has no ID. The streamer's game can add it the first time a viewer with that name chats. It can also be a name that isn't on Twitch, which stays a name.
- Old claims have no IDs and would work the same way. One saved under a streamer's earlier name can't be recognised and needs `unclaim:` or `WBTIUnclaim`.
- `WBTI_Redeemer` is missing on creatures from the streamer's own redeems and from test redeems (`RedeemerTagHelper.TryResolve`). Those need the name.
- Viewer colours come from the viewers file, which uses names. Left out of this proposal.
- Part 4 of the plan "Objects from a redeem carry their own settings" gives claims their own ZDO keys, with names. The IDs can be added next to them later.
