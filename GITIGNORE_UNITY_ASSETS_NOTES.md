# .gitignore: Unity `Assets` folders are not tracked

> **Status (2026-12-27):** left as is, to look at later. The fix was tried for all mods and undone the same day, because it brought over 9,000 files (about 3.3 GB) into view at once.

## The problem

The root `.gitignore` has two lines per Unity project, meant to ignore everything except `Assets`:

```
ArmorStandPoses/ArmorStandPosesUnity/
!ArmorStandPoses/ArmorStandPosesUnity/Assets/
```

The second line does nothing. Git can't bring back a subfolder when the folder above it is ignored itself. So every **new** file in `Assets` (prefab, material, texture) is ignored without any message.

- Files that are already tracked stay tracked, and changes to them are still seen.
- A new file only gets into git with `git add -f <file>`.
- So part of our own work exists only on this PC, not in git: for example 524 files (165 MB) in `WizshBoneTwitchIntegrationUnity/Assets/Custom`.

Checked with `git check-ignore -v --no-index <path>` for ArmorStandPoses and WizshBoneTwitchIntegration.

## The fix for the rule itself

Ignore the contents of the folder instead of the folder, with `/*`:

```
ArmorStandPoses/ArmorStandPosesUnity/*
!ArmorStandPoses/ArmorStandPosesUnity/Assets/
```

This works: new files in `Assets` are seen, and `ProjectSettings` and `Packages` stay ignored.

## What has to be solved along with it

1. **Third-party packs.** Most of the size. Check for each whether its license allows putting it in this repo.

   | Folder | Files | MB |
   |---|---|---|
   | `ModularMagic_BloodMagicUnity/Assets/Blink` | 4691 | 1803 |
   | `WizshBoneTwitchIntegrationUnity/Assets/StylizedBackpacks` | 111 | 402 |
   | `ModularMagic_Core_Unity/Assets/Staff_Package_Stylized` | 260 | 360 |
   | `ModularMagic_Core_Unity/Assets/Blink` | 133 | 136 |
   | `ModularMagic_Armors_Unity6/Assets/Armor sets FBX` | 722 | 102 |
   | `ModularMagic_EarthStaffs_Unity/Assets/Hovl Studio` | 164 | 70 |
   | `WizshBoneTwitchIntegrationUnity/Assets/Props_3D` | 185 | 40 |

2. **DLLs.** BepInEx, Jotunn, game and our own built DLLs in `Assets/Assemblies` or `Assets/Plugins` of ModularMagic_Armors, ModularMagic_IceStaffs, ModularMagic_Utilities and WizshBoneTwitchIntegration. Also `MagicaClothV2.dll` in ModularMagic_Armors. These need their own ignore lines.
3. **`.meta` files.** The root `.gitignore` ignores `*.meta`. Unity keeps each asset's ID in its `.meta`, and prefabs refer to other assets by that ID, so assets restored from git without them lose their references. Some Unity projects (ArmorStandPoses, ModularMagic_BloodMagic) have their own `.gitignore` that allows them again. WizshBoneTwitchIntegration and ModularMagic_Armors have no `.meta` file in git at all.
4. **A typo.** The line for ModularMagic_Core says `!ModularMagic_Cpre/...`. Without correcting it, the fix doesn't work for that mod.

## Options

| Option | Cost |
|---|---|
| **A. Leave it as is** (current) | Nothing to do now. New assets are silently not in git, so they have no backup or history there, unless added with `git add -f`. |
| **B. `/*` for all mods at once** | Small edit, but everything above shows up as untracked together. One "add all" puts the packs and DLLs in git, and once pushed they are hard to remove from the history. This happened on the try: 1,806 ModularMagic_Armors files ended up staged. |
| **C. `/*` per mod, with ignore lines for its packs and DLLs, and `.meta` allowed** | Some work per mod, but each step is small and easy to check. ArmorStandPoses is the easiest start: its only ignored folder in `Assets` is `Assemblies`. |
| **D. Track only `Assets/Custom`** | Fewest ignore lines: packs and DLLs outside `Custom` stay ignored without naming them. But our own files outside `Custom` are missed, and some projects have those. |

**Why A for now:** B was tried and showed too much at once, and C needs a decision per pack and per mod. C looks like the best one to pick up later, starting with ArmorStandPoses and WizshBoneTwitchIntegration.

## When picking this up

1. Check that nothing is staged before changing `.gitignore`: `git status --short`.
2. Change one mod, then look at what appears: `git ls-files --others --exclude-standard -- <mod>`.
3. Don't use "add all" in an editor or git client until the packs and DLLs of that mod are ignored.
