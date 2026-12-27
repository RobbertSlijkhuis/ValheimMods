# Profile sync - open issues and planned work

Written 2026-09-29. Covers the profile **Sync** feature (`helpers/ProfileSyncHelper.cs`, the Sync button in
`GUI/tabs/ProfilesTab.cs`), profile backups (`helpers/ProfileBackupHelper.cs`) and the settings saved on built
objects (`components/TwitchBuiltSettings.cs`).

> **Implemented (2026-12-09), not yet tested in-game.** It was on hold from 2026-10-09 until spawned objects carried
> their own settings (done 2026-12-04, commit `a10606d0`). Sync stays (decided by the user 2026-12-09). Every decision
> below is implemented; "How sync works now" sums it up, "Needs checking in-game" lists what still has to be tried.

## Decisions (2026-12-09)

Decided: the confirmation dialog and all known issues. The details left open (backups, Creature groups) were
decided later the same day, together with decisions 12 to 14.

1. **Confirm before a sync is applied ("Planned" below): keep.** The planned accept/decline dialog below stays.
2. **Owner (known issue 1): no owner, on purpose.** Everyone who has the profile can edit it and sync it, so the
   edits don't always have to come from one player. The confirmation dialog (decision 1) is the protection: nothing is
   changed on a player's profile without their OK. So the Sync button must no longer be disabled on a synced profile.
   - Considered first: the sender becomes the owner on the first accept, receivers can't sync it on, and a sync from
     anyone else is rejected with a message to the sender. Dropped: only the owner could then make edits.
3. **The lock (known issue 2): the UI lock goes.** Instead, every setting that acts on shared world objects is saved
   on the object, the same way objects from a redeem carry their own settings. Then profiles that differ between
   players no longer make the world differ.
   - Checked in code (2026-12-09): no object reads its redeem from the profile, except the 1.0.2 migrations
     (`FindOldCreatureData`, `FindOldDamageData`, `FindOldAllowDrops`, `MigrateOldChest`). Flashbang reads each
     player's own Flashbang redeem on purpose (`FlashBangHelper.RPC_Flashbang`): a player can prefer another flash,
     and a player who can't take flashes (seizures) opts out by having no Flashbang redeem.
   - Checked in code (2026-12-09): the settings still read from each game's own profile that act on shared world
     objects are indestructible boats/chests/portals/vegetables (`IndestructibleHelper`), safe zones on boats and
     traders (`TwitchSafeZone.IsEnabledBySettings`), and ward push/burn creatures (`TwitchSafeZone.HandleCreatures`,
     `KeepsMonstersOut`, `SafeZoneAIHelper`). Which game's setting counts depends on which game handles the creature
     or the damage (pushing: the creature's owner, it runs the AI; indestructible and burning: not checked). All other
     settings only affect the streamer's own game (chat, rewards, prefix, spawn limits), are saved on the creature
     (scaling, faction), or only the local player (death sounds, follow radius, ward limit/recipe/enabled).
   - **Indestructible** boats, chests, portals and crops: the object gets a flag when it is built, from the builder's
     setting. Built by a player with the setting off: no flag, so destructible for everyone.
   - **Boat safe zone:** from the builder's setting, saved on the boat the same way.
   - **Ward push and burn:** from the builder's setting, saved on the ward. Can be changed later on the ward itself
     (decision 12).
   - **Boat push and burn (changed 2026-12-27): none.** Only a ward pushes, burns and stops the attacks of spawned
     creatures; a boat's safe zone only stops redeems, like a trader's. Boats no longer save push and burn, and what
     older boats have saved is ignored.
     - Why: people stood on a boat and shot creatures from safety. The boat's zone is there against redeems, because a
       boat that isn't indestructible is fragile.
     - Considered: boats push and burn with the builder's ward settings, as before. No code change, but it keeps the
       safe shooting spot.
     - Considered: no push and burn on boats, but still stop attacks. Needs its own rule next to push, and keeps the
       safe shooting spot too.
   - **Already built objects keep what they got:** changing a setting later only affects what is built after that.
   - **Objects built before this** have no flag: the first player whose game loads it decides. The owner writes its
     own setting; a player who isn't the owner sends theirs to the owner (`WBTI_BuiltSettings_Init`), which writes the
     first one it gets and ignores the rest. That fixes existing single player worlds; in multiplayer, whoever loads it
     first decides, which is accepted.
   - **Dedicated server (2026-12-11, from the code review):** the server never writes its own settings. Its reference
     position stays at (0,0,0), so it owns the old objects around the spawn for good (checked in the decompiled
     `ZNet`, `ZNetScene.CreateDestroyObjects`, `ZDOMan.ReleaseNearbyZDOS`), and would have given them its default
     profile. It now only writes what a player sends. Considered: keep the server's defaults. Not chosen: the
     streamer's settings would never reach the spawn. Considered: the server never writes. Not chosen: those objects
     would keep each player's own settings for good, so players could see them differently.
   - **Left as is (2026-12-11, decided by the user):** until a player's settings arrive, the server still uses its own
     settings for what it decides as owner (e.g. whether an old chest at the spawn takes damage from a creature it
     runs), and a ward panel change in that time fills the other push/burn value from the server's settings. Both only
     last until the first player's game loads the object: a game loads objects well before the player can reach them,
     the request goes out at once (2 s is only the retry), and the spawn is where players arrive. Before 1.0.3 the
     server used its own settings for these objects all the time.
     - Considered: the server treats an object without a value as indestructible, with no push or burn, until a
       player's settings arrive (about 10 lines in `TwitchBuiltSettings.Has`). Not chosen: still not the streamer's
       setting, for a moment that lasts seconds.
     - Considered: every player sends their settings to the server at login, and the server writes old objects at once.
       Not chosen: a new RPC, state kept on the server and a rule for whose settings count with several players, for
       the same short moment.
   - **Trader safe zones** only protect the streamer (redeems blocked while inside), from each streamer's own setting,
     and no longer act on creatures. Considered: a flag written by the trader's owner on first load, like old objects.
     Not chosen: not needed, because all three traders have the vanilla "no monsters" area (checked in-game by the
     user): `MonsterAI` makes an untamed creature flee when its target is inside it, or when it has no target and is
     close to it (checked in the decompiled `MonsterAI`), also a creature spawned outside it. "No longer act on
     creatures" includes stopping their arrows and hits at the zone edge (`SafeZoneProjectileHelper`,
     `SafeZoneDamageHelper`): those only run for zones that keep monsters out.
   - Consequence: a receiver can then change anything on a synced profile, and the next accepted sync overwrites it
     (known issue 3, below).
