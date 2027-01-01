### 1.0.3
---
#### General
- **Everyone on a server, the server included, now needs the mod with exactly the same version.** Joining is refused otherwise.
- Added a death counter at the top of the screen that shows how many times the streamer has died. It has its own "Death counter" section in the Settings tab, with a "Show death counter" setting to turn it off.
- Added a "Show top death causers" setting (off by default) that lists the three viewers who caused the most deaths in the current world under the death counter, in gold, silver and bronze.
- Added a "Show total death count" setting (on by default). Turn it off to count only the deaths in the current world instead of all deaths of the character.
- Leaderboards now track every death of the streamer per world (not only the ones a viewer caused) and show it in the footer, e.g. "5 deaths caused (12 total)". Worlds played before this update start from the deaths viewers caused.
- The Twitch chat connection is now encrypted (TLS). Before, your Twitch access token was sent in plain text when chat connected. Chat is also read and sent in the background now, so a bad connection can no longer freeze the game, and chat reconnects by itself when the connection drops (it used to stay dead until you logged in again). Chat commands are also recognised more strictly: a viewer typing certain words (like a message in capitals containing "PING") can no longer drop their own message or break the chat connection.
- Twitch chat no longer uses Twitch's old chat connection (IRC). Chat now comes in over the same connection as the redeems, and the mod's messages are sent through Twitch's chat API. The first login after this update asks for the new chat permissions once. A message Twitch doesn't post (too long, held back by AutoMod) is now written to the log with the reason. If Twitch stops only chat or only redeems for a login, the other keeps working, and you get a message saying which one stopped.
- **Bans now follow the viewer's Twitch account instead of their name.** A banned viewer who changes their Twitch name stays banned. A ban without a known account still works by name, and is linked to the account when the viewer chats or redeems, or at your next Twitch login.
- A ban now also covers chat: `!claim`, `!unclaim`, `!color` and the other chat commands do nothing for a banned viewer, their messages no longer show above creatures, and they are not offered creatures to claim. Creatures they already claimed stay theirs until the claim ends or you release it.
- You can now ban and unban viewers in the Viewers tab, with the "Banned" checkbox when you add or edit a viewer. You can't ban yourself. A banned viewer keeps their colors for when you unban them.
- **Viewers in the Viewers tab are now also linked to their Twitch account,** so they keep their colors when they change their Twitch name. The account is found when they chat or redeem, or at your next Twitch login. The new Status column shows who is banned, and a (!) for a viewer whose Twitch ID has not been recorded yet, which can be a typo in the name. It replaces the Effects column. Once the account is found, the name follows Twitch and can't be edited.
- Fixed creatures from a redeem not getting the viewer's color when the viewer has a display name in another script (e.g. Japanese or Korean).
- Bans are now saved with the viewers in `viewers.yaml`. An existing `banned.txt` is converted automatically and kept as `banned.txt.premigration.bak`. Fixed names with capitals in the file never matching, and logging out or quitting overwriting changes made to the file while playing.
- In a Shared Chat session, viewers from the other channels can no longer claim creatures or talk through yours; only your own chat counts.
- A viewer's message that contains "WBTI:" is no longer ignored.
- A creature from a redeem with viewer input now gets the viewer's last chat message even when their display name differs from their login name.
- The streamer now counts as a viewer: their own redeems show on the leaderboard with their points, and a death caused by one is credited to them. With two streamers in one world, a death caused by the other streamer's own redeem is credited to that streamer.
- Deaths are now only credited while you are logged in to Twitch.
- Redeems tested with the Test button or `WBTIUseRedeem` now come from you while you are logged in to Twitch: they count on the leaderboard at 0 points and a death they cause is credited to you. Logged out they still come from "WizshBone" and count nowhere.
- Removed the `WBTISetAlias` command.
- Logging in to Twitch no longer goes through the Twitch SDK. The mod now logs in itself with the same "authorize in your browser" page, so the first login after starting the game can no longer do nothing. The login is never saved: restarting the game always starts logged out. Logging out also ends the login on Twitch, Twitch is asked every hour whether the login still stands (disconnecting the app on twitch.tv logs you out within the hour), and the login now only asks for the permissions it uses (no bits and no subscriptions).
- The mod no longer includes the Twitch SDK or its native library (R66_core.dll), so nothing native is needed for Twitch anymore. The mod now also ships its debug file (WizshBoneTwitchIntegration.pdb).
- Removed the "Quick test redeem key" setting and the WBTISetQuickRedeem command. Redeems can still be tested with the Test button in the Redeems tab and the WBTIUseRedeem command.
- A redeem that fails because of an unexpected error is now refunded automatically, and the viewer is told in chat ("something went wrong!"). Before, it was left unresolved in the redeem history.
- Fixed number fields reading 1.5 as a different number when your PC uses a decimal comma. Both 1.5 and 1,5 now work.
- Added a Messages button to the window's top bar. It lists this session's messages: every notification, and every profile sync you sent or received. You can search the list and filter it by type (success, warnings, errors, profile syncs).
- Added a Stop button to the redeem history that stops a running Complete All or Refund All. Redeems that are already done stay completed or refunded, the rest keep waiting. Logging out of Twitch now stops it too; before, it kept running and Complete All and Refund All could stay disabled for minutes.
- The "Redeem history is getting full" warning now also shows in the window and under Messages. Before, it only showed in the middle of the screen, behind the window when that was open.
- Added loot crates: when more than 200 loose items lie on the ground around you, they are collected into floating crates with a purple glow to reduce lag. A crate can't be broken and disappears when it is empty. Items that dropped in the last 30 seconds and items players dropped or threw themselves or took off a stand stay on the ground. The numbers can be changed in the mod's config file, under "Loot crates". `WBTIRemoveLootCrates` removes nearby crates together with the loot in them; `WBTIRemoveAll` leaves them alone.

