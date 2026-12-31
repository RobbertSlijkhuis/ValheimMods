# Twitch IDs instead of names for viewers (claims, redeem creatures, viewers file) - work for later

Noted 2026-12-02. The proposal is not approved in detail.

**Done (2026-12-04, plan part 4):** the streamer is saved by Twitch ID (`TwitchUserInfo.channelId`) in `WBTI_Claim_ChannelId`.

**Done (2026-12-16):** claims and redeem creatures match viewers by Twitch ID, see "Claims and redeem creatures by
Twitch ID" below. Still open: the chat blacklist, still by name.

**Done (2026-12-31):** the viewers file and bans, in one file, by Twitch ID, see "Viewers and bans by Twitch ID" below.

## Wanted

Viewers are identified by their Twitch ID instead of their name, everywhere: claims, redeem creatures and the viewers
file (decided by the user; the viewers file added 2026-12-09). A viewer who changes their name keeps their claims,
creatures and viewers file entry. The name is only kept for showing.

## Problem today (checked in code, not in-game)

- **Viewer changes name:** fixed (2026-12-16) for claims and redeem creatures, see below.
- **Streamer changes name:** fixed (2026-12-04). A claim is stamped with the streamer's channel ID (`TwitchChatting.ClaimChannel`, `WBTI_Claim_ChannelId`), so it keeps expiring and getting its number after a name change.
- **Redeem creatures:** fixed (2026-12-16). They matched chat with `CustomRewardEvent.RedeemerName` (the display name) against the login; now by the redeemer's ID.
- **Viewers file:** fixed (2026-12-31). Entries were found by name, so a viewer who changed their name lost their entry:
  new creatures and claims got no colors.

## Proposal

- **Streamer:** save the channel ID (`TwitchUserInfo.channelId`, known after login) instead of the channel name. Done (2026-12-04).
- **Viewer, matching, name on the creature, redeem creatures:** done 2026-12-16, see below (the key design differs
  from what this proposal said: `WBTI_Claim_UserName` was kept as the shown name).
- **Viewers file:** done 2026-12-31, see below.

## Getting the viewer ID from chat (done 2026-12-16: EventSub to read, Helix to send, no IRC)

Chat used to be read and sent over IRC without tags: a line gave only the login name. Now:

- **Reading:** EventSub `channel.chat.message` on the same socket as the redemptions (`TwitchEventSubClient`, owned by
  `TwitchAuth`). Condition `broadcaster_user_id` + `user_id` (both the streamer), scope `user:read:chat`. The event
  carries `chatter_user_id`, `chatter_user_login` and `chatter_user_name` as fields (`ChatMessageEventParser`).
- **Sending:** Helix `POST /helix/chat/messages` (`TwitchChat.Send`), scope `user:write:chat`, one request at a time so
  messages keep their order. A message Twitch drops is logged with its `drop_reason`.
- **Login:** `chat:read chat:edit` replaced by `user:read:chat user:write:chat` in `LoginScopes`. Still one login: the
  token is never saved (`TwitchSession`), every game start is a new login, so the new scopes only show Twitch's
  consent screen once. (This note said earlier that "every streamer has to log in again"; that was no extra cost.)

Alternatives considered:

1. **IRC tags** (`CAP REQ :twitch.tv/tags`, read `user-id` from the tags). No new scope. Cost: all line parsing
   changes (a tagged line starts with `@`), and how tagged lines and the failed-login NOTICE look was not verified.
   Not chosen: the ID would be parsed out of a line whose shape wasn't known, and IRC kept its own socket and reconnect.
2. **EventSub to read, IRC to send.** Cost: two connections, two reconnect paths, and IRC gives no answer when Twitch
   drops a message. Not chosen: Helix needs only one more scope in the same login.

Decisions made with it (2026-12-16):

- **Independent subscriptions, both ways.** A refused (401/403) or revoked chat subscription stops only chat
  (`ChatStopped`, a toast); a refused or revoked redemption subscription stops only redemptions (`Stopped`). The socket
  closes when both are stopped. A chat subscription that fails otherwise is asked for again on the same connection
  (5 s doubling to 60 s), so chat never costs the redemptions their connection. Alternative: one failure stops the
  whole client (less state; but then a chat problem would also stop redemptions, or the other way round).
- **Chat lost during an outage: accepted.** Redemptions have a catch-up after a lost connection; chat has none, as with
  IRC before. Alternative: none practical, Twitch keeps no chat history to read back. Accepted because it never caused
  problems.
- **Duplicates:** chat has its own check by the chat message's `message_id` (1000 kept). Alternative: raise the
  EventSub-level `SeenMessagesMax` (100); not chosen, its window would still depend on how busy chat is.
