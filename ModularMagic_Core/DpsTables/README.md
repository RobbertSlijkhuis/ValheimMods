# DPS tables

`index.html` compares the damage of the weapons that register with ModularMagic_Core: the Fire, Ice, Lightning and Earth staffs and the Blood Magic scythes. Open it in a browser (no server or internet needed).

- Pick the weapons to compare, set the quality, the skill level and the number of active apparitions at the top.
- Every weapon row has one rune select per slot. A select only offers what the rune table accepts: runes the mod allows, levels the weapon tier allows (the required tier of a rune level must not be above the tier of the weapon), and one rune per type (for example one secondary attack, one main attack rune).
- Every value that is a config entry in the game can be edited in the Config section. Edited values are outlined; the selection, the runes and the edited values are kept in the browser (localStorage).
- The page explains its formulas at the bottom.

## Applying your changes to the game

"Apply changes to the game config…" writes the values you changed on the page into the mods' config files (`DeathWizsh.<mod>.cfg`). A browser page can not write files, so a small local server does it:

```
node ModularMagic_Core/DpsTables/serve.mjs ["<profile>\BepInEx\config"]
```

- Without a folder it uses the Gale profile "Magic": `%APPDATA%\com.kesomannen.gale\valheim\profiles\Magic\BepInEx\config`. Stop it with Ctrl+C.
- Keep using the page as a file (your edits stay, they are stored per page address); it calls the server on `http://127.0.0.1:5174`. The server also serves the page on that address.
- The page shows every entry that will change (old → new) and asks before writing. Only those lines change; the rest of each file stays as it is.
- **Close Valheim first, or restart it after applying.** The mods do not read their config file again while the game runs, so the new values only take effect after a restart. BepInEx keeps the config in memory and rewrites the whole file from it when a setting of that file changes (`ConfigFile.Save` on `OnSettingChanged`), so changing a setting of that mod in-game before the restart overwrites the applied values.
- Only values that are game config entries are written. The animation times, the damage over time values, the replays and the projectile/creature counts of attacks without a spawn entry are page settings and are left out. An entry the game has not written to the file yet (a new entry, before the game ran once) is reported and skipped.
- Where each value goes is worked out by `generate.mjs` (`configTargets`). The server only listens on this PC, only accepts calls with the page's header, and only edits the config files of the mods on the page.

## Regenerating the data

The data block in `index.html` (between `<!-- DATA:BEGIN -->` and `<!-- DATA:END -->`) is written by `generate.mjs`. Run it after a default changed in the code or a prefab:

```
node ModularMagic_Core/DpsTables/generate.mjs
```

It needs Node 18 or newer and nothing else. It prints the weapons it found and a warning for every value it could not read; it never guesses a value. The warnings are also shown at the top of the page.

## What is read from where

| Data | Source |
| --- | --- |
| Runes: id, type, tiers per level | `ModularMagic_Core/ModularMagic_Core/data/Rune*Data.cs`, `types/RuneId.cs` |
| Rune values (Eitr Cost, Attack Speed, ...) and which entries a mod binds | `configs/ImbuementConfig.cs`, `models/options/ImbuementConfigOptions.cs`, the mod's `new ImbuementConfigOptions() { ... }` |
| Weapons, slots and tier | `definition.AddStaff(prefab, config, slots, tier)` in the mod's main `.cs` |
| Allowed runes | `AllowedRunes` in the mod's `*ImbuementHelper.cs`, or the `runes` list in `ModularMagic_BloodMagic.cs` |
| Damage type runes, Cone, Greatsword, secondary attacks | the `StaffDefinition` initialiser, `AddMainAttackAnimation`, `AddSecondaryAttack` |
| Weapon stats | the mod's `StaffConfigOptions` initialisers in `PluginConfig.cs`; a value without a config entry comes from the prefab |
| Damage per level for fire, frost and lightning, skill, attack animation, chain, bursts | the weapon prefab in the mod's Unity project (`m_shared`, `m_attack`) |
| Cone and secondary attack values | `MainAttackConfigOptions` / `SecondaryAttackConfigOptions` initialisers, on top of the defaults of those classes |
| Damage conversions (Cone, Earth Nova, Earth boulders) | `DamageConversionHelper.SetDamageConversion(...)` calls, the `BoulderConversion` array |
| Damage types of the Rain projectiles | `OnProjectileSpawned` in the mod's `*ImbuementHelper.cs` |
| Apparitions, Nova explosion, Soul Reaper, exhaustion | the `Config.Bind(...)` entries in `ModularMagic_BloodMagic/Configs/PluginConfig.cs` |

## Placeholders and limits

- **Animation times** are not in the game code. They were measured in-game on 2026-11-15, without the Attack Speed rune, and are set in `MEASURED_SECONDS` in `generate.mjs`: `staff_fireball` 0.82 s per cast (the average of its two alternating casts), `battleaxe_attack` 3.36 s and `greatsword` 3.04 s per whole 3-hit chain. An animation without a measured time gets a 1 s placeholder and a warning. They can be changed on the page.
- The skill factor is the average of the game's random roll (`Skills.GetRandomSkillFactor`). One skill level is used for all weapons. The skill also lowers every eitr and stamina cost by up to a third (`Attack.GetAttackEitr`, `GetAttackStamina`).
- **Max eitr and max stamina** are inputs on the page (default 100 and 150): they depend on food and gear. Eitr and stamina do not regenerate while attacking, so "Damage per full bar" is what you deal holding the attack until the first bar runs out. The eitr a scythe uses for its charging hit is not counted, the scythes run on stamina here.
- Not counted: area hits on several targets, backstab, resistances, poison being a damage over time, and the Blood Magic skill factor of the apparitions. The Accuracy, Range, Legion and Utility runes take up a slot but do not change the numbers (Legion does raise the apparition limit shown).
- **Distance to target** is an input on the page (default 15 m). The flight time of a projectile uses its speed (config, plus the Projectile Speed rune) and the gravity of its projectile prefab, which the generator finds through the `.meta` guid of the attack's projectile. The flight time is shown for information, it does not change the DPS or the damage per full bar. The time between pressing the button and the projectile leaving the staff is not included.
