using UnityEngine;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// The extra level stars (level 4 and up) on one enemy HUD. <see cref="Helpers.HudHelper.GenerateLevels"/> adds the
    /// star objects and this component to EnemyHud's template, so every HUD vanilla copies from it (EnemyHud.ShowHud)
    /// has both. Each HUD looks its stars up once and only switches them when the creature's level changes, instead of
    /// finding them by name every frame.
    /// </summary>
    internal class TwitchHudLevelStars : MonoBehaviour
    {
        private const int FirstStar = 2;
        private const int LastStar = 10;

        // level_custom_2 .. level_custom_10, null where one is missing. Looked up on first use, not in Awake: a HUD
        // made while the player has the HUD hidden sits under an inactive m_hudRoot, so its Awake hasn't run yet when
        // HudHelper.UpdateLevels reaches it.
        private GameObject[] m_stars;
        private int m_shownLevel = -1;

        public void ShowLevel(int level)
        {
            if (m_stars == null)
                FindStars();

            if (level == m_shownLevel)
                return;

            m_shownLevel = level;

            for (int i = 0; i < m_stars.Length; i++)
            {
                if (m_stars[i] == null)
                    continue;

                int star = FirstStar + i;
                bool show = star <= 4 ? level >= 4 : star == LastStar ? level == LastStar : level >= star;
                m_stars[i].SetActive(show);
            }
        }

        private void FindStars()
        {
            m_stars = new GameObject[LastStar - FirstStar + 1];

            for (int i = 0; i < m_stars.Length; i++)
                m_stars[i] = transform.Find($"level_custom_{FirstStar + i}")?.gameObject;
        }
    }
}
