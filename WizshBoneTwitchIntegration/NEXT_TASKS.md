# Next tasks (from the CLAUDE.md review, 2026-12-05)

Verify the facts below against the code first, then write a plan, and do not edit anything before the user approves the plan. Delete this file once the task is done. (Task 1, `fx_blobLava_explosion` created once per player, is done: see `TIMESTOP_TODO.md` issue 6.)

## Task 2: scenario test commands with their own result file

Goal: fewer manual tests. Claude writes a scenario command together with new code; the user builds and types one command per game; Claude reads the result file.

- What exists: `helpers/TestRedeemEventHelper.Create(redeem, cost)` builds a fake redeem event that goes through the real `TwitchCustomRewards.HandleRedeem` path (`commands/TestCommand.cs` already fires redeems with it). `commands/SelfTestReport` gives `Check(...)` pass/fail lines, but only writes to the BepInEx log.
- What to add: scenario commands (e.g. `WBTIScenario <name>`) that set up a situation, fire a redeem, wait in a coroutine, then check the world state (spawned with `IsRedeemSpawn`, ZDO fields set, components enabled/disabled, object gone after its duration, number of copies of an object).
- Results go to their own file per game, e.g. `selftest/<player name>-<scenario>.log` in the mod's config folder, with what was done, what was checked, PASS/FAIL and the actual values. PASS/FAIL is also echoed to the BepInEx log.
- Multiplayer: the user runs a dedicated server and two clients, each from a separate Valheim install, so each game writes its own file. Claude needs the three install paths and the user's permission to read them (the files are outside the repo; also check the VirtualStore copy, see `ConfigPathHelper`).
- Limits: a script can't judge how something looks or sounds; the user still checks that.
- Afterwards: update the Testing section of `WizshBoneTwitchIntegration/CLAUDE.md`.
