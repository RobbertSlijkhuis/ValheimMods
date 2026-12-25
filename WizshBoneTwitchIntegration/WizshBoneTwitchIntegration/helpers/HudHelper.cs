using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal class HudHelper
    {
        /// <summary>
        /// True once the local player has spawned in this game session - set by the
        /// Player.OnSpawned patch (harmony/HudPatchesWBTI.cs) and cleared again by
        /// WizshBoneGUI.OnDestroy when the session ends. Unlike Player.m_localPlayer it stays true
        /// through death and respawn, so the status panel doesn't disappear with the player object.
        /// </summary>
        public static bool PlayerHasSpawned { get; private set; }

        public static void MarkPlayerSpawned() => PlayerHasSpawned = true;

        public static void ResetPlayerSpawned() => PlayerHasSpawned = false;

        /// <summary>
        /// Adds the extra level stars (level_custom_2 .. level_custom_11) and <see cref="TwitchHudLevelStars"/> to the
        /// enemy HUD template, once per EnemyHud (called from its Awake). Every HUD vanilla copies from the template
        /// gets both.
        /// </summary>
        public static void GenerateLevels(EnemyHud enemyHud)
        {
            RectTransform hudBase = enemyHud.transform.Find("HudRoot/HudBase") as RectTransform;

            if (hudBase.GetComponent<TwitchHudLevelStars>() != null)
                return;

            RectTransform refLevel = hudBase.transform.Find("level_2") as RectTransform;
            float moveRight = 16f;

            for (int index = 0; index < 10; index++)
            {
                GameObject level = UnityEngine.Object.Instantiate(refLevel.gameObject, hudBase);
                level.name = $"level_custom_{index + 2}";
                level.SetActive(false);

                GameObject star = level.transform.GetChild(0).gameObject;
                star.transform.localPosition = new Vector3(moveRight * index, 0f, 0f);
            }

            hudBase.gameObject.AddComponent<TwitchHudLevelStars>();
        }

        /// <summary>
        /// Shows each enemy HUD's extra level stars for its creature's level. Runs every frame (after
        /// EnemyHud.UpdateHuds). Boss, player and mount HUDs come from other templates, have no
        /// <see cref="TwitchHudLevelStars"/> and are skipped.
        /// </summary>
        public static void UpdateLevels(EnemyHud enemyHud)
        {
            foreach (KeyValuePair<Character, EnemyHud.HudData> hud in enemyHud.m_huds)
            {
                EnemyHud.HudData value = hud.Value;

                // A destroyed HUD or creature is skipped: GetComponent on a destroyed GameObject throws.
                if (value == null || value.m_gui == null || value.m_character == null)
                    continue;

                TwitchHudLevelStars stars = value.m_gui.GetComponent<TwitchHudLevelStars>();

                if (stars != null)
                    stars.ShowLevel(value.m_character.GetLevel());
            }
        }
    }
}
