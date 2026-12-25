using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Bottom-right stack of auto-dismissing feedback messages, matching RedesignUI.dc.html's
    /// toast pattern. Built as shared GUI/ infra since every tab's mockup leans on the same pattern,
    /// not just Profiles.
    /// </summary>
    internal enum ToastType
    {
        Success,
        Warning,
        Error
    }

    internal static class ToastNotifications
    {
        private static readonly Color SuccessBorderColor = new Color(0.30f, 0.75f, 0.35f, 1f);
        private static readonly Color ErrorBorderColor   = new Color(0.85f, 0.25f, 0.22f, 1f);

        private const float ToastWidth    = 320f;
        private const float ToastHeight   = 50f;
        private const float ToastSpacing  = 8f;
        private const float BottomMargin  = 20f;
        private const float RightMargin   = 20f;
        private const float DisplaySeconds = 3.5f;
        private const float BorderWidth   = 4f;
        private const float LeftBorderWidth = 4f;
        private const float BackgroundTint  = 0.10f; // 0 = plain preview color, 1 = full type color
        private const int   FontSize      = 14;

        // Gap between the toast box and the text's own rect (ToastHeight - TextPadding is the
        // text height at the original single-line ToastHeight) - kept as one named constant so the
        // dynamic height calculation below reproduces the exact same padding for longer messages.
        // 24 total = 12px top + 12px bottom, matching the ~12px inset other cards use elsewhere.
        private const float TextPadding   = 24f;
        private const float TextWidth     = ToastWidth - 20f;

        private static GameObject s_container;

        // Newest toast is inserted at index 0 and positioned closest to the bottom margin -
        // older toasts get pushed upward as new ones arrive, matching typical toast-stack UX.
        private static readonly List<GameObject> s_activeToasts = new List<GameObject>();

        /// <summary>
        /// Creates the toast stack's container once, anchored to the bottom-right of
        /// <paramref name="panel"/>. Call once when the shell panel is built, alongside
        /// sidebar/top bar creation.
        /// </summary>
        public static void Init(GameObject panel)
        {
            if (s_container != null)
                return;

            // The previous container (and every toast under it) was destroyed along with its panel,
            // but this static list outlives it - drop the dangling references.
            s_activeToasts.Clear();

            s_container = new GameObject("ToastContainer");
            s_container.transform.SetParent(panel.transform, false);

            RectTransform rt = s_container.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot     = new Vector2(1f, 0f);
            rt.sizeDelta = new Vector2(ToastWidth, 0f);
            rt.anchoredPosition = new Vector2(-RightMargin, BottomMargin);

            // Always draw above the rest of the shell's content.
            s_container.transform.SetAsLastSibling();
        }

        /// <summary>
        /// Queues a toast with the given message. Safe to call from any tab once
        /// <see cref="Init"/> has run.
        /// </summary>
        public static void Show(string message, ToastType type)
        {
            // Logged first, so a toast that can't show (the window was never opened yet) can still be read under Messages.
            MessageLog.AddToast(message, type);

            if (s_container == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] ToastNotifications.Show called before Init().");
                return;
            }

            s_container.transform.SetAsLastSibling();

            GameObject toastObj = new GameObject("Toast");
            toastObj.transform.SetParent(s_container.transform, false);

            RectTransform toastRt = toastObj.AddComponent<RectTransform>();
            toastRt.anchorMin = new Vector2(1f, 0f);
            toastRt.anchorMax = new Vector2(1f, 0f);
            toastRt.pivot     = new Vector2(1f, 0f);
            toastRt.sizeDelta = new Vector2(ToastWidth, ToastHeight);

            Image background = toastObj.AddComponent<Image>();
            Color typeColor = GetBorderColor(type);
            // Base fill is the Redeem Wizard's step-1 preview placeholder color (the scrollbar
            // track's RGB, fully opaque), with a little of the type color mixed in.
            Color trackColor = ScrollableList.TrackColor;
            Color baseColor = new Color(trackColor.r, trackColor.g, trackColor.b, 1f);
            background.color = Color.Lerp(baseColor, typeColor, BackgroundTint);
            GuiHelper.AddBorder(toastObj, typeColor, BorderWidth);

            // The Outline above already gives the left edge BorderWidth px (drawn outside the
            // rect), so this inner bar only adds the difference up to LeftBorderWidth.
            GameObject leftBar = new GameObject("LeftBorder");
            leftBar.transform.SetParent(toastObj.transform, false);

            RectTransform leftBarRt = leftBar.AddComponent<RectTransform>();
            leftBarRt.anchorMin = new Vector2(0f, 0f);
            leftBarRt.anchorMax = new Vector2(0f, 1f);
            leftBarRt.pivot     = new Vector2(0f, 0.5f);
            leftBarRt.sizeDelta = new Vector2(LeftBorderWidth - BorderWidth, 0f);
            leftBarRt.anchoredPosition = Vector2.zero;
            leftBar.AddComponent<Image>().color = typeColor;

            Text text = GUIManager.Instance.CreateText(
                text:                message,
                parent:              toastObj.transform,
                anchorMin:           new Vector2(0.5f, 0.5f),
                anchorMax:           new Vector2(0.5f, 0.5f),
                position:            Vector2.zero,
                font:                GUIManager.Instance.AveriaSerifBold,
                fontSize:            FontSize,
                color:               typeColor,
                outline:             true,
                outlineColor:        Color.black,
                width:               TextWidth,
                height:              ToastHeight - TextPadding,
                addContentSizeFitter: false
            ).GetComponent<Text>();
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;

            // Long messages wrap past a single line - grow the box (and everything stretched to
            // it: background, left bar, outline border) to fit, rather than clipping the text like
            // the fixed ToastHeight used to.
            TextGenerationSettings settings = text.GetGenerationSettings(new Vector2(TextWidth, 0f));
            float textHeight = text.cachedTextGeneratorForLayout.GetPreferredHeight(message, settings) / text.pixelsPerUnit;
            toastRt.sizeDelta = new Vector2(ToastWidth, Mathf.Max(ToastHeight, textHeight + TextPadding));

            s_activeToasts.Insert(0, toastObj);
            RepositionAll();

            ToastEntryTimer timer = toastObj.AddComponent<ToastEntryTimer>();
            timer.BeginExpiry(DisplaySeconds, () => Remove(toastObj));
        }

        /// <summary>
        /// Dismisses every toast immediately. Escape hatch for toasts that got stuck on screen
        /// (e.g. an exception interrupted a toast's expiry) - also sweeps the container's children
        /// directly, so it still works if <see cref="s_activeToasts"/> got out of sync with what's
        /// actually on screen.
        /// </summary>
        public static void ClearAll()
        {
            s_activeToasts.Clear();

            if (s_container == null)
                return;

            for (int i = s_container.transform.childCount - 1; i >= 0; i--)
                GameObject.Destroy(s_container.transform.GetChild(i).gameObject);
        }

        private static Color GetBorderColor(ToastType type)
        {
            switch (type)
            {
                case ToastType.Success: return SuccessBorderColor;
                case ToastType.Error:   return ErrorBorderColor;
                default:                return GUIManager.Instance.ValheimOrange;
            }
        }

        private static void Remove(GameObject toastObj)
        {
            if (toastObj == null)
                return;

            s_activeToasts.Remove(toastObj);
            GameObject.Destroy(toastObj);
            RepositionAll();
        }

        private static void RepositionAll()
        {
            // Defensive: a toast destroyed outside Remove() (e.g. its parent was torn down) would
            // otherwise NRE on GetComponent below, and break every later Show() call.
            s_activeToasts.RemoveAll(t => t == null);

            float cumulativeY = 0f;
            for (int i = 0; i < s_activeToasts.Count; i++)
            {
                RectTransform rt = s_activeToasts[i].GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(0f, cumulativeY);
                cumulativeY += rt.sizeDelta.y + ToastSpacing;
            }
        }
    }

    /// <summary>
    /// Lives on one toast entry; destroys/removes it after a fixed delay. A plain
    /// <see cref="MonoBehaviour"/> timer, mirroring how <see cref="SearchableDropdownHandle"/>
    /// and other GUI/ components already use small dedicated components for lifecycle hooks.
    ///
    /// Deliberately an unscaled-time deadline checked from <see cref="Update"/> rather than a
    /// <c>StartCoroutine</c>/<c>WaitForSeconds</c> pair - a coroutine is killed outright the
    /// moment this object (ToastContainer is a direct child of the shell's main panel - see
    /// <see cref="WizshBoneShellGUI.BuildGUI"/>) or any ancestor is deactivated, e.g. closing the
    /// shell (F3) while a toast is still showing, and Unity does NOT resume a killed coroutine
    /// when the object is reactivated - the toast's dismiss callback would then never fire and
    /// it would sit on screen forever the next time the shell opens. Update() has no such
    /// problem: it simply stops ticking while inactive and, once reactivated, immediately fires
    /// the (already-overdue) expiry instead of losing it.
    /// </summary>
    internal class ToastEntryTimer : MonoBehaviour
    {
        private float  m_expireAtUnscaledTime;
        private Action m_onExpired;
        private bool   m_pending;

        internal void BeginExpiry(float delaySeconds, Action onExpired)
        {
            m_onExpired = onExpired;
            m_expireAtUnscaledTime = Time.unscaledTime + delaySeconds;
            m_pending = true;
        }

        private void Update()
        {
            if (!m_pending || Time.unscaledTime < m_expireAtUnscaledTime)
                return;

            m_pending = false;
            m_onExpired?.Invoke();
        }
    }
}
