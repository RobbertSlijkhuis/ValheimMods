using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Shared left-list/right-form-card scaffold for step-2 forms whose data is a
    /// <c>List&lt;TEntry&gt;</c> (SpawnCreature/StatusEffect) - reuses the same visual split as
    /// <see cref="SelectorList"/>/<see cref="SelectorPreviewPanel"/> (extracted from HelpTab +
    /// RedeemWizard step 1), but the right panel is an *editable* field card instead of read-only
    /// text. Left: entry list + "+ Add". Right: the selected entry's fields (built by the caller's
    /// <c>buildEntryForm</c> delegate) + "Delete this entry". A "random" toggle sits above both,
    /// always shown regardless of entry count - with 0-1 entries it has no observable effect, but
    /// hiding it bought nothing and complicated the layout.
    /// <para>
    /// The whole scaffold lives inside ONE outer scroll view (like the other step-2 forms) - the
    /// list and card are plain panels sized to their content, not scroll views of their own, so a
    /// tall entry form scrolls the page instead of being squeezed into whatever height is left
    /// below the toggle and buttons. The caller's form must report its content height through
    /// <see cref="SetCardContentHeight"/> after every (re)build. The one exception is a list that
    /// overflows its panel: once pinned, the list scrolls its own rows with the mouse wheel
    /// (<see cref="ScrollForwardPanel"/>) instead of moving the page.
    /// </para>
    /// </summary>
    internal class EntryListEditor<TEntry> where TEntry : CloneableData, new()
    {
        // Same width as step 1's effect-type list, so the two lists line up across wizard steps.
        private const float ListWidth = RedeemWizard.TypeListWidth;
        private const float ColumnGap = 20f;
        private const float ListItemHeight = 32f;
        private const float ListItemGap = 4f;
        private const float ActionButtonHeight = 36f;
        private const float EmptyTextInset = 14f;
        private const float ButtonGap = 6f;
        private const float TabGap = 6f;

        // Solid (not translucent) so the field rows scrolling underneath the pinned tab strip don't
        // show through the gaps between its buttons.
        private static readonly Color TabStripBackdropColor = new Color(0.07f, 0.06f, 0.05f, 1f);

        private readonly SelectorList m_selectorList = new SelectorList();
        private readonly ConfirmDialog m_confirmDialog;

        private GameObject m_scrollContent;
        private GameObject m_listContent;
        private GameObject m_listItems;
        private GameObject m_cardRoot;
        private Toggle m_randomToggle;

        // Distance from the outer scroll content's top to the list/card panels' top, and the
        // shortest the panels may be (so a short form still fills the visible viewport).
        private float m_panelsTopOffset;
        private float m_minPanelHeight;
        private float m_listHeight;
        private float m_formHeight;

        private float m_totalContentHeight;

        // Once the page scrolls past the Add/Delete row, that row pins to the top of the viewport
        // and the list panel pins directly beneath it while the (taller) form scrolls past. All
        // three shift by the same overshoot; m_listTravel caps the list's share so it can't slide
        // below the card's bottom edge.
        private RectTransform m_addButton;
        private RectTransform m_deleteButton;
        private float m_buttonRowTopOffset;

        // Optional tab strip in the right half of the pinned row (see BuildTabs). It pins exactly like
        // the Add/Delete buttons beside it, and is hidden for entries without tabs. The selected tab
        // index is remembered across entry switches and card rebuilds.
        private RectTransform m_tabStrip;
        private readonly List<Image> m_tabButtonBgs = new List<Image>();
        private Color m_tabDefaultColor;
        private GameObject[] m_tabRoots = new GameObject[0];
        private float[] m_tabHeights = new float[0];
        private int m_selectedTab;
        private float m_buttonRestY;
        private float m_listTravel;

        // The list panel clips its buttons (m_listItems, a child of m_listContent) and scrolls them
        // itself once it is pinned (or can't pin because it already spans the whole card) - so the
        // mouse wheel over a pinned list moves the list, not the page/form. Before it pins, the
        // wheel scrolls the page as usual until the list reaches the top and sticks.
        private float m_listPanelHeight;
        private float m_listScroll;
        private float m_pinnedAmount;

        private float ListScrollRange => Mathf.Max(0f, m_listHeight - m_listPanelHeight);

        // Space the pinned button row occupies above the pinned list panel.
        private static float PinnedRowHeight => ActionButtonHeight + RedeemWizard.RowGap;

        private List<TEntry> m_entries = new List<TEntry>();
        private Func<bool> m_getRandom;
        private Action<bool> m_setRandom;
        private Func<TEntry, string> m_itemLabel;
        private Action<GameObject, TEntry> m_buildEntryForm;
        private int m_selectedIndex;

        /// <summary>
        /// Width for the caller's entry-form Step2RowLayout - the full card-column width, no inset:
        /// the column itself has no background (each field row is its own dark card), so the
        /// field cards sit flush with the Delete button above them.
        /// </summary>
        public float CardContentWidth => CardWidth;

        /// <summary>Top Y (relative to the card column's own top edge) the caller's entry-form Step2RowLayout should start at.</summary>
        public float CardContentTopY => 0f;

        private float CardWidth { get; set; }

        /// <param name="confirmDialog">Asks before <see cref="ApplyToAll"/> overwrites the other entries.</param>
        public EntryListEditor(ConfirmDialog confirmDialog)
        {
            m_confirmDialog = confirmDialog;
        }

        /// <summary>
        /// Builds the list+card scaffold once as children of <paramref name="parent"/>, starting
        /// at <paramref name="topY"/>. <paramref name="itemLabel"/> renders one entry as the left
        /// list's row text; <paramref name="buildEntryForm"/> fills the right card for whichever
        /// entry is currently selected (called on every selection change, add, or delete).
        /// </summary>
        /// <param name="buildHeader">
        /// Optional. Lays out extra rows in the same outer scroll view, ABOVE the random toggle
        /// (e.g. a form's own chest-level settings). Receives the scroll content and the row width,
        /// and returns the absolute Y the rows ended at (its <c>Step2RowLayout.CurrentY</c>). The
        /// scaffold then starts below that, so the page scrolls as one - the pinned button row /
        /// list math already works off wherever the toggle row lands.
        /// </param>
        /// <param name="randomLabel">Optional override for the random toggle's title.</param>
        /// <param name="randomDescription">Optional override for the random toggle's description.</param>
        public void Build(GameObject parent, float topY, Func<TEntry, string> itemLabel, Action<GameObject, TEntry> buildEntryForm,
            Func<GameObject, float, float> buildHeader = null, string randomLabel = null, string randomDescription = null)
        {
            m_itemLabel = itemLabel;
            m_buildEntryForm = buildEntryForm;

            // One outer scroll view holds everything (toggle, buttons, list, card) - everything
            // below is laid out inside it at natural height, so the Step2RowLayout defaults (width
            // minus the scrollbar) apply to the whole scaffold.
            m_scrollContent = ScrollableList.CreateFixed(parent, "EntryListEditor",
                new Vector2(0f, topY), RedeemWizard.Step2FieldWidth, RedeemWizard.Step2ContentHeight,
                backgroundColor: Color.clear, autoHideScrollbar: true);
            float contentWidth = RedeemWizard.Step2FieldWidth - ScrollableList.ScrollbarWidth;

            float toggleTopY = buildHeader != null ? buildHeader(m_scrollContent, contentWidth) : 0f;
            var toggleLayout = new Step2RowLayout(m_scrollContent, toggleTopY, contentWidth);
            m_randomToggle = toggleLayout.ToggleRow(
                randomLabel ?? "Pick one at random",
                randomDescription ?? "If enabled, one entry from the list below is chosen at random each time this redeem fires. Otherwise every entry is used.",
                false, v => m_setRandom?.Invoke(v));

            float listX = -contentWidth / 2f + ListWidth / 2f;
            CardWidth = contentWidth - ListWidth - ColumnGap;
            float cardX = listX + ListWidth / 2f + ColumnGap + CardWidth / 2f;

            // The pinned row sits directly below the toggle row, above the list/card. Left half: "+ Add"
            // and "Delete" side by side above the list, so selecting and deleting entries happen in the
            // same place. Right half: the optional tab strip (see BuildTabs).
            float buttonRowTopY = toggleLayout.CurrentY;
            float buttonCenterY = buttonRowTopY - ActionButtonHeight / 2f;

            float halfButtonWidth = Mathf.Floor((ListWidth - ButtonGap) / 2f);
            float listLeftX = listX - ListWidth / 2f;
            float addX = listLeftX + halfButtonWidth / 2f;
            float deleteX = listLeftX + halfButtonWidth + ButtonGap + halfButtonWidth / 2f;

            GameObject addBtnObj = GuiHelper.CreateButton(
                text: "+ Add",
                parent: m_scrollContent.transform,
                anchorMin: new Vector2(0.5f, 1f),
                anchorMax: new Vector2(0.5f, 1f),
                position: new Vector2(addX, buttonCenterY),
                width: halfButtonWidth,
                height: ActionButtonHeight
            );
            addBtnObj.SetActive(true);
            addBtnObj.GetComponent<Button>().onClick.AddListener(OnAddClicked);
            m_addButton = (RectTransform)addBtnObj.transform;

            GameObject deleteBtnObj = GuiHelper.CreateButton(
                text: "Delete",
                parent: m_scrollContent.transform,
                anchorMin: new Vector2(0.5f, 1f),
                anchorMax: new Vector2(0.5f, 1f),
                position: new Vector2(deleteX, buttonCenterY),
                width: halfButtonWidth,
                height: ActionButtonHeight
            );
            deleteBtnObj.SetActive(true);

            // Red text + red border, like every other delete button (see ListRow.CreateActionButton).
            deleteBtnObj.GetComponentInChildren<Text>().color = Color.red;
            GuiHelper.AddBorder(deleteBtnObj, Color.red);
            deleteBtnObj.GetComponent<Button>().onClick.AddListener(OnDeleteClicked);
            m_deleteButton = (RectTransform)deleteBtnObj.transform;
            m_buttonRowTopOffset = Mathf.Abs(buttonRowTopY);
            m_buttonRestY = m_addButton.anchoredPosition.y;

            // Tab strip: same row, same pin offset as the buttons (centred on buttonCenterY like they
            // are). Starts hidden - BuildTabs shows it for entries that have tabs.
            GameObject stripObj = new GameObject("TabStrip", typeof(RectTransform), typeof(Image));
            stripObj.transform.SetParent(m_scrollContent.transform, false);
            m_tabStrip = (RectTransform)stripObj.transform;
            m_tabStrip.anchorMin = new Vector2(0.5f, 1f);
            m_tabStrip.anchorMax = new Vector2(0.5f, 1f);
            m_tabStrip.pivot = new Vector2(0.5f, 0.5f);
            m_tabStrip.sizeDelta = new Vector2(Mathf.Round(CardWidth), ActionButtonHeight);
            m_tabStrip.anchoredPosition = new Vector2(Mathf.Round(cardX), m_buttonRestY);
            stripObj.GetComponent<Image>().color = TabStripBackdropColor;
            stripObj.SetActive(false);

            // List/card start a RowGap below the button row. They are plain panels (not scroll
            // views) sized by LayoutPanels() to whichever of the list/form is taller, but never
            // shorter than what's left of the visible viewport, so a short form still fills it.
            float listTopY = buttonRowTopY - ActionButtonHeight - RedeemWizard.RowGap;
            m_panelsTopOffset = Mathf.Abs(listTopY);
            m_minPanelHeight = Mathf.Max(0f, RedeemWizard.Step2ContentHeight - m_panelsTopOffset);

            m_listContent = GuiHelper.CreateCard(m_scrollContent, new Vector2(listX, listTopY), ListWidth, m_minPanelHeight);
            m_listContent.AddComponent<RectMask2D>();

            m_listItems = new GameObject("ListItems");
            m_listItems.transform.SetParent(m_listContent.transform, false);
            var itemsRt = m_listItems.AddComponent<RectTransform>();
            itemsRt.anchorMin = new Vector2(0.5f, 1f);
            itemsRt.anchorMax = new Vector2(0.5f, 1f);
            itemsRt.pivot = new Vector2(0.5f, 1f);
            itemsRt.sizeDelta = new Vector2(ListWidth, 0f);
            itemsRt.anchoredPosition = Vector2.zero;

            m_cardRoot = GuiHelper.CreateCard(m_scrollContent, new Vector2(cardX, listTopY), CardWidth, m_minPanelHeight);

            // No backdrop on the form column: every field row is already its own dark card, so a
            // dark panel behind them would double the transparency. The Image stays (just clear)
            // so the empty gaps between rows still take mouse-wheel input.
            m_cardRoot.GetComponent<Image>().color = Color.clear;

            // The buttons and tab strip were created first, so the card would draw over them once the
            // form scrolls up underneath the pinned row - move them back on top.
            m_addButton.SetAsLastSibling();
            m_deleteButton.SetAsLastSibling();
            m_tabStrip.SetAsLastSibling();

            // ScrollRect raises this from its own LateUpdate whenever the content moved, i.e. in
            // the same frame as the scroll - so the pinned elements never lag a frame behind.
            // includeInactive: the wizard builds every step's forms while step 2 is still hidden,
            // and GetComponentInParent skips inactive objects by default (returning null).
            ScrollRect outerScroll = m_scrollContent.GetComponentInParent<ScrollRect>(true);
            outerScroll.onValueChanged.AddListener(_ => UpdatePins());

            // Wheel events over the list (buttons included - they have no scroll handler of their
            // own, so the event bubbles up to this panel) go to TryScrollList first.
            m_listContent.AddComponent<ScrollForwardPanel>().Init(outerScroll, TryScrollList);
        }

        /// <summary>
        /// The caller's entry form reports the content height it just laid out (its
        /// <c>Step2RowLayout.CurrentY</c>, absolute) so the card, list and outer scroll range can
        /// grow to fit it. Call at the end of every (re)build of the entry form - including
        /// rebuilds triggered by a field that gates other fields.
        /// </summary>
        public void SetCardContentHeight(float contentHeight)
        {
            m_formHeight = contentHeight;
            LayoutPanels();
        }

        /// <summary>
        /// Opts the entry card currently being built into tabs. Call from the caller's
        /// <c>buildEntryForm</c> right after clearing <paramref name="cardRoot"/>: it (re)creates the
        /// pinned strip's buttons and returns one root per tab (children of <paramref name="cardRoot"/>)
        /// for the caller to lay rows into - each with its own <c>Step2RowLayout</c> starting at
        /// <see cref="CardContentTopY"/>. Only the selected tab's root is visible. The caller reports
        /// each tab's content height through <see cref="SetTabContentHeight"/>; the scroll range follows
        /// whichever tab is selected. The selected tab is remembered across entry switches. Forms that
        /// never call this keep using <see cref="SetCardContentHeight"/> and get no strip.
        /// </summary>
        public GameObject[] BuildTabs(GameObject cardRoot, string[] names)
        {
            GuiHelper.ClearContainer(m_tabStrip.gameObject);
            m_tabButtonBgs.Clear();
            m_tabStrip.gameObject.SetActive(true);

            m_tabRoots = new GameObject[names.Length];
            m_tabHeights = new float[names.Length];
            m_selectedTab = Mathf.Clamp(m_selectedTab, 0, names.Length - 1);

            float tabWidth = Mathf.Floor((CardWidth - TabGap * (names.Length - 1)) / names.Length);
            float firstX = -CardWidth / 2f + tabWidth / 2f;

            for (int i = 0; i < names.Length; i++)
            {
                int index = i;

                GameObject btnObj = GuiHelper.CreateButton(
                    text: names[i],
                    parent: m_tabStrip,
                    anchorMin: new Vector2(0.5f, 0.5f),
                    anchorMax: new Vector2(0.5f, 0.5f),
                    position: new Vector2(Mathf.Round(firstX + i * (tabWidth + TabGap)), 0f),
                    width: tabWidth,
                    height: ActionButtonHeight
                );
                btnObj.SetActive(true);
                btnObj.GetComponent<Button>().onClick.AddListener(() => SelectTab(index));
                GuiHelper.KeepInteractiveInViewOnly(btnObj);

                Image bg = btnObj.GetComponent<Image>();
                if (i == 0)
                    m_tabDefaultColor = bg.color;
                m_tabButtonBgs.Add(bg);

                m_tabRoots[i] = UIContainer.Create(cardRoot, "Tab" + names[i], startActive: i == m_selectedTab);
            }

            RecolorTabs();
            return m_tabRoots;
        }

        /// <summary>
        /// Reports tab <paramref name="tab"/>'s content height (its <c>Step2RowLayout.CurrentY</c>,
        /// absolute) after (re)building its rows. If it is the selected tab, the card, list and outer
        /// scroll range grow to fit it.
        /// </summary>
        public void SetTabContentHeight(int tab, float contentHeight)
        {
            m_tabHeights[tab] = contentHeight;

            if (tab == m_selectedTab)
                SetCardContentHeight(contentHeight);
        }

        /// <summary>
        /// Hides the tab strip for the entry card being built. <c>RefreshCard</c> already does this
        /// before every card build; call it only from a form that rebuilds its own card in place and
        /// switches between a tabbed and a plain layout (SurpriseChest's creature/item loot).
        /// </summary>
        public void HideTabs()
        {
            m_tabStrip.gameObject.SetActive(false);
            m_tabRoots = new GameObject[0];
            m_tabHeights = new float[0];
        }

        private void SelectTab(int index)
        {
            if (index == m_selectedTab || index < 0 || index >= m_tabRoots.Length)
                return;

            m_selectedTab = index;

            for (int i = 0; i < m_tabRoots.Length; i++)
                m_tabRoots[i].SetActive(i == m_selectedTab);

            RecolorTabs();
            SetCardContentHeight(m_tabHeights[m_selectedTab]);

            // A shorter tab could leave the page scrolled past its own content.
            ClampScroll();
        }

        private void RecolorTabs()
        {
            for (int i = 0; i < m_tabButtonBgs.Count; i++)
                m_tabButtonBgs[i].color = i == m_selectedTab ? ShellSidebar.TabActiveColor : m_tabDefaultColor;
        }

        private void LayoutPanels()
        {
            // Only the form drives the page height - a list taller than its panel scrolls inside
            // the panel instead of stretching the page.
            float panelHeight = Mathf.Max(m_minPanelHeight, m_formHeight);

            // The list panel is at most one viewport (minus the pinned button row above it) tall so
            // it still fits on screen while pinned.
            float pinnedListHeight = RedeemWizard.Step2ContentHeight - PinnedRowHeight;
            m_listPanelHeight = Mathf.Min(panelHeight, pinnedListHeight);
            m_listTravel = panelHeight - m_listPanelHeight;

            ScrollableList.SetContentHeight(m_listContent, m_listPanelHeight);
            ScrollableList.SetContentHeight(m_listItems, m_listHeight);
            ScrollableList.SetContentHeight(m_cardRoot, panelHeight);
            m_totalContentHeight = m_panelsTopOffset + panelHeight;
            ScrollableList.SetContentHeight(m_scrollContent, m_totalContentHeight);

            m_listScroll = Mathf.Clamp(m_listScroll, 0f, ListScrollRange);
            ApplyListScroll();
            UpdatePins();
        }

        private void ApplyListScroll()
        {
            var rt = (RectTransform)m_listItems.transform;
            rt.anchoredPosition = new Vector2(0f, Mathf.Round(m_listScroll));
        }

        // Wheel handler for the list panel. Consumes the scroll (returns true) only while the list
        // is sticky - pinned under the button row, or spanning the full card so pinning can't
        // happen - and actually overflows; otherwise the wheel falls through to the page.
        private bool TryScrollList(float delta)
        {
            float range = ListScrollRange;
            bool sticky = m_pinnedAmount > 0f || m_listTravel <= 0f;
            if (!sticky || range <= 0f)
                return false;

            m_listScroll = Mathf.Clamp(m_listScroll + delta, 0f, range);
            ApplyListScroll();
            return true;
        }

        // Brings the selected row into the list panel's visible range (used after adding an entry,
        // which lands at the top of a possibly-scrolled list).
        private void ScrollListToSelected()
        {
            if (m_entries.Count == 0)
                return;

            // The list renders newest-first, so the row's position is counted from the end.
            int displayIndex = m_entries.Count - 1 - m_selectedIndex;
            float itemTop = displayIndex * (ListItemHeight + ListItemGap);
            float itemBottom = itemTop + ListItemHeight;
            if (itemTop < m_listScroll)
                m_listScroll = itemTop;
            else if (itemBottom > m_listScroll + m_listPanelHeight)
                m_listScroll = itemBottom - m_listPanelHeight;

            m_listScroll = Mathf.Clamp(m_listScroll, 0f, ListScrollRange);
            ApplyListScroll();
        }

        // Once the page has scrolled the Add/Delete row's resting top edge past the viewport top,
        // push the row back down by that overshoot so it stays at the top. The list panel rests
        // PinnedRowHeight below the row, so the same overshoot keeps it pinned right beneath it
        // (capped at m_listTravel so it stops at the card's bottom edge).
        // Rounded to whole pixels - legacy uGUI Text blurs on fractional positions.
        private void UpdatePins()
        {
            float scrolled = ((RectTransform)m_scrollContent.transform).anchoredPosition.y;
            float pinned = Mathf.Round(Mathf.Max(0f, scrolled - m_buttonRowTopOffset));
            m_pinnedAmount = pinned;

            m_addButton.anchoredPosition = new Vector2(m_addButton.anchoredPosition.x, m_buttonRestY - pinned);
            m_deleteButton.anchoredPosition = new Vector2(m_deleteButton.anchoredPosition.x, m_buttonRestY - pinned);
            m_tabStrip.anchoredPosition = new Vector2(m_tabStrip.anchoredPosition.x, m_buttonRestY - pinned);

            var list = (RectTransform)m_listContent.transform;
            list.anchoredPosition = new Vector2(list.anchoredPosition.x, Mathf.Round(-m_panelsTopOffset) - Mathf.Min(pinned, m_listTravel));
        }

        // Keeps the scroll position when the shown entry or tab changes, so the same setting stays in
        // view. Only pulls it back when the new content is shorter, so the page can't be left
        // scrolled past its own end.
        private void ClampScroll()
        {
            float maxScroll = Mathf.Max(0f, m_totalContentHeight - RedeemWizard.Step2ContentHeight);
            SetScroll(Mathf.Clamp(((RectTransform)m_scrollContent.transform).anchoredPosition.y, 0f, maxScroll));
        }

        private void SetScroll(float y)
        {
            var rt = (RectTransform)m_scrollContent.transform;
            rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, y);
            UpdatePins();
        }

        /// <summary>
        /// Re-syncs the whole editor from <paramref name="entries"/> - called whenever the owning
        /// type-form's own Populate() runs (type-switch re-entry, edit-mode entry, or a fresh
        /// create session). <paramref name="getRandom"/>/<paramref name="setRandom"/> read/write
        /// the redeem's random flag.
        /// </summary>
        public void Populate(List<TEntry> entries, Func<bool> getRandom, Action<bool> setRandom)
        {
            m_entries = entries ?? new List<TEntry>();
            m_getRandom = getRandom;
            m_setRandom = setRandom;
            m_selectedIndex = m_entries.Count > 0 ? Mathf.Clamp(m_selectedIndex, 0, m_entries.Count - 1) : 0;

            m_randomToggle.isOn = m_getRandom();

            RefreshList();
            RefreshCard();
            SetScroll(0f);
        }

        private void OnAddClicked()
        {
            m_entries.Add(new TEntry());
            m_selectedIndex = m_entries.Count - 1;
            RefreshList();
            RefreshCard();
            ScrollListToSelected();
            ClampScroll();
        }

        private void OnDeleteClicked()
        {
            if (m_entries.Count == 0)
                return;

            m_entries.RemoveAt(m_selectedIndex);
            m_selectedIndex = m_entries.Count > 0 ? Mathf.Clamp(m_selectedIndex, 0, m_entries.Count - 1) : 0;
            RefreshList();
            RefreshCard();
            ClampScroll();
        }

        private void OnEntryClicked(string key)
        {
            m_selectedIndex = int.Parse(key);
            m_selectorList.Select(key);
            RefreshCard();
            ClampScroll();
        }

        /// <summary>
        /// Re-renders just the left list's row labels (via the caller's <c>itemLabel</c>) without
        /// touching the form card - for when an edit in the form changes what the row should say
        /// (e.g. picking a prefab renames "New creature").
        /// </summary>
        public void RefreshListLabels() => RefreshList();

        /// <summary>
        /// The setting rows for <paramref name="data"/>, the selected entry or a part of it.
        /// <paramref name="getData"/> gives the same part of any entry, or null when it has none: the All
        /// buttons skip those entries.
        /// </summary>
        public EntrySettingRows<TData> Rows<TData>(Step2RowLayout layout, TData data, Func<TEntry, TData> getData) where TData : CloneableData
        {
            return new EntrySettingRows<TData>(layout, data, (label, copy, hasSetting) => () => ApplyToAll(label,
                entry => getData(entry) is TData other && (hasSetting == null || hasSetting(other)),
                entry => copy(getData(entry))));
        }

        /// <summary>
        /// Copies one setting of the selected entry to every other entry that has it, after asking.
        /// </summary>
        /// <param name="label">The setting's row title, for the dialog and the toast.</param>
        /// <param name="hasSetting">Whether an entry has this setting; the others are skipped.</param>
        /// <param name="copy">Writes the selected entry's value into the given entry. Lists and nested
        /// data must be copied, not shared between the entries.</param>
        public void ApplyToAll(string label, Func<TEntry, bool> hasSetting, Action<TEntry> copy)
        {
            // The selected entry already has the value, and its rows hold on to its lists.
            TEntry selected = m_entries[m_selectedIndex];
            List<TEntry> targets = m_entries.FindAll(entry => entry != selected && hasSetting(entry));

            if (targets.Count == 0)
            {
                ToastNotifications.Show($"No other entry in the list has the setting '{label}'.", ToastType.Warning);
                return;
            }

            string entries = targets.Count == 1 ? "1 other entry" : $"{targets.Count} other entries";
            m_confirmDialog.Show(
                "Apply to all?",
                $"Apply this entry's '{label}' to {entries}? This replaces what they have now.",
                onConfirm: () =>
                {
                    foreach (TEntry entry in targets)
                        copy(entry);

                    // A row's label can show the setting (e.g. Amount).
                    RefreshList();
                    ToastNotifications.Show($"'{label}' applied to {entries}.", ToastType.Success);
                },
                confirmText: "Apply",
                // Doing anything else drops the question: the value it was asked for could change by then.
                closeOnOtherInput: true);
        }

        private void RefreshList()
        {
            var items = new List<(string Key, string Label)>();
            // Entries are stored in add order but rendered newest-first; keys stay the data index.
            for (int i = m_entries.Count - 1; i >= 0; i--)
                items.Add((i.ToString(), m_itemLabel(m_entries[i]) ?? $"Entry {i + 1}"));

            // Old buttons are cleared (Destroy is end-of-frame, same as the card) so a rebuild
            // doesn't stack a second set on the panel.
            GuiHelper.ClearContainer(m_listItems);
            m_listHeight = m_selectorList.Build(m_listItems.transform, items, ListWidth - 8f, ListItemHeight, ListItemGap, OnEntryClicked);

            // Picking an entry only changes which one is shown, so it stays usable in view-only mode
            // (+ Add / Delete do not).
            foreach (Button entryButton in m_listItems.GetComponentsInChildren<Button>(true))
                GuiHelper.KeepInteractiveInViewOnly(entryButton.gameObject);

            m_selectorList.Select(m_entries.Count > 0 ? m_selectedIndex.ToString() : null);
            LayoutPanels();
        }

        private void RefreshCard()
        {
            // ApplyToAll's question belongs to the entry that was shown, also when the card changes without a click.
            m_confirmDialog.Hide();

            GuiHelper.ClearContainer(m_cardRoot);
            m_formHeight = 0f;

            // Hidden until the caller's entry form opts in via BuildTabs.
            m_tabStrip.gameObject.SetActive(false);

            if (m_entries.Count == 0)
            {
                GuiHelper.CreateCardText(m_cardRoot, "No entries yet - click + Add to create one.",
                    -EmptyTextInset, 14, GUIManager.Instance.ValheimBeige, CardContentWidth - 2f * EmptyTextInset);
                LayoutPanels();
                return;
            }

            m_buildEntryForm(m_cardRoot, m_entries[m_selectedIndex]);
        }
    }
}