#### Profiles
- **Sync now asks first.** A synced profile is no longer written to the other players' games straight away. Each player gets a message ("Profile 'X' from Y is waiting - press F3"); opening the window shows who sent it and which redeems it adds and removes, with Accept, Decline and Later.
- The player who syncs sees a panel on the right side of the screen with every player it went to and their answer as it comes in (waiting, accepted, declined, failed, replaced by a newer sync, or left the game). Close it with its X; the sync's entry under Messages opens it again.
- Accepting a sync keeps your own settings: the whole Redeems section (enable on login, auto resolve, prefix, the three "reject when" settings), the discount, Chatting, Deaths, Status HUD and "Show safe zone message". A profile you didn't have yet is added as it was sent.
- Synced profiles are no longer read-only. You can edit, rename and sync them again like any other profile. Old synced profiles are unlocked automatically.
- The built-in profiles "Normal" and "Chatting only" can now be synced too. Reset still puts yours back to the original.
- Added backups: before a sync or an import replaces a profile, the version it replaces is kept. Each profile keeps its last 5, with the date and where the new version came from. The new Backups button in the Profiles tab lists them, with a Restore button for each. Backups stay on your PC: they are never synced, exported or copied. Your own edits don't make a backup.
- Before, a sync kept only one copy of the profile it replaced (`profile.yaml.bak`), and your next save overwrote it.

