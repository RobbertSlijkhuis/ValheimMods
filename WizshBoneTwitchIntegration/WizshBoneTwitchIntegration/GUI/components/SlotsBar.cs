using UnityEngine;
using UnityEngine.UI;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// A horizontal bar of the Twitch slots out of the limit: the channel's other rewards ("Already on Twitch",
    /// <see cref="GuiHelper.BlueGreyColor"/>) from the left, then this mod's (<see cref="SlotsColor.BarColor"/>).
    /// Plain <see cref="Image"/>s, so it needs no sprite. Stops at the limit: an overflow is not drawn.
    /// </summary>
    internal class SlotsBar
    {
        // The unfilled part: a bit lighter than the scrollbar track (ScrollableList.TrackColor, 0.2) so it stands
        // out from the dark card and rows behind it.
        private static readonly Color TrackColor = new Color(0.32f, 0.32f, 0.32f, 0.8f);

        // A dark frame around the bar, and a divider of the same width where its two coloured parts meet. Four edges
        // rather than one rectangle behind the bar: the track is see-through, so a rectangle behind it would darken
        // it too.
        private const float BorderWidth = 2f;
        private static readonly Color BorderColor = new Color(0f, 0f, 0f, 0.6f);

        private RectTransform m_others;
        private RectTransform m_ours;
        private Image m_oursImage;
        private RectTransform m_divider;
        private float m_width;

        /// <summary>
        /// Creates the bar centred at <paramref name="position"/>, measured from <paramref name="anchor"/> in
        /// <paramref name="parent"/>: its top centre unless given.
        /// </summary>
        public static SlotsBar Create(GameObject parent, Vector2 position, float width, float height, Vector2? anchor = null)
        {
            Vector2 anchorPoint = anchor ?? new Vector2(0.5f, 1f);
            Vector2 size = new Vector2(Mathf.Round(width), Mathf.Round(height));
            Vector2 centre = new Vector2(Mathf.Round(position.x), Mathf.Round(position.y));

            CreateBorder(parent, anchorPoint, centre, size);

            GameObject track = new GameObject("SlotsBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            track.transform.SetParent(parent.transform, false);

            RectTransform trackRt = track.GetComponent<RectTransform>();
            trackRt.anchorMin = anchorPoint;
            trackRt.anchorMax = anchorPoint;
            trackRt.sizeDelta = size;
            trackRt.anchoredPosition = centre;

            Image trackImage = track.GetComponent<Image>();
            trackImage.color = TrackColor;
            trackImage.raycastTarget = false;

            SlotsBar bar = new SlotsBar();
            bar.m_width = trackRt.sizeDelta.x;
            bar.m_others = CreatePart(track, "AlreadyOnTwitch", GuiHelper.BlueGreyColor).rectTransform;
            bar.m_oursImage = CreatePart(track, "ThisMod", GuiHelper.BrightGreenColor);
            bar.m_ours = bar.m_oursImage.rectTransform;

            // Created last, so it is drawn on top of both parts. Placed by Set.
            Image divider = CreatePart(track, "Divider", BorderColor);
            bar.m_divider = divider.rectTransform;
            return bar;
        }

        /// <summary>
        /// Shows <paramref name="others"/> (the channel's other rewards, null when unknown: that part is hidden and
        /// this mod's starts at 0) and <paramref name="ours"/>, out of <paramref name="max"/>.
        /// </summary>
        public void Set(int? others, int ours, int max)
        {
            int start = others ?? 0;
            int used = start + ours;

            m_others.gameObject.SetActive(others.HasValue);
            if (others.HasValue)
                SetSpan(m_others, 0, start, max, m_width);

            SetSpan(m_ours, start, used, max, m_width);
            m_oursImage.color = SlotsColor.BarColor(used);

            // Centred on where the two parts meet; only when both show. Both parts are pulled back from it, so it lies
            // over the plain track only: over the two colours its see-through black would take two tones and look blurred.
            float othersEnd = m_others.offsetMax.x;
            bool bothShow = others.HasValue && othersEnd > 0f && m_ours.offsetMax.x > othersEnd;
            m_divider.gameObject.SetActive(bothShow);
            if (bothShow)
            {
                float half = BorderWidth / 2f;
                m_others.offsetMax = new Vector2(othersEnd - half, 0f);
                m_ours.offsetMin = new Vector2(othersEnd + half, 0f);
                m_divider.offsetMin = new Vector2(othersEnd - half, 0f);
                m_divider.offsetMax = new Vector2(othersEnd + half, 0f);
            }
        }

        // A frame BorderWidth wide just outside the bar (same centre, BorderWidth larger on every side). The side
        // edges stop short of the top and bottom ones, so the corners aren't drawn twice (that would show darker).
        private static void CreateBorder(GameObject parent, Vector2 anchor, Vector2 centre, Vector2 barSize)
        {
            GameObject frame = new GameObject("SlotsBarBorder", typeof(RectTransform));
            frame.transform.SetParent(parent.transform, false);

            RectTransform frameRt = frame.GetComponent<RectTransform>();
            frameRt.anchorMin = anchor;
            frameRt.anchorMax = anchor;
            frameRt.sizeDelta = barSize + new Vector2(2f * BorderWidth, 2f * BorderWidth);
            frameRt.anchoredPosition = centre;

            CreateEdge(frame, "Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -BorderWidth), Vector2.zero);
            CreateEdge(frame, "Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, BorderWidth));
            CreateEdge(frame, "Left", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, BorderWidth), new Vector2(BorderWidth, -BorderWidth));
            CreateEdge(frame, "Right", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-BorderWidth, BorderWidth), new Vector2(0f, -BorderWidth));
        }

        private static void CreateEdge(GameObject frame, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            GameObject edge = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            edge.transform.SetParent(frame.transform, false);

            RectTransform rt = edge.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;

            Image image = edge.GetComponent<Image>();
            image.color = BorderColor;
            image.raycastTarget = false;
        }

        private static Image CreatePart(GameObject track, string name, Color color)
        {
            GameObject part = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            part.transform.SetParent(track.transform, false);

            // Measured from the track's left edge, full height; SetSpan sets where it starts and ends.
            RectTransform rt = part.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Image image = part.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        // Clamped to the limit, and rounded to whole pixels: a part ending mid-pixel (e.g. 10 of 50 on a 378 wide
        // bar is 75.6) has a blurred edge.
        private static void SetSpan(RectTransform part, int from, int to, int max, float width)
        {
            float start = max > 0 ? Mathf.Round(width * Mathf.Clamp01((float)from / max)) : 0f;
            float end = max > 0 ? Mathf.Round(width * Mathf.Clamp01((float)to / max)) : 0f;

            part.offsetMin = new Vector2(start, 0f);
            part.offsetMax = new Vector2(Mathf.Max(start, end), 0f);
        }
    }
}
