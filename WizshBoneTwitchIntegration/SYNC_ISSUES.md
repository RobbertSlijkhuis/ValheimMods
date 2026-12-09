# Profile sync - open issues and planned work

Written 2026-09-29. Covers the profile **Sync** feature (`helpers/ProfileSyncHelper.cs`,
`ProfileManager.IsSyncedProfile` / `MarkAsSynced`, the Sync button in `GUI/tabs/ProfilesTab.cs`) and how
the new GUI treats a synced profile. Nothing in this document has been verified in-game yet.

> **No longer on hold (2026-12-09):** it was on hold from 2026-10-09 until spawned objects carried their own settings
> (done 2026-12-04, commit `a10606d0`). Sync stays (decided by the user 2026-12-09). The known issues are being gone
> through one by one; see "Decisions (2026-12-09)". Nothing below is implemented yet.

## Decisions (2026-12-09)

Decided: the confirmation dialog and all known issues (Creature groups left open, see 9).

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
   - **Ward push and burn:** from the builder's setting, saved on the ward.
   - **Objects built before this** have no flag: the game that owns the object writes it from its own setting the first
     time it loads it. That fixes existing single player worlds; in multiplayer, whoever loads it first decides, which
     is accepted.
   - **Trader safe zones** only protect the streamer (redeems blocked while inside), from each streamer's own setting,
     and no longer act on creatures. Considered: a flag written by the trader's owner on first load, like old objects.
     Not chosen: not needed, because all three traders have the vanilla "no monsters" area (checked in-game by the
     user): `MonsterAI` makes an untamed creature flee when its target is inside it, or when it has no target and is
     close to it (checked in the decompiled `MonsterAI`), also a creature spawned outside it.
   - Consequence: a receiver can then change anything on a synced profile, and the next accepted sync overwrites it
     (known issue 3, below).
4. **Local settings (known issue 3): keep.** Some settings stay on each player's own copy, and an accepted sync only
   replaces the rest (the redeems and the shared settings). Without it, accepting a sync also replaces the receiver's
   own choices with the sender's. Settings that stay local: the chatting settings, auto resolve, enable redeems on
   login, the discount %, reject when in menus / sleeping / teleporting, and death sounds.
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
   has a `version:` (`ProfileMigrationHelper.CurrentVersion`, now 2), and every read, also after a sync, goes through
   `ExtraConfigHelper.ReadRedeemsConfig` → `ProfileMigrationHelper.Migrate`, so an older profile is migrated when it
   loads. A newer one can't arrive: everyone on a server needs exactly the same mod version
   (`VersionStrictness.Patch`), and Sync only reaches players on the same server.
7. **Package size (known issue 6): checked, no change needed.** Checked in the decompiled Jotunn `CustomRPC`
   (2026-12-09), which `ProfileSyncHelper` sends with: a package over 10 KB is compressed (Deflate); still over
   250,000 bytes, it is sent in 250 KB pieces (sized for Steam's per-message limit), waiting for room in the send queue
   between pieces. The receiver puts the pieces together and drops an incomplete package after 60 s. There is no total
   limit, so the 2 MB cap (`MaxYamlLength`) is fine; only a connection too slow to deliver every piece in 60 s loses
   the sync.
8. **Backup (known issue 7): keep.** More than one backup, and a way to restore one from the window. Details not
   decided yet.
9. **Viewers and Creature groups (known issue 8):** viewer data isn't part of Sync (see the table). Creature groups
   are in `profile.yaml` (`ModData.creatureGroups`), so a sync carries them along; whether that is wanted is left open,
   because Creature groups itself is still undecided.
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
    declined it.

**To do after this list:** check whether redeems need a profile migration from 1.0.2 to 1.0.3 (a new
`CurrentVersion` step).

## How sync works today (short)

What the code does now. The decisions above change it: no owner, no `.synced` mark and no lock.

- Sync sends the active profile's whole `profile.yaml` (redeems, creature groups, settings) to every
  connected player through the `WBTI_SyncProfile` RPC.
- Whoever presses Sync is effectively "the owner". The sender's own profile is **not** marked synced; every
  receiver's copy gets a `.synced` marker file.
- A receiver writes the file **immediately**, with no prompt. If the profile is active it is hot-reloaded.
  The server relays the package on to the other clients.
- A synced profile is read-only in the UI for the things that affect redeems and gameplay (see
  "Lock rules" below).

## Planned: confirm before a sync is applied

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

All decided on 2026-12-09, see "Decisions" (they refer to these numbers). Not implemented yet.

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

## Lock rules (current)

Goes with decision 3, like the lock parts under "Already fixed this round".

| Area | On a synced profile |
|------|---------------------|
| Redeems tab | view-only (Show), no new / toggle / delete; Test and Copy still work |
| Settings: Redeem prefix, Creatures, Indestructible, Safezones | view-only |
| Settings: Enable redeems on login, Auto resolve, whole Chatting section | editable |
| Home: chatting, auto resolve, enable on login, discount | editable |
| Home: Create a new redeem | disabled |
| Profiles tab: Import into it, Rename, Sync | blocked (existing checks) |

## Needs checking in-game

- A real sync between two players: HUD message, wizard closing when a sync lands mid-edit, tab refresh,
  server relay to a third player, `.bak` created when replacing a same-named local profile.
- Dropped (2026-12-09, the lock goes with decision 3): the disabled look of the custom widgets on a synced
  profile, the view-only wizard (dropdowns, scrollbars), and which Settings rows are locked. Check whether the
  view-only wizard (`RedeemWizard.OpenView`) is still used elsewhere before removing it.
- Step 3 of the redeem wizard (unrelated to sync): label/input gap, toggle label centering, prefix badge
  look, Back/Cancel/Next layout.