4. **Local settings (known issue 3): keep.** Some settings stay on each player's own copy, and an accepted sync only
   replaces the rest (the redeems and the shared settings). Without it, accepting a sync also replaces the receiver's
   own choices with the sender's. Settings that stay local (updated 2026-12-09): every setting of the Settings tab's
   Redeems section (enable redeems on login, auto resolve, redeem prefix, reject when in menus / sleeping /
   teleporting) and the discount %, all of Chatting, Deaths and Status HUD, and "Show safe zone message".
   - One list in code: `ProfileSettingsData.CopyPersonalSettingsFrom`, which locked built-in profiles already use for
     the settings their user may change. It gets the prefix and the three rejects added, so a locked built-in keeps
     those too (none is locked today).
   - A received profile the player didn't have yet keeps the sender's values: there is nothing of the player's own
     to keep.
5. **Twitch rewards after a sync (known issue 4): keep.** Checked in code (2026-12-09): a sync that replaces the active
   profile reloads the redeems and settings (`ProfileSyncHelper.RPC_ReceiveProfile`), but nothing sends the rewards to
   Twitch; that only happens when a redeem is saved (`RedeemManager.SaveActive`), a boss is defeated
   (`MiscPatchesWBTI`) or the discount is applied (`HomeTab.ApplyDiscount`). Decided:
   - The confirmation dialog lists the redeems the sync would add and remove; the receiver accepts or declines.
   - After an accept, while redeems are on, the rewards are sent to Twitch at once, as when a redeem is saved.
   - A synced profile carries the sender's redeem ids. A player who received the profile before has the same ids. A
     sync that replaces the player's own profile of the same name has other ids: then all their redeems show as
     removed and the sender's as added, so the list shows that too.
6. **Version check (known issue 5): already covered, dropped.** Checked in code (2026-12-09): every `profile.yaml`
   has a `version:` (`ProfileMigrationHelper.CurrentVersion`, now 3), and every read, also after a sync, goes through
   `ExtraConfigHelper.ReadRedeemsConfig` → `ProfileMigrationHelper.Migrate`, so an older profile is migrated when it
   loads. A newer one can't arrive: everyone on a server needs exactly the same mod version
   (`VersionStrictness.Patch`), and Sync only reaches players on the same server.