- **Own messages:** skipped only when the chatter is the channel itself and the text starts with `WBTI:` (replaces
  `Contains("WBTI:")`, which also dropped viewers' messages containing it). Twitch does send the mod's own messages
  back over EventSub (seen in-game 2026-12-16: the first chat event of a login was the mod's "WBTI: ..." claim offer,
  with the streamer as chatter), so this check is needed.
- **Shared Chat:** messages from other channels of the session (`source_broadcaster_user_id` set to another channel)
  are ignored.

## Claims and redeem creatures by Twitch ID (done 2026-12-16)

What was built:

- **One identity rule** (`ViewerIdentity`): by Twitch ID when both sides have one, otherwise by name ignoring capitals.
  Used by the owner (`ClaimRequestHelper`), by every game showing a claim (`ClaimHelper.Apply`: "another viewer took it
  over"), by numbering and `!unclaim` (`TwitchChatting`), and by chat matching (`TwitchCreatureAssignment.Matches`).
  Before, `ClaimHelper.Apply` compared names exactly while the owner ignored capitals.
- **Keys:** a new `WBTI_Claim_UserId`; `WBTI_Claim_UserName` stays the viewer's shown name (display name).
  Alternative: a new name key and `WBTI_Claim_UserName` only for migration (this note's earlier proposal). Not chosen:
  a second migration path for no gain, the value is a name either way.
- **Shown name kept up to date:** when the managing streamer's game sees the claimant chat under another display name,
  it sends a `Viewer` request (`ClaimRequestHelper.Kind.Viewer`) with the ID, the new display name and the numbered
  name, applied by the owner only while the claim is still that viewer.
- **Old claims (no ID, `MIGRATION(1.0.3)`):** matched by name until the managing streamer's game sees that viewer chat;
  the same `Viewer` request then stamps the ID. Alternative: leave old claims by name for good (renames would keep
  breaking them). Limit (accepted): a viewer who renamed before chatting
  again is never recognised; that claim needs `unclaim:` or `WBTIUnclaim`.
- **Takeover or update:** no extra key. Old claims are the only case where the two can't be told apart: stamping an old
  claim of a viewer whose display name differs from the login by more than capitals (a localized name) looks like a
  takeover once (claim effect plays, new place in the numbering). Alternative: a claim counter key (`WBTI_Claim_Instance`)
  written by the owner on every new claimant. Not chosen: a new key for a one-time cosmetic case.
- **Numbered name:** `WBTI_Claim_DisplayName` keeps the finished text ("Name [2]"); the `Viewer` request carries the new
  one. Alternative: store only the number in a new key and build the text everywhere. Not chosen: a new key for no gain.
- **`claim:` rename** (decided 2026-12-09): looked up by login with the typing player's Twitch login
  (`ClaimHelper.RequestClaimByLogin`, Helix "Get Users"). Found: a claim with that user's ID and display name. Not found,
  or that player not logged in to Twitch: a plain rename to the text as typed, "claim:" included (vanilla's `SetName`
  RPC, as `Tameable.SetText` sends it). Twitch could not be asked (network error, an error answer, an answer that
  can't be read; `TwitchUserClient.UserLookup.Answered`): nothing changes, a toast asks to try again (decided
  2026-12-17). Alternative: treat it as "not found" (a plain rename). Not chosen: the creature would get the literal
  name "claim: alice" for a real user, and a retry that works would save that name as the one put back on release.
  A 400 (Twitch calls the login malformed; the docs give no format rules) counts as "could not be asked" too.
  Alternative: treat a 400 as "not found" (a plain rename). Not chosen (decided 2026-12-17): like the other failed
  answers, it isn't Twitch saying there is no such user.
- **Redeem creatures:** matched by the redeemer's ID from `WBTI_Redeemer`, which is now written for the streamer's own
  redeems too. Alternative: a second ID key on the creature's own settings. Not chosen: two keys for the same ID.
- **The streamer counts as a viewer:** their own redeems count on the leaderboard and credit deaths, like a viewer's
  (before they were skipped). With two streamers, B dying to A's own redeem credits A on B's leaderboard.
- **Deaths are only credited while logged in to Twitch** (before also while logged out): no redeems come in then.
- **Test redeems** (Redeems tab, `WBTIUseRedeem`) come from the logged-in streamer at 0 points, so they count and credit
  like the streamer's own redeems; logged out they come from "WizshBone" without an ID, as before.
- **`WBTISetAlias` removed:** only used for testing, and it would have renamed the streamer on the leaderboard.

## Viewers and bans by Twitch ID (done 2026-12-31)

What was built: `ViewerStore` owns `viewers.yaml` (ID, name, colors and `banned` per viewer) and is the only place that finds a
viewer or checks a ban. `ViewerHelper` bans, unbans and looks up missing IDs. A ban blocks redeems and everything the mod does
with chat (`ChatCommandHelper.Handle`, `TwitchChat.GetViewersInChatHistory`). Not tested in-game yet.

- **One file for viewers and bans.** Alternative: `banned.yaml` next to `viewers.yaml` (built first, never released). Then a typo in
  one file doesn't touch the other, but the same viewer is in two lists that each have to learn the ID and follow renames.
  Cost of one file: a typo made before the game starts also turns off the bans until it is fixed; a toast at login says so.
- **`banned.txt` is converted** (`MIGRATION(1.0.3)`): its names get `banned: true`.
- **Missing ID:** filled in when the viewer chats or redeems (`ViewerStore.See`), or by a lookup at the next login, whichever comes
  first. Until then the name counts. Alternative: only the lookup at login. Less code, but a viewer who renames before that
  login isn't recognized. Limit (accepted): a rename before any of the three still isn't.
- **One lookup request for up to 100 names** (`GetUsersByLoginAsync`). Alternative: one request per name, less code, but dozens of
  requests at the first login. Twitch refuses a whole request over one malformed name, so then that batch is asked one by one.
- **The name can't be edited once the ID is known.** Alternative: a new name clears the ID and looks up the new one. Not chosen: on
  a banned viewer that would silently unban them and ban someone else. Cost: a typo that is another real account has to be
  deleted and added again.
- **The same account twice** (old and new name) is merged: a ban on either counts, the entry that had the ID keeps its colors.
  Alternative: remove the entry without the ID, which would lose its ban or colors.
- **An unban keeps the viewer.** Alternative: remove viewers who were only in the file for the ban. Not chosen: in one list a row
  should only disappear when it is deleted.
- **IDs are never shown** in the window or by `WBTIBanList` (privacy), only that there is none yet: a (!)
  with a tooltip in the Status column, "not found yet" in `WBTIBanList`.
- **Claims at a ban: left alone.** Alternative: release them. It would only reach creatures loaded at that moment. Cost of
  leaving them: a permanent claim stays until `WBTIUnclaim`, because the banned viewer can't use `!unclaim`.
- **A file that can't be read** (a typo in a hand edit) is never written over: the viewers in memory stay active and changes are
  refused until it is fixed. Alternative: start with an empty list, which the next change would save over everything.
- **Yourself:** refused with a toast, never a chat message. A ban made while logged out is removed at the next login, and the
  ban check skips the logged-in streamer in any case.
- **Known limit:** when a viewer with an ID renames and someone else takes the old name, the list shows the old name until the first
  one chats or redeems. Until then `WBTIBanUser` with that name bans the first one. Alternative: look up every ID at each
  login. Not chosen: a check that always runs, also when nothing is missing.
- **Left out:** the chat blacklist by ID (see below; it is mostly for bots, which rarely rename. Cost: a blacklisted viewer
  who renames gets through) and a ban button in the redeem history (cost: the name has to be typed).
- **`deathwizsh`** (the entry that is always there) is found by its Twitch ID, which is in the code
  (`ExtraConfigHelper.RequiredViewerId`) and in `resources/viewers.yaml`; by name only for an entry without an ID. Alternative: by
  name only. Not chosen: a rename would add a second entry.

## Chat blacklist (idea for later, noted 2026-12-17)

Today: one comma-separated text field ("Chatting black list", `ProfileSettingsData.chattingBlackList`, default
"Nightbot, StreamElements"), lowercased and compared with the chatter's login (`ChatCommandHelper.Handle`). A
blacklisted viewer who renames is no longer blocked until the new name is typed; a display name in another script never
matches (only the login is compared).

- **Idea (user, 2026-12-17):** the list shows names but saves IDs. A typed name is looked up with Helix "Get Users" by
  login and saved with its ID; chat is matched by ID. A name without a found ID (logged out, no such user, Twitch not
  reachable) is blocked by name. Nightbot and StreamElements stay as they are: bots most likely never change their name.
  Cost: `chattingBlackList` becomes a list of name + ID entries (existing profiles migrated), and the text field
  becomes a small list editor.
- **Alternative:** keep it by name. Cost: a blacklisted viewer who renames gets offers and commands again until the
  new name is typed (visible, fixed by typing it). Kept for now: the list is mostly for bots, and there wasn't time.

## Keep in mind

- The chat blacklist is still by name.
