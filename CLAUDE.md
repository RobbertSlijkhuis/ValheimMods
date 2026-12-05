# Valheim modding

Jötunn/BepInEx mods for Valheim (.NET 4.8). Each mod lives in its own subfolder.

## Build and deploy

- Do not build or run projects, and do not copy or deploy DLLs. No build step is needed from Claude — the user builds and tests in-game. Also because a build copies the DLL into the game's `BepInEx\plugins` folder and the Unity project's `Assets/Assemblies`.

## Where logic belongs

- `harmony/` classes contain **only** Harmony patch methods (the `[HarmonyPrefix]`/`[HarmonyPostfix]`/`[HarmonyPatch]` methods themselves). State and logic a patch depends on (e.g. "is the player currently frozen") go in the corresponding `helpers/` class, or in the `components/` class it is about, exposed via a small public property/method the patch reads or calls.
- Most game-effect logic belongs in `helpers/`; use a `components/` `MonoBehaviour` when the logic needs to live on a GameObject (e.g. Unity lifecycle callbacks, per-instance state on a spawned prefab).

## Debugging

Use `Jotunn.Logger` (or BepInEx `Logger`) for debug output — prefer `LogWarning` so messages stand out in the BepInEx console/log without being noise-level info. Do not use `Debug.Log` directly. Start each message with the mod's tag in brackets, e.g. `[WBTI]` for WizshBoneTwitchIntegration. For another mod, use the tag its existing log lines use; if it has none, ask.

```csharp
Jotunn.Logger.LogWarning($"[WBTI] SomeThing: {value}");
```

## Verifying Valheim behavior

Verify any Valheim behavior a change, plan step or claim relies on in the real game code, rather than relying on what you think it does. See `Environment.props` in the mod's folder for the Valheim install path. `valheim_Data/Managed/assembly_valheim.dll` is the main game assembly and can be decompiled (e.g. with `ilspycmd`) to confirm method/field behavior.

Our own prefab contents (components, colliders, layers, children) are in each mod's Unity project, `<Mod>Unity/Assets/**/*.prefab`, and can be read directly. Vanilla prefabs are not in the repo or the DLL; ask the user to check those in-game.

## Deprecated mods

- `MagicExtended` is deprecated and kept only for looking up old code. Do not propose refactors, cleanups or fixes there unless explicitly asked; treat it as read-only reference.
- `ModularMagic_Utilities` (MMU) is deprecated and unused. Never edit it, and never propose edits, cleanups or removals there. Its spell books and lanterns have been migrated into `ModularMagic_Armors` as `MMA_` items (MMU and MMA items are not meant to coexist); read MMU only to look up old code.
