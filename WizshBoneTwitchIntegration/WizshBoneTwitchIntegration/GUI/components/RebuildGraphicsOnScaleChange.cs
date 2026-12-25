using UnityEngine;
using UnityEngine.UI;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Rebuilds every active Graphic under this canvas when the canvas's scale changes (window
    /// resize, UI scale slider). Unity's legacy <see cref="Text"/> draws its glyphs at
    /// <c>canvas.scaleFactor</c> (Text.pixelsPerUnit) when it is built and is only rebuilt when it
    /// is dirtied or re-enabled, so text built at a small scale stayed blurry after the window grew
    /// until its panel was reopened. Added to CustomGUIFront next to GuiScaler by
    /// <see cref="Helpers.GuiScaleHelper"/>.
    ///
    /// Inactive (closed) panels are skipped: they rebuild themselves when enabled again.
    /// Alternative considered: TextMeshPro, which stays sharp at any scale (vanilla uses it), but
    /// that means replacing every Text in the UI.
    /// </summary>
    internal class RebuildGraphicsOnScaleChange : MonoBehaviour
    {
        private Canvas m_canvas;
        private float m_lastScale;

        private void Awake()
        {
            m_canvas = GetComponent<Canvas>();
            m_lastScale = m_canvas != null ? m_canvas.scaleFactor : 0f;
        }

        // CanvasScaler applies GuiScaler's new scale just before the canvases render, so a change is
        // seen here one frame later; the rebuild then happens in that frame's render.
        private void LateUpdate()
        {
            if (m_canvas == null)
                return;

            float scale = m_canvas.scaleFactor;
            if (Mathf.Approximately(scale, m_lastScale))
                return;

            m_lastScale = scale;

            foreach (Graphic graphic in GetComponentsInChildren<Graphic>(false))
                graphic.SetAllDirty();
        }
    }
}
