using Jotunn.Entities;
using System;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// Temporary, for the fix of the creature size at level 2 and up: logs every creature and ragdoll prefab with a
    /// LevelEffects, the object it is on (its star scale replaces that object's own scale) and its star scales. Only
    /// reads the prefabs. Remove once the fix is in.
    /// </summary>
    internal class TestLevelEffectsCommand : ConsoleCommand
    {
        public override string Name => "WBTITestLevelEffects";

        public override string Help => "Log which object LevelEffects is on, and its star scales, for every creature and ragdoll prefab (temporary, test only)";

        public override void Run(string[] args)
        {
            try
            {
                if (ZNetScene.instance == null)
                {
                    Jotunn.Logger.LogWarning("[WBTI] WBTITestLevelEffects needs a loaded world.");
                    return;
                }

                int onRoot = 0;
                int onChild = 0;
                int without = 0;

                foreach (string name in ZNetScene.instance.GetPrefabNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                {
                    GameObject prefab = ZNetScene.instance.GetPrefab(name);

                    if (prefab == null)
                        continue;

                    bool isRagdoll = prefab.GetComponent<Ragdoll>() != null;

                    if (!isRagdoll && prefab.GetComponent<Character>() == null)
                        continue;

                    string kind = isRagdoll ? "ragdoll" : "creature";
                    LevelEffects[] found = prefab.GetComponentsInChildren<LevelEffects>(true);

                    if (found.Length == 0)
                    {
                        without++;
                        continue;
                    }

                    foreach (LevelEffects levelEffects in found)
                    {
                        bool isOnRoot = levelEffects.transform == prefab.transform;

                        if (isOnRoot)
                            onRoot++;
                        else
                            onChild++;

                        // From level 2 up. On Visual, the mod itself adds copies of level 3 for the levels after it
                        // (AddPersistentComponents).
                        string starScales = string.Join(" ", levelEffects.m_levelSetups.Select(setup => Format(setup.m_scale)));

                        Jotunn.Logger.LogWarning($"[WBTI] LevelEffects {kind} {name}: on {(isOnRoot ? "ROOT" : GetPath(levelEffects.transform, prefab.transform))}, "
                            + $"root scale {Format(prefab.transform.localScale.x)}, own scale {Format(levelEffects.transform.localScale.x)}, "
                            + $"star scales [{starScales}]");
                    }
                }

                Jotunn.Logger.LogWarning($"[WBTI] LevelEffects: {onRoot} on the root, {onChild} on a child, {without} creatures and ragdolls without one.");
            }
            catch (Exception error)
            {
                Jotunn.Logger.LogError(error);
            }
        }

        // The object's path below the root, e.g. "Visual/Body".
        private static string GetPath(Transform transform, Transform root)
        {
            string path = transform.name;

            for (Transform parent = transform.parent; parent != null && parent != root; parent = parent.parent)
                path = parent.name + "/" + path;

            return path;
        }

        private static string Format(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
