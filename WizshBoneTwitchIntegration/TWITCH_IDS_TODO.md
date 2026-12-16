# Twitch IDs instead of names for viewers (claims, redeem creatures, viewers file) - work for later

Noted 2026-12-02. The proposal is not approved in detail.

**Done (2026-12-04, plan part 4):** the streamer is saved by Twitch ID (`TwitchUserInfo.channelId`) in `WBTI_Claim_ChannelId`. The viewer part below is still open.

## Wanted

Viewers are identified by their Twitch ID instead of their name, everywhere: claims, redeem creatures and the viewers
file (decided by the user; the viewers file added 2026-12-09). A viewer who changes their name keeps their claims,
creatures and viewers file entry. The name is only kept for showing.

## Problem today (checked in code, not in-game)

- **Viewer changes name:** `TwitchCreatureClaim.CheckChatForMessage` and `TwitchChatting.UnclaimForUser` compare names. The creature no longer shows the viewer's chat or listens to `!unclaim` and `!heal`.
- **Streamer changes name:** fixed (2026-12-04). A claim is stamped with the streamer's channel ID (`TwitchChatting.ClaimChannel`, `WBTI_Claim_ChannelId`), so it keeps expiring and getting its number after a name change.
- **Redeem creatures:** they match chat with `CustomRewardEvent.RedeemerName` (Twitch's `user_name`), while chat gives the login name. Not verified: that `user_name` is the display name. If it is, and the two differ by more than capitals (for example a Japanese display name), the creature never shows the viewer's chat, and user input finds no message (`CreatureHelper.HandleSpawnCreatureRedeem`, `TwitchChat.GetLastMessageOfUser`).
- **Viewers file:** entries are found by name (`ViewerStore.Find`). A viewer who changes their name loses their
  entry: new creatures and claims get no colors. Colors already on a creature stay, they are saved on it since
  2026-12-09 (`VIEWER_COLOR_TODO.md`).

## Proposal

- **Streamer:** save the channel ID (`TwitchUserInfo.channelId`, known after login) instead of the channel name. Done (2026-12-04).
- **Viewer:** save the viewer's ID with the claim, in a new key of its own (putting an ID in `WBTI_Claim_UserName` would be confusing). `WBTI_Claim_UserName` stays only to migrate old claims; new claims no longer use it. Chat messages don't have it yet: `TwitchChat` has to request `CAP REQ :twitch.tv/tags`, and `HandleLine` has to read `user-id` from the tags in front of a line. Not verified: how all lines look with tags on (also the NOTICE for a failed login). Or through EventSub instead: see "Getting the viewer ID from chat" below.
- **Matching:** by ID when both are known, otherwise by name.
- **Name on the creature:** saved only for showing. The managing streamer's game updates it when a renamed viewer chats.
- **Redeem creatures:** use the viewer ID that is already saved on most of them (`WBTI_Redeemer` on the base data).
- **Viewers file:** each entry is found by the viewer's ID; the name is only shown in the editor. Entries only have
  typed names today, and nothing in the mod looks up an ID yet (there is no Helix "Get Users" call). An entry can get
  its ID from Twitch when it is saved (Helix "Get Users" by login name), or the first time that viewer chats (with chat
  tags on) or redeems something (a redemption carries `user_id`).
  The `!color` chat command (added 2026-12-16) adds or finds a viewer's entry by login name
  (`ViewerColorChatHelper.FindOrAdd`); with chat tags on it can save the viewer's ID on that entry too.

## Getting the viewer ID from chat (not decided, 2026-12-16)

Today chat is read over IRC (`TwitchChat`), without tags: a line gives only the login name (`TwitchChat.cs:241`).
`TwitchEventSubClient` only subscribes to the two redemption events (`TwitchEventSubClient.cs:26-31`). Both use the
same login token; scopes `channel:manage:redemptions chat:read chat:edit channel:bot` (`TwitchApp.cs:15`).

1. **IRC tags:** send `CAP REQ :twitch.tv/tags` on connect (`TwitchChat.cs:388-391`), strip the `@...` tags off each
   line before parsing, read `user-id`. Cost: the parsing changes everywhere, because with tags on every chat line
   starts with `@`, which the current check drops (`TwitchChat.cs:230`); the `!` search (`:236`) and the `"WBTI:"`
   check (`:233`) must run on the line without tags. Not verified: how a tagged line looks, and whether the
   failed-login NOTICE gets tags too (its check at `:220` would then stop matching). No new scope, no new login.
2. **EventSub `channel.chat.message`:** the event carries `chatter_user_id` and `chatter_user_login` as fields, no line
   parsing. From Twitch's docs, not verified in code: condition `broadcaster_user_id` + `user_id` (the reading account,
   here the streamer), scope `user:read:chat` (`channel:bot` is already asked for). Cost:
   - `user:read:chat` added to `LoginScopes`: every streamer has to log in again.
   - `SubscribeAsync` needs a condition per subscription type (today one for all, `TwitchEventSubClient.cs:381`).
   - A refused chat subscription must not stop redemptions: today a 401/403 on any subscription stops the client
     (`:394-395`), so an old login without the new scope would lose redemptions.
   - Chat is then read from EventSub only, not also from IRC (reading both would handle every message twice). Sending
     can stay on IRC; sending through Helix too would need `user:write:chat`.

**Recommended: 2 (EventSub).** The ID is a field, not parsed out of a line whose shape isn't verified, and chat comes in
through the connection that already handles reconnects for redemptions. Against: one new login for every streamer,
and the subscriptions have to stop depending on each other.

## Keep in mind

- A `claim:` rename is a typed name. It is only a claim when the name belongs to a Twitch user, whose ID is then saved; a name that isn't on Twitch is just a rename, not a claim (decided 2026-12-09). The same when the ID can't be found,
  for example when the player who types it isn't logged in to Twitch (any player can use `claim:`,
  `HudPatchesWBTI.cs:104`). The rename then keeps the text as typed, "claim:" included, so the player sees the claim
  didn't work (today "claim:" is always stripped, `HudPatchesWBTI.cs:93`).
- Old claims have no IDs and would work the same way. One saved under a streamer's earlier name can't be recognised and needs `unclaim:` or `WBTIUnclaim`.
- `WBTI_Redeemer` is missing on creatures from the streamer's own redeems and from test redeems (`RedeemerTagHelper.TryResolve`). Those need the name.
