using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Gui;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Makes Jötunn's <see cref="GUIManager.CustomGUIFront"/> canvas scale like vanilla UI: by
    /// resolution (1920x1080 = 1) and by the UI scale option. Jötunn leaves that canvas's
    /// CanvasScaler at a constant scale of 1, so everything on it kept the same pixel size at any
    /// resolution. Vanilla's own <see cref="GuiScaler"/> is added to it, which sets the scale every
    /// frame and follows the UI scale slider live.
    ///
    /// This scales every mod's UI on that canvas, not only ours (VNEI, PinAssistant, Jötunn's
    /// compatibility window, ...). Chosen over our own scaled canvas (would leave Jötunn's color
    /// picker unscaled, and other mods' UI keeps not scaling) and over scaling each panel with
    /// localScale (blurry text, dropdowns/tooltips escape the scaled panel).
    ///
    /// Only works while CustomGUIFront is a root canvas: a nested canvas ignores its CanvasScaler.
    /// </summary>
    internal static class GuiScaleHelper
    {
        public static void Init()
        {
            // Jötunn creates a new CustomGUIFront for every scene and raises this each time.
            GUIManager.OnCustomGUIAvailable += AddScaler;

            // The canvas may already exist (raised before this plugin subscribed).
            AddScaler();
        }

        private static void AddScaler()
        {
            GameObject front = GUIManager.CustomGUIFront;
            if (front == null || front.GetComponent<GuiScaler>() != null)
                return;

            // GuiScaler drives the CanvasScaler on its own GameObject (GuiScaler.Awake).
            if (front.GetComponent<CanvasScaler>() == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] GuiScaleHelper: CustomGUIFront has no CanvasScaler, UI won't scale.");
                return;
            }

            front.AddComponent<GuiScaler>();

            // Text is drawn at the scale it was built at; rebuild it when the scale changes.
            front.AddComponent<RebuildGraphicsOnScaleChange>();
        }
    }
}