7. **Package size (known issue 6): checked, no change needed.** Checked in the decompiled Jotunn `CustomRPC`
   (2026-12-09), which `ProfileSyncHelper` sends with: a package over 10 KB is compressed (Deflate); still over
   250,000 bytes, it is sent in 250 KB pieces (sized for Steam's per-message limit), waiting for room in the send queue
   between pieces. The receiver puts the pieces together and drops an incomplete package after 60 s. There is no total
   limit, so the 2 MB cap (`MaxYamlLength`) is fine; only a connection too slow to deliver every piece in 60 s loses
   the sync.
8. **Backup (known issue 7): keep.** Details decided 2026-12-09:
   - Each profile gets one backup file, `profile.backups.yaml`, next to `profile.yaml`. It keeps the profile as it was
     before each of the last 5 syncs or imports (an import over an existing profile had no backup at all), with the
     date and where it came from (the sender's name, or the imported file).
   - Own edits don't go in it, and neither does a restore.
   - It is never synced, exported or copied: those only use `profile.yaml`. Rename moves it with the folder, delete
     removes it.
   - Restore: a Backups list in the Profiles tab.
   - Why a separate file: the old sync backup was `profile.yaml.bak`, the same file every save uses as its safety
     copy (`RedeemManager.SaveActive`, `EditOnDisk`, `ProfileSettingsHelper.Save`), so the next edit overwrote it.
     The safety copy stays as it is.
   - Considered: one backup file with only the version from before the last sync, restored by renaming it by hand.
     Not chosen: a second sync loses the first backup.
   - Considered: 5 separate backup files. Not chosen: one file holding 5 versions was preferred; restoring needs the
     list in the Profiles tab either way.
   - Considered: no backup, only the confirmation dialog. Not chosen: accepting by mistake would lose the old profile.
   - Considered: a history of own edits too (one version per play session). Not chosen: not wanted; every field saves
     on its own, so a version per save would fill the list in seconds.
   - Considered: a backup before a restore, so a restore can be undone. Not chosen: not wanted.
9. **Viewers and Creature groups (known issue 8):** viewer data isn't part of Sync (see the table). Creature groups
   are in `profile.yaml` (`ModData.creatureGroups`), so a sync carries them along. Decided 2026-12-09: keep it that
   way, so no code is needed to leave them out (they are empty anyway).
10. **The synced mark (known issue 9): goes, and the issue with it.** After decisions 2 to 8 nothing needs the
    `.synced` marker (`ProfileManager.IsSyncedProfile` / `MarkAsSynced`). Checked in code (2026-12-09), what it does
    today:
    - makes the profile read-only (`IsReadOnlyProfile`): goes with the lock (decision 3);
    - blocks Sync on it (`ProfilesTab` sync handler): goes with "no owner" (decision 2);
    - blocks renaming it (`ProfileManager.RenameProfile`): part of the lock;
    - skips the backup when a sync replaces a profile that was itself synced (`ProfileSyncHelper.RPC_ReceiveProfile`):
      without it every replaced profile gets a backup (decision 8);
    - would pick the "replaces your own profile" warning of the planned dialog: covered by the list of added and
      removed redeems (decision 5).
    With the mark gone, a received profile isn't marked in the Profiles list, and deleting it needs no special case.
11. **Feedback to the sender (known issue 10): keep.** The sender is told which players accepted the sync and which
    declined it. Details in decision 14.
12. **Ward panel (2026-12-09).** Using a ward opens a new panel with its radius, push and burn, replacing the radius
    text box. Any player can change them; the change goes to the ward's owner, as the radius does today. Alt+use
    (shield/projector/hidden) stays. Boats, chests, portals and crops have no such panel: they keep what they got.
    - Chosen by the user directly; no other options were discussed at the time. Written down afterwards (2026-12-09):
    - (a) Keep the radius text box and change push/burn another way (e.g. key presses while looking at the ward).
      Less new UI, but push/burn can't be seen anywhere, and key presses are easy to hit by accident.
    - (b) No change after building: remove and rebuild the ward with other settings. No UI at all, but clumsy, and
      the player has to change their own settings first.
    - (c) A panel for boats, chests, portals and crops too. More UI for settings that rarely change once built.
    - Why the panel: a ward's radius, push and burn are what a player adjusts per ward, and one panel shows and
      changes all three.
13. **Received sync message (2026-12-09).** A received sync shows in our center message (`StatusMessages`, where the
    safe zone and over-the-limit messages are): "Profile 'X' from Y is waiting - press F3", on while any profile waits.
    Pressing F3 opens the window with the accept/decline dialog.
    - Not the game's own top-left message (used until now).
    - Considered: open the dialog right away. Not chosen: it would take the mouse, also in a fight.
    - Exception (2026-12-09, from the code review): with the window already open, the dialog opens as soon as the
      offer arrives. The mouse is already free then, and the window key in the message would only close the window
      (the player had to press it twice). Considered: keep waiting until the window is opened again. Not chosen: it
      makes the player close and reopen the window for no reason.
14. **Sender status and Messages (2026-12-09).**
    - The sender sees a panel at the right side of the screen, one row per player the sync went to: waiting /
      accepted / declined / failed / replaced (a newer sync took its place) / left (quit before answering). It updates
      live and has a close button.
    - The server decides who a sync went to and who still has to answer, and tells the sender, so a lost answer
      can't leave the panel waiting forever: a player who leaves is reported as "left".
    - A new Messages button in the top bar opens a list on the right side of the window: this session's syncs (sent
      and received) and toasts. A sent sync's entry opens its status panel again. Kept for the session only.
    - Considered: the game's top-left message, or our center message hiding after a few seconds. Not chosen: a live
      list per player was wanted, and a way to look back.
15. **Built-in profiles can be synced (2026-12-09, decided by the user).** "Normal" and "Chatting only" can be sent
    and received like any other profile. Only a locked built-in ("I got a DEATH WIZSH!", whose content is put back to
    stock on every read) is blocked, both sending (`SendProfileToAll`) and receiving (`Validate`), because an accepted
    sync would be undone at once.
    - Why: they can be edited, and they have a Reset button to go back to stock, so a received version can always be
      undone (and the replaced version is in the backups, decision 8).
    - Considered: keep every built-in blocked, as before. Not chosen: that only made sense with the lock (decision 3);
      without it, a streamer's edits to Normal couldn't be shared.
    - Cost: accepting someone's Normal replaces your own edits to it (kept in the backups).

**Done (2026-12-09), the check after this list:** redeems needed one profile migration from 1.0.2 to 1.0.3, for
"Commandable" (commit `53fc42b5`). 1.0.2 left a friendly creature's own prefab setting in place when Commandable was
off, so a friendly wolf was commandable anyway; 1.0.3 applies the setting as it is. Profile step 3 turns it on for a
friendly creature whose prefab the game makes commandable; creatures already in the world get the same rule when they
are converted. Step 3 needs the game's prefabs, so it runs at the first player spawn, and `version` only becomes 3 once
it has run (`ProfileMigrationHelper.VersionToSave`).
- Considered: a second version number for the steps at spawn. Not chosen: no extra version wanted; one number that
  only goes up once the step has run does the same.
- Considered: a hard-coded list of the commandable vanilla creatures, as a normal step at read (no spawn stage needed).
  Not chosen: a creature missing from the list goes wrong, and modded creatures always would.
- Checked, no migration needed: titles over 38 characters still work (cut when sent to Twitch, matched by id);
  titles that only differ in capitals are reported with an error, so the user renames one.
- Every migration in the code is marked `MIGRATION(<release>)`, so it can be found and removed later.

## How sync works now (short)

- Sync sends a profile's whole `profile.yaml` (redeems, creature groups, settings) to the server
  (`WBTI_SyncOffer`). The server checks it, adds the sender's name, sends it to every other player
  (`WBTI_SyncDeliver`, the host too when it plays) and tells the sender who it went to (`WBTI_SyncReceivers`).
- A receiver reads the profile once, keeps it as an offer (newest per profile name, at most 5) and shows the center
  message. The dialog lists the redeems it would add and remove. Accept backs up the old profile, keeps the
  receiver's own settings, writes it and, when it is the active profile, reloads it and sends the rewards to Twitch.
- Every answer goes to the server (`WBTI_SyncAnswer`), which passes it to the sender (`WBTI_SyncStatus`) and reports
  a player who leaves before answering as "left". The sender's status panel and the Messages list show it.
- No owner, no `.synced` mark and no lock: anyone can edit and sync any profile except a locked built-in.
- Offers, sent syncs and Messages are cleared when the game session ends (logout, disconnect, quit).

## Confirm before a sync is applied (done 2026-12-09)

Kept as the record of what was planned. Built as written, except: the dialog opens with the window (F3), not on
its own (decision 13), and an offer keeps the profile as read on arrival, not the yaml.

**Goal:** a receiving player must accept before anything is written to their profile.

### Requirements
1. **Accept / decline dialog** on the receiver before `RPC_ReceiveProfile` writes anything. Declining leaves
   the disk and the loaded data untouched.
2. **The dialog names the sender and lists the redeems the sync would add and remove** (decision 5). That also
   shows when a sync would replace the player's own profile of the same name: all its redeems show as removed. No
   separate warning for that case, because there is no `.synced` mark anymore to tell the cases apart (decision 10).

### Design notes / things to decide
- **The dialog must work without the shell open.** A sync can arrive while the player has never pressed F3,
  so the shell (and `ToastNotifications`, which is initialised inside it) may not exist. Reuse the exit-confirm
  path (`WizshBoneGUI.ShowExitConfirm`) or build the dialog so it can open standalone;
  `GUI/dialogs/ConfirmDialog.cs` already has `title / description / confirmText / cancelText / onConfirm /
  onCancel`. It needs `InputBlockGate` handling like the other dialogs.
- **Hold the package in memory** (profile name + yaml) until the player answers. Keep only the latest pending
  package per profile name, so a sender re-syncing does not stack dialogs. Consider a cap on how many
  different pending profiles can queue up.
- **Server relay must not depend on the host's answer.** Today the server writes, then relays. With a
  prompt, the server should relay the untouched package immediately (it is only a relay) and let each
  player, including the host, accept or decline independently. Otherwise one player declining blocks
  everyone else.
- **Who is asking?** The dialog should show the sender's player name. The RPC only gives a peer uid, and for
  a relayed package the uid is the *server*, not the original sender. The original sender's name has to be
  put in the package (and ideally stamped by the server so it cannot be spoofed by a client).
- **Feedback to the sender:** the sender is told who accepted and who declined (decision 11).
- **Accepting:** back up the profile being replaced (always, more than one deep, decision 8), write it while keeping
  the receiver's local settings (decision 4), hot-reload if active, send the rewards to Twitch if redeems are on
  (decision 5), HUD message, `ProfileReceived` event, tell the sender. No `MarkAsSynced` (decision 10).
- **Declining:** nothing is written; tell the sender.
- **Optional:** "always accept from this player" / "don't ask again". Probably not for a first version.

## Known issues (not fixed)

All decided on 2026-12-09, see "Decisions" (they refer to these numbers), and implemented the same day. Kept as the
record of what was wrong before.

| # | Issue | Notes |
|---|-------|-------|
| 1 | **No owner identity.** Any player can push a sync and overwrite everyone's copy of a profile with that name. | Only the receiver's own Sync button is disabled (synced profiles). A player who has a same-named *unsynced* profile can push over the real one. The confirmation dialog above reduces the damage; it does not create an owner. |
| 2 | **The lock is UI-only.** | Copying a synced profile makes an unlocked copy (probably intended). The yaml can be edited on disk. Console/test commands and `RedeemManager` / `ProfileSettingsHelper` themselves do not check `IsSyncedProfile`. If real enforcement is wanted it belongs in the data layer. |
| 3 | **A sync overwrites the receiver's local values of settings that stay editable.** | Chatting settings, Auto resolve, Enable on login and the discount % are editable on a synced profile but live inside `profile.yaml`, so the next sync replaces them. Option: keep those as local overrides that survive a sync. |
| 4 | **Twitch-side rewards may not follow a sync.** | After a sync the redeem list is reloaded, but nothing re-pushes rewards to Twitch (`TwitchCustomRewards.SetRewards`). Unverified - check whether a reload / Profiles-tab "Reload" is needed before the receiver's Twitch rewards match the new redeems. **Decision (2026-10-04):** a sync is allowed to land while redeems are live (only the profile owner can push it, so unlike switch/import it does not ask the receiver to turn redeems off first). Revisit re-pushing rewards on the receiver as part of the accept/decline work. Since 2026-12-09 there is no owner (decision 2); the receiver accepts and the rewards are sent at once (decision 5). |
| 5 | **No schema/version check on the incoming yaml.** | A profile from a newer/older mod version may not deserialize. Only length and name are validated. |
| 6 | **Package size is only capped at 2 MB of yaml** (`MaxYamlLength`). | Whether Valheim's RPC layer accepts a package that large is unverified. |
| 7 | **The `.bak` backup is one deep and has no UI.** | A second sync of the same name overwrites the first backup; restoring means renaming the file by hand. |
| 8 | **Viewers tab and Creature groups tab were not checked for sync interplay.** | Viewer data is global, not per profile (checked 2026-12-09): `viewers.yaml` is in the config root (`WizshBoneTwitchIntegration.viewersPath`), outside the profile folders, so Sync never sends it; creatures carry their own viewer colors since 2026-12-09. Creature groups is still hidden/stubbed. |
| 9 | **Profiles tab:** Delete is not blocked on synced profiles (probably fine), and it was not checked whether synced profiles are visibly marked in the list. | |
| 10 | **Sender gets no feedback** beyond "no players connected". | See the planned dialog notes. |

## Already fixed this round (for reference)

Mostly replaced on 2026-12-09: the `.bak` sync backup (decision 8), the HUD message (decision 13) and every lock
part below (decision 3) are gone. The name and size checks stay, on the server and again on the receiver.

- Sync receiver now validates the profile name (`ProfileManager.IsValidProfileName`, also rejects `.`/`..` and
  trailing dot/space) and rejects empty or oversized yaml before touching the disk. Previously a crafted
  name could write `profile.yaml` / `.synced` outside the profiles folder.
- Receiving a sync backs up a replaced non-synced local profile to `profile.yaml.bak`.
- Receiving a sync shows a HUD message, raises `ProfileSyncHelper.ProfileReceived`, refreshes the visible
  tab, and closes an open redeem wizard (without saving) if the active profile was replaced.
- Redeems tab on a synced profile: New disabled, On/Off disabled, Delete hidden, Edit becomes **Show**
  (view-only wizard, `RedeemWizard.OpenView`). Edit/create/toggle/delete handlers also refuse.
- Settings tab on a synced profile is view-only per row for **Redeem prefix, Creatures, Indestructible,
  Safezones**.
- Home: "Create a new redeem" disabled on a synced profile; Active profile card says "synced, read-only".

## Lock rules (removed 2026-12-09)

Removed with decision 3. Only a locked built-in profile is still view-only (the Show button, `RedeemWizard.OpenView`).
What the lock was:

| Area | On a synced profile |
|------|---------------------|
| Redeems tab | view-only (Show), no new / toggle / delete; Test and Copy still work |
| Settings: Redeem prefix, Creatures, Indestructible, Safezones | view-only |
| Settings: Enable redeems on login, Auto resolve, whole Chatting section | editable |
| Home: chatting, auto resolve, enable on login, discount | editable |
| Home: Create a new redeem | disabled |
| Profiles tab: Import into it, Rename, Sync | blocked (existing checks) |

## Needs checking in-game

With a host and two other players:
- Sync from a client: the host and the third player get the center message, F3 shows the offer, each accepts or
  declines; the sender's status panel shows each answer live; a player who quits before answering shows "left".
  Close the panel, open Messages, click the sync: the panel is back. Toasts show up in Messages.
- An offer arriving while the window is open shows the dialog at once.
- Accept keeps your own Redeems, Chatting, Deaths, Status HUD and safe zone message settings; the Twitch rewards
  update when redeems are on; a redeem wizard open on the active profile closes.
- Profiles tab: Backups lists the old version, Restore brings it back; import over a profile adds one.
- Two players with different indestructible, boat and ward settings: each new build follows its builder and both
  see the same; an old chest, boat or ward gets its owner's setting once.
- Ward panel: radius, push and burn changed by a player who doesn't own the ward show for both.
- Trader: blocks redeems for the streamer only, no push or burn.
- Dropped (2026-12-09, the lock goes with decision 3): the disabled look of the custom widgets on a synced
  profile, and which Settings rows are locked. The view-only wizard (`RedeemWizard.OpenView`) stays: locked built-in
  profiles use it.
- Step 3 of the redeem wizard (unrelated to sync): label/input gap, toggle label centering, prefix badge
  look, Back/Cancel/Next layout.