#### Twitch Ward
- Added a "Max Twitch Wards" setting (0 means unlimited). Once the limit is reached, placing another ward is blocked with a message. Existing wards are kept if you lower the limit. On a dedicated server a client only counts the wards near it, so it can place more than the limit there.
- Added a "Show safe zone message" setting (on by default) for the "Streamer is in a safe zone!" message.
- The placement ghost of the ward no longer acts as a safe zone while you are positioning it.
- The ward radius is now 1-100 m (was 3-1000). A ward saved with a larger radius uses 100 m.
- Using a ward now opens a settings panel with its radius and whether it pushes and burns creatures. Any player can change them, and every player sees the change.
- **Built things now keep the settings they were built with**, for every player: a ward's push and burn, whether a boat has a safe zone, and whether a boat, chest, portal or crop is indestructible. Before, every player's game used their own profile's settings, so players with different profiles saw a different world. The settings now only apply to things you build from then on. Things built before this update get the settings of the player whose game loads them first.
- You can now remove your own boats with the hammer, and crops that aren't fully grown with the cultivator (same remove button). Before, there was no way to get rid of an indestructible boat or crop. Boats from a redeem can't be removed with the hammer.
- With the cultivator, the crop you aim at now lights up blue when you can remove it. Building pieces no longer light up, as the cultivator can't remove those.
- An indestructible boat or crop now talks back when you hit it: a chat bubble tells you to use the hammer or the cultivator instead. Only you see it.
- **Only a Twitch Ward still pushes, burns and blocks creatures, arrows and hits.** The safe zone of a boat or trader now only stops redeems for the streamer, also on boats that are already built.
- A boat's safe zone now has the size of the area where the game counts you as on board. Before, it was stretched over the whole boat and reached past it.
- Boats that were built before the mod was installed can now have a safe zone too. Before, only boats built with the mod could.
- A creature burned by a ward now burns until it is dead, and every player sees the flames. Before, it could survive with a little health left, and the burn stopped when another player's game took the creature over or the area was unloaded.
- A ward with a large radius now also works when you are far away from the ward itself but still inside its zone.
- A ward that pushes creatures out now protects a player as soon as any part of their body is inside. It also stops arrows that were fired by a creature that has died since.
- A ward recipe that is wrong (a typo, or an item that doesn't exist) now gives the ward the default recipe, with a warning in the log that says what is wrong. Before, with a recipe that couldn't be read, the ward was missing from the game and built wards could be removed from the world.
- **Fixed the streamer staying "in a safe zone" after leaving it.** The mod now looks at where the streamer stands instead of keeping count of the zones they entered and left.
- Fixed redeems running while the streamer stood in a safe zone, after a setting was changed or another profile was selected there.
- A boat or trader whose safe zone is off no longer stops terrain edits and redeem spawns inside it.
- The Settings tab now pairs "Twitch Ward buildable" with "Max Twitch Wards" and "Twitch Ward recipe" with "Show safe zone message", and "Show death counter" with "Show top death causers".

#### Monsters
- "Mute idle sound" is now called "Mute sounds" and also mutes the creature's alert sound (like a roar when it notices you). Creatures in existing redeems that have it enabled will now be silent on alert too.
- Creatures from a redeem now carry their own settings. They look and behave the same for everyone with the mod, also without the redeem, and later changes to the redeem no longer change creatures that have already spawned. Existing creatures are converted when a player who has their redeem loads them, which sets their health to full one last time.
- Fixed creatures getting their level and full health back every time they were loaded. They now keep their health, and a custom max health survives a relog too.
- Creatures now keep the health/damage scaling and "Same faction" settings they spawned with, for everyone, so a creature no longer changes when another player's game takes control of it. Changing these settings or killing a boss only affects new creatures.
- Fixed creatures with the wrong settings after a relog when a redeem has the same creature twice, or has a "|" in its title.
- Fixed creatures from redeem showers losing their name and dropping items after a relog.
- Fixed `!heal` not working on creatures from redeem showers until they were reloaded.
- `WBTIRemoveCreatures` now only removes creatures spawned by a redeem. Before, it also removed wild creatures and tames that were claimed with `!claim` or `claim:`.
- **A creature from a redeem now always stays with the viewer who redeemed it**, until it dies or is removed. `!unclaim`, `WBTIUnclaim`, `unclaim:` and `claim:` do nothing on it. Before, a released one could be claimed by another viewer, and could then lose its redeem settings after a relog.
- Claims made with `!claim` or `claim:` now have their own saved data. Existing claims are converted automatically. Fixed a `|` in a `claim:` name breaking the claim after a relog (also for existing claims), and a `claim:` rename that could overwrite the settings of an older redeem creature.
- A claim now remembers the streamer by Twitch ID instead of name, so it keeps expiring and getting its number (`[2]`) after the streamer changes their Twitch name.
- Fixed `claim:` on a tame that was already claimed keeping the old claim: the old viewer could still `!unclaim` it and its chat was handled twice. Fixed `claim:` without a name leaving a broken claim behind. Fixed a claimed tame keeping the viewer's name when released after a relog, and a Rocky losing its name when released.
- Releasing a claim of a viewer with their own colour now plays the same effect as claiming. A Rocky now gets a small effect on claim and release too. Every player sees the effect once, at the moment the colour changes.
- Claims now work the same for every player: a claim, a release and the `[2]` numbers show up for everyone at the same moment, also for the player who made them, about a second after `!claim`, `claim:`, `!unclaim` or `unclaim:`. "Creature X is now claimed by Y!" is sent once the claim is saved, and not when someone else claimed the creature first.
- A tame claimed with `claim:` gets its own name back when the claim is released (e.g. "Bob"), whoever releases it. Before, it only came back when released by the player who claimed it, in the same session.
- `!claim` no longer claims a creature that finished taming after it was offered.
- The streamer is no longer offered creatures to claim, and `!claim` does nothing for them, also with free-for-all claiming. You no longer need to put yourself on the chatting black list for that; while you are on it, your own chat commands do not work.
- A claimed tame can no longer be renamed without `claim:`; release it with `unclaim:` first. Before, the new name showed while the creature stayed claimed, and was lost on release.
- With two streamers in one world, a `!claim` can no longer take a creature from another viewer: the first `!claim` wins. `claim:` can still take a claimed creature over.
- Only creatures spawned by a redeem count toward the max creature limit and the "spawned creatures" Detonate. Claimed wild creatures and tames no longer do.
- `claim:` on an object from a redeem that isn't a creature is now only a rename, for everyone.
- Removed the `WBTIClaim` command.
- Talking creatures no longer get the game's NPC talk component. Talk lines, the talk interval and talk on interact work as before, and the speech bubble is now at 2 m for every creature. A creature from a redeem or a claim no longer turns to face the player while standing still, and a creature from a redeem no longer says a line when it gets angry.
- **Claims and creatures from a redeem now follow the viewer's Twitch account instead of their name.** A viewer who changes their Twitch name keeps their claims and creatures: chat bubbles, `!heal`, `!unclaim` and `!unclaim 2` keep working. A claim shows the viewer's display name and follows it when they chat under a new one. Existing claims switch over the first time their viewer chats while the streamer who numbers them is logged in.
- A creature from a redeem now shows its viewer's chat also when their display name differs from their login name.
- `claim: name` is now only a claim when the name is a Twitch user, and the player who types it is logged in to Twitch. Otherwise it is a normal rename, and the creature's name is the text as typed ("claim: name"), so you can see the claim didn't work. If Twitch can't be reached, nothing changes and you are asked to try again.
- A viewer's colours are now saved on the creature, its claim and its ragdoll, so every player sees the same colours, also players who don't have that viewer in their viewers list. They come from the viewers list of the player who spawned or claimed the creature. Existing creatures and claims get the colours of the player whose game converts them.
- A viewer without a colour is no longer recoloured white. The viewer editor has a "No color" button to remove a viewer's colour. A viewer whose name has capitals in `viewers.yaml` now gets their colour too.
- Fixed released creatures with more than one material (like Bonemass or a Lox) losing part of their look, and starred creatures losing their star tint.
- Creatures summoned by a redeem's creature now follow the "ignore safe zone" setting of the redeem too.
- Fixed a viewer's chat message replacing the talk message of the redeem itself.
- Fixed the damage of creatures still being scaled with the "Health/damage scaling" setting off. A health or damage scale set on the creature itself replaces the general one, and only applies with the setting on.
- Fixed commandable creatures that were still following since they spawned, or since the "Come here" emote, no longer following after a relog. A creature also no longer starts following another player when that player's game loads it.
- The "Come here" and "No no no" emotes now only affect friendly creatures. "Come here" only works on commandable ones, and skips creatures that follow another player. "No no no" only stops creatures that follow you, also when you told them to by hand, and they stay at that spot.
- "Commandable" can now be turned off for friendly creatures that the game itself makes commandable, like wolves. Picking a creature sets it to what the game has for that creature. Existing redeems and creatures keep working as before: a friendly creature the game makes commandable gets "Commandable" turned on automatically (redeems when you first enter a world, creatures when they are converted).
- Creatures from a redeem are no longer removed by the game's rules for summoned creatures (staff limit, player offline or too far away), and don't count towards your staff limit.
- Fixed the creature picker showing the first creature (Abomination) for a new entry, or after a reset, without saving it.
- Fixed the same for the status effect picker. Picking the same status effect again now keeps the duration you set.
- Fixed a surprise chest's loot list still showing "New item" after the first item was filled in.

#### Redeems
- "Ignore safezone" now also works for Flashbang, terrain edits and everything that spawns things around the streamer (meteors, smites, doors, ...). Before, those were accepted inside a safe zone but did nothing.
- A terrain edit that would reach into a safe zone is now refunded. Before, it did nothing and the points were spent. The slightly larger area that is put back when the edit ends counts too.
- Detonate now skips everything whose explosion would reach into a safe zone, unless "Ignore safezone" is on for that redeem.
- Fixed Flashbang doing nothing anymore until you reloaded the world, after one was redeemed shortly after you died. An error in a Detonate can no longer block the ones after it either.
- A Flashbang or Detonate now counts as completed when it goes off, not when it is redeemed. One that can't go off when its turn comes (you are respawning, or for a Flashbang teleporting or inside a safe zone) is refunded. Before, the points were spent.
- A Flashbang that is still fading out is now always cleared when you respawn. Before, the last few seconds of it could stay on screen.
- Fixed redeems that spawn things around the streamer (meteors, smites, ...) leaving an invisible object behind when they were rejected or stopped by a safe zone.
- Traps, shower objects, explosions, the fires they light and pieces placed by a redeem now keep their own settings. They deal the same damage for every player, also for players without the redeem and after the redeem is edited or deleted, and a piece with "Allow drops" off drops nothing for anyone. A redeem title with a `|` in it no longer makes them lose their settings after a relog.
- Damage based on max health and armor is now worked out once, when the object spawns, from the streamer's stats at that moment. Before, every player's game worked it out from its own player, and it could be skipped after a relog. With only chop or pickaxe damage (or none) there is nothing to scale: the damage is now used as it is, with a warning in the log, instead of becoming invalid.
- Timers of redeem objects (boats, traps, pieces, falling objects, weather zones, mist, time stop zones and timed terrain edits) now count in world time, which is the same for every player. Every player sees the same time left, and only one game removes the object. Before, each game counted from the spawner's PC clock, so a player in another time zone could make an object disappear at once. Sleeping now skips the timer ahead, and timers stand still while the game is paused in single player.
- The despawn effect of a timed redeem object now also plays after a relog.
- Redeem objects whose time ran out while you were away (after dying, for example) are now removed as soon as they load, at any simulation distance. Before, they stayed until you were within about 96 meters, and could cause a lot of lag until then. They still drop their materials when "Allow drops" is on.
- When many redeem objects run out at the same time, they are now removed a few per frame, boats first, instead of all at once.
- Traps from a redeem now break when their time runs out if the redeem has "Break on destroy" on, and drop their materials if "Allow drops" is on too. Before, they always just disappeared.
- Windmills from a redeem now stop turning when you are more than about 96 meters away, and their grindstone no longer turns.
- Logs, boats, windmills, drawbridges and traps from a redeem no longer damage other redeem objects (doors, windmills, traps, logs and boats), which saves a lot of performance when there are many close together. They still hit players, creatures and everything that isn't from a redeem.
- Traps from a redeem are no longer set off by logs, boats and windmills from a redeem, only by players and creatures.
- Redeem boats that lie upside down on land now take damage and break, like normal boats. Before, they stayed until their time was up.
- The sail and ropes of a redeem boat on land no longer move while nobody is at the helm, and its splashes, wake and water sounds stop, which saves performance with many boats. They come back in the water or when someone takes the helm.
- The puff of smoke when a redeem object appears or disappears is no longer hidden under the ground, like it was for windmills. Logs now disappear with the same small puff as other redeem objects.
- Only the newest weather zone is kept, for every player, also after a relog and when several streamers share a world. Before, every second replacement failed and a relog forgot the active zone, so weather zones stacked up.
- A weather redeem with an empty weather list now gives clear weather without writing "Clear" into the redeem.
- Weather zones from an older version, which lost their weather on a relog and did nothing anymore, are removed when they load.
- A time stop now also pauses an object's timer for players who load it later, and the pause holds when the player whose game controls the object leaves.
- A time stop now pauses the timer of every redeem object inside it. Before, only objects it froze were paused, so the boat you were steering, weather zones, mist, traps and pieces kept counting down.
- Traps no longer fire inside a time stop. Whoever is still standing on one when the time stop ends sets it off then.
- A redeem boat that runs out while another player's game controls it now credits a drowning to its redeemer too.
- Falling objects from a shower (like logs) now deal the redeem's damage on their first real impact, scaled by how fast they hit (full damage from 30 m/s). After that first impact they act like a normal object of their kind, also after a relog and for every player. Before, their damage dropped after a fixed 2.5 seconds, a relog gave them their full damage back, and they could no longer hurt players.
- Added the "Slippery Ground" status effect (pick it in a Status Effect redeem): the streamer slides on any terrain like on the Deep North ice sheets for the effect's duration. Boats and building floors keep their normal grip, and ice shoes still prevent sliding.
- Added the `WBTIRemoveTimeStop` console command to remove Twitch time stop zones and unfreeze what they froze.
- The remove commands with a radius now all use 100 meters by default (was 30 meters for creatures, boats, chests, doors, traps, windmills and logs).
- The remove commands now find every redeem object by its position within the radius, whatever its collider or layer. Before, an object counted as soon as any of its colliders touched the radius (so a big boat could be removed while its centre was further away), and an object on an unexpected layer was never found.
- Added the `WBTIRemoveAll` console command to remove everything from redeems within the radius at once, creatures included. Weather and time stop zones are removed at any distance. It also undoes terrain edits. Dropped items stay.
- `WBTIRemoveLogs` no longer removes boats from a redeem; use `WBTIRemoveBoats` for those.
- Added the `WBTIRemoveTerrainEdit` console command to undo Twitch terrain edits and restore the original terrain. Permanent terrain edits (no duration) can now be undone too, but only edits made from this version on. Timed terrain edits now also reset their whole area for Rectangle and Chevron shapes.
- Fixed redeems showing up on Twitch but not being handled in the game after a Twitch session dropped. The connection for redemptions is now closed on every logout (including a lost game-server connection) and opened fresh on login, so logging out and back in fixes it.
- Redeems can no longer be enabled while you are logged out of Twitch, or before your Twitch account info has loaded. The Home tab shows a message instead. This also makes sure the check against Twitch's 50 reward limit is never skipped.
- The Home tab and the HUD now show redeems as disabled after you log out of Twitch yourself, so they no longer say enabled when nothing is on Twitch.
- Editing a redeem (name, description, points, cooldown, limits), changing the redeem prefix or changing the discount no longer deletes and re-creates its channel point reward on Twitch. The reward is edited in place and keeps its Twitch ID, so redemptions that are still pending on it can still be completed or refunded. Disabling a redeem (or a global key locking it) still removes its reward from Twitch, and enabling it again creates a new one.
- A redeem that costs 0 points is now sent to Twitch as 1 point, since Twitch's minimum is 1.
- When your redeems plus your other Twitch rewards would go over Twitch's limit of 50 (for example after a boss kill unlocks more redeems), nothing is changed on Twitch and a red "Redeems need fixing!" message stays on screen (above the safe zone one, if both apply) until you have fixed it. The Redeems tab shows how many slots you are short and a Retry button, to push again once you have freed up slots.
- The Twitch slots counter in the Redeems tab now warns (orange) when a condition you haven't reached yet would take you to 40 or more slots, and shows it in red when it would go over the limit. Each condition counts the ones before it as reached too, the way a playthrough reaches them. Its tooltip shows the slots at the next 3 conditions that change them, with what each one adds and the change from now, e.g. "35 / 50 (+2 / +5)".
- Added a Details button next to the Twitch slots counter. It opens a window with the slots in use now and at every condition you haven't reached yet that changes them, with a bar of the slots now and a bar per condition.
- Changes to the rewards on Twitch are now made one at a time. Several quick changes (for example disabling a few redeems in a row) are combined into one update, and changing the redeem prefix updates the rewards a moment after you stop typing, keeping their Twitch IDs.
- Every redeem now has a hidden, permanent `id` in `profile.yaml` (added automatically, written the next time the profile is saved). A redeem is linked to its reward on Twitch by that id, so renaming it or changing the prefix cannot split it from its reward, and a redemption is matched to its redeem by the reward even while Twitch still shows an old title. Copies of a redeem get an id of their own.
- The title of a redeem is now limited to 38 characters and its description to 200, so what is on Twitch always matches what you typed (Twitch cuts titles at 45 characters, and the longest prefix takes 7 of them). A longer title of an existing redeem is shortened when you open it in the editor.
- Two redeems can no longer have titles that only differ in capitals, like "Rain" and "rain". A redeem that is left out of the update because its title is empty or a duplicate is now reported with an error. Redemptions are also matched to their redeem ignoring capitals.
- Logging out or quitting the game now waits until your redeems are removed from Twitch. If some cannot be removed (for example without a connection) a dialog lets you retry or continue anyway; anything left is cleaned up the next time you enable redeems.
- The safe zone message and the new "Redeems need fixing!" message share one on-screen label and are shown together, most important first. The Twitch slots tooltip shows "Log in" instead of an unknown count while you are logged out.
- Redeems are now received through our own connection to Twitch instead of the Twitch SDK. If the connection drops it reconnects by itself, and redeems that were made in the meantime are picked up when it is back.
- Completing or refunding a redeem (also automatically) now only shows as done after Twitch has accepted it. Before, a refund that did not get through still showed as refunded while the viewer kept the points. When Twitch does not accept it (for example without a connection) the redeem stays in the history, with a message, so you can try again. Automatic completes and refunds are tried a second time after a few seconds, and a redeem that still failed keeps counting as waiting in the logout and disable warnings, also when auto-resolve is on. The chat message that tells a viewer their redeem was refunded is now sent after Twitch has done the refund; if the refund fails, chat says the streamer will refund it by hand.
- The "Reject when paused" setting is now called "Reject when in menus" and also rejects (and refunds) redeems while the WizshBone window is open, not only while the game is paused or the game menu is open. It was never covered before, because that window does not pause the game.
- Surprise chests now carry their own settings and loot. Everyone with the mod can open them, also without the redeem, and later changes to the redeem no longer change a chest that has already spawned. The loot is picked when the chest spawns, so reloading the world can't change it. A creature that is at its Max spawned limit when its turn comes is skipped.
- Fixed surprise chests that could stay in the world forever after a relog, or when the player who opened them left. The chest now continues where it was, and old chests that are stuck open disappear by themselves.
- Creatures from a surprise chest now follow the "ignore safe zone" setting of the redeem.
- A surprise chest that has nothing to spawn is now refunded before its announcement is shown, and one that is about to spawn while the streamer is respawning is refunded too.
- Fixed the opening effect of a surprise chest never disappearing, with an extra copy for every player nearby. It also no longer plays again for a chest that was already open when it loaded.
- **Boss and creature kills now count per player.** The conditions that add a redeem to Twitch or remove it, and that decide whether a creature in a redeem, chest or creature group spawns, now use your own character's kills: a kill counts for everyone who hit the creature. With several streamers in one world, one streamer's boss kill no longer unlocks redeems for the others. The boss scaling of creature health and damage follows the same kills. The new "Per-player boss kills" setting in the Redeems section of the Settings tab (on by default) switches back to the world's kills, shared by every player. It is your own setting: a profile sync keeps yours.
- Added conditions for metals: Found Bronze, Found Iron, Found Silver, Found Black metal, Found Refined eitr, Found Flametal and Found Blood gold. They count once your character has picked one up, always per player.
- Your redeems on Twitch now update as soon as you meet a condition (a kill or a picked-up metal), or the setting changes. Removing a world key now updates them too; before, only adding one did.
- A boss spawned by a redeem never counts for a boss condition, just as it never counted for the world's kills. A wild creature claimed by a viewer, or a renamed creature from a redeem, now counts as the creature itself instead of under the viewer's name.
- A surprise chest's loot creatures and a creature's boss scaling now use the progress of the player whose redeem spawned them, also when another player's game hands out the loot or controls the creature. A chest's loot conditions are checked against the progress at the moment the chest spawned.
- In `profile.yaml`, `globalKeyAdd` and `globalKeyRemove` are now called `unlockCondition` and `lockCondition`. Profiles are converted automatically when they are read; a value that isn't a known condition is removed, with a warning in the log.
- Removed the conditions "Killed a Bat", "Killed a Troll" and "Killed a Surtling". A redeem or creature that used one has it removed when its profile is converted, with a warning in the log.
- Added the `WBTIClearPlayerProgress` console command, for testing: it removes the kills and found metals the conditions use from your current character. It changes the character itself, so don't use it on a character you play with.

### 1.0.2
---
#### General
- Fixed the login flow (single authorize).
- Fixed the session-expiry warning at the 15, 10, 5 and 1 minute login checks. Once expired, you are logged out and the redeems are removed from Twitch.
- Added a first version of leaderboards: tracks viewers, points, redeem count, favorite redeems, previous names and caused deaths.
- Added a card on the Home tab to rebind the key that opens the main window, with a Reset button.
- Creating a profile can now start empty or based on another profile.
- Fixed a bug where scrolling zoomed the camera while the UI was open.
- Fixed a bug that could leave toasts stuck forever, and added a Clear Toasts button in the Help tab.
- Added built-in profiles "Normal" and "Chatting only". They always exist (they are re-created if missing) and can't be deleted, renamed or synced, but a Reset button puts one back to its original redeems and settings. An existing profile of one of these names is renamed to "name (old)" instead of being overwritten. "Normal" replaces the old "Default" profile, which is kept as a regular profile if you already have it.

#### Redeems
- Fixed the "Enable redeems" and "Chatting" cards on the Home tab not updating live (when redeems are enabled on login).
- New toggleable settings to enable/disable auto reject and refund redeems while the game is paused or a menu is open, while the streamer is sleeping, or while teleporting (all on by default).
- A redeem that arrives while the streamer isn't in the world (dead, respawning or loading) is now refunded instead of being lost.
- Redeems that are not in the active profile are no longer discarded: they stay unresolved in the Redeem history, shown in red as "Unknown: title", and bulk Complete/Refund skips them.
- The Redeem history now holds 1000 entries (was 500), warns when 750 unresolved redeems are pending, and drops the oldest resolved entry first so pending redeems are kept.
- Disabled redeems are no longer sent to Twitch, so they don't use up one of its 50 channel point reward slots.
- The Redeems tab now shows how many Twitch reward slots you use, including rewards on Twitch at that moment. Redeems are not pushed (and an error is shown) when they would go over Twitch's limit of 50, and Twitch rejections are now reported.
- The Redeems tab's "Test" button is now called "Trigger", with a clearer tooltip.

#### Monsters
- Fixed recolors deviating from the entered HEX value.
- Rockies can now be claimed with `claim:`, can talk and can be recolored.
- Added a second (emission) color for recolors! Now you can recolor the skin and glowing parts separately!
- Added recolors for the new Skeletons, Bat, Writhan and up to Ashlands. Also the bosses from Eikthyr up to The Queen can now be recolored!
- Fixed starred creatures (e.g. one-star deer, starred wolves) not showing their recolor on the skin.
- The color picker applies on change, accepts paste and strips a leading `#`. Click a color in the Viewer list to copy its hex code.
- Resized creatures now scale their attack reach, hitbox and AI attack range with their size. Covers melee swings, area attacks (stomps and slams) and where projectiles spawn.
- Death effects of resized creatures (ragdolls etc.) now spawn at the creature's size, and recolored creatures leave a recolored ragdoll.
- Gear held or worn by resized creatures now scales with them.
- MANY new creature form fields! Some are experimental and might not work as intended, like setting equipment, but I do encourage you to experiment and report any feedback!

#### Surprise chest redeem
- "Stack size" is now "Amount" (existing profiles are migrated automatically), limited to the item's max stack size.
- Quality is limited to 1-10 and can go above the item's normal max quality, like extra Refinement Forge levels.
- Items now spawn with full durability for their quality.
- A redeem is now refunded if the dungeon filter and the Max spawned limits leave nothing the chest can spawn.

#### Weather redeem
- Added the `WBTIRemoveWeather` console command to remove Twitch weather zones and restore normal weather.
- New "Cycle weathers" option steps through the chosen weathers in order, with a "Time per weather" setting, instead of picking one at random.
- New "Follow player" option makes the weather zone follow the redeemer.
- New "Frost resistance" option protects anyone standing in the zone from cold weather damage (e.g. while cycling through snow).
- Weather zones now sync to other players in multiplayer (weather, force flag and size are replicated).

#### Flashbang redeem
- Flashbang: nearby players are flashed too when the streamer throws one, using their own Flashbang redeem settings.

#### Status effect redeem
- Grow/shrink player resizes are now visible to other players in multiplayer. Fixed swim/wade speed and interact distances for resized players.

#### Safezones
- New "Twitch Ward buildable" setting: turn it off to hide the ward from the Hammer build menu.
- Safezones: spawned creatures are pushed out harder, no longer pick destinations inside a zone, and, while monsters are pushed away, their projectiles and hits can no longer enter or hit players inside a zone.
- Fixed the ward's burn leaving spawned creatures with a little health left.
- Safezone radius changes now sync to all players, and the radius is limited to 3-1000.

#### HUD
- Restored the missing HUD section in Settings.
- Status HUD now defaults to below the minimap.
- Status HUD now shows the configured key for opening the main UI.
- Status HUD now shows "Twitch:" and "Live:" labels, each with a green/red status dot.
---

### 1.0.1
- Clamped number settings.
- Removed leftover debug log messages, including chat message logging.

### 1.0.0
- Initial release.
