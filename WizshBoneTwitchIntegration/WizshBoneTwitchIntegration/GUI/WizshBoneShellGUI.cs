using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using WizshBoneTwitchIntegration.Gui.Tabs;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Root of the new UI shell (round 2 of the UI redesign): one wood panel holding a sidebar,
    /// a top bar, and a main content area that swaps per active tab. Each tab's content is built
    /// by its own <see cref="IShellTabView"/> under GUI/tabs/ (currently just a stub label each -
    /// real per-tab content is future rounds' scope).
    ///
    /// Panel lifecycle: lazy-build-once, SetActive to show/hide, InputBlockGate push/pop; all tab
    /// roots are kept alive and SetActive switches between them (looping over <see cref="ShellTab"/>).
    /// </summary>
    internal class WizshBoneShellGUI
    {
        internal const float PanelWidth = 1200f;
        internal const float PanelHeight = 720f;

        private GameObject m_panel;
        private bool m_blockingInput;

        private readonly ShellSidebar m_sidebar = new ShellSidebar();
        private readonly ShellTopBar m_topBar = new ShellTopBar();
        private readonly NewsDialog m_newsDialog = new NewsDialog();
        private readonly LeaderboardsDialog m_leaderboardsDialog = new LeaderboardsDialog();
        private readonly MessagesPanel m_messagesPanel = new MessagesPanel();

        private readonly Dictionary<ShellTab, IShellTabView> m_tabViews = new Dictionary<ShellTab, IShellTabView>
        {
            { ShellTab.Home, new HomeTab() },
            { ShellTab.Profiles, new ProfilesTab() },
            { ShellTab.Redeems, new RedeemsTab() },
            { ShellTab.Settings, new SettingsTab() },
            { ShellTab.CreatureGroups, new CreatureGroupsTab() },
            { ShellTab.Viewers, new ViewersTab() },
            { ShellTab.Help, new HelpTab() },
        };

        private readonly Dictionary<ShellTab, GameObject> m_tabRoots = new Dictionary<ShellTab, GameObject>();

        private ShellTab m_activeTab = ShellTab.Home;

        /// <summary>
        /// Cached copy of <see cref="BuildGUI"/>'s local "navigate to Home, then show history"
        /// action, so <see cref="ShowHistory"/> can trigger it from outside the shell (see that
        /// method's own doc comment).
        /// </summary>
        private Action m_openHistory;

        /// <summary>
        /// The tab history was opened from, so its Back button returns there rather than staying
        /// on Home. Reset to Home by every <see cref="SelectTab"/> call (see <see cref="BuildGUI"/>).
        /// </summary>
        private ShellTab m_historyReturnTab = ShellTab.Home;

        public bool IsVisible => m_panel != null && m_panel.activeSelf;

        /// <summary>
        /// True while any modal dialog (News, Confirm, Input, Copy, Viewer edit) is up over the
        /// shell - <see cref="WizshBoneGUI.CloseShell"/> ignores F3 then, so the shell never closes
        /// underneath it. The dialogs are parented to CustomGUIFront rather than the shell panel, so
        /// hiding the shell wouldn't hide them. Detected through <see cref="InputBlockGate"/>, which
        /// every dialog pushes to: anything beyond the shell's own push is an open dialog.
        /// </summary>
        public bool IsModalOpen => m_blockingInput && InputBlockGate.Count > 1;

        public void Show(TwitchAuth auth, TwitchCustomRewards customRewards)
        {
            if (GUIManager.Instance == null || !GUIManager.CustomGUIFront)
                return;

            if (!m_blockingInput)
            {
                m_blockingInput = true;
                InputBlockGate.Push();
            }

            if (m_panel != null)
            {
                m_panel.transform.SetAsLastSibling();
                m_topBar.Refresh();
                m_tabViews[m_activeTab].Refresh();
                m_panel.SetActive(true);
                m_messagesPanel.ResetFilter(); // it may still be open from before the window was closed
                return;
            }

            m_panel = GUIManager.Instance.CreateWoodpanel(
                parent:    GUIManager.CustomGUIFront.transform,
                anchorMin: new Vector2(0.5f, 0.5f),
                anchorMax: new Vector2(0.5f, 0.5f),
                position:  new Vector2(0f, 0f),
                width:     PanelWidth,
                height:    PanelHeight,
                draggable: false
            );
            m_panel.transform.SetAsLastSibling();

            BuildGUI(auth, customRewards);
            m_panel.SetActive(true);
        }

        public void Close()
        {
            if (m_panel == null)
                return;

            m_panel.SetActive(false);

            if (m_blockingInput)
            {
                m_blockingInput = false;
                InputBlockGate.Pop();
            }
        }

        /// <summary>
        /// Unsubscribes from the static events BuildGUI subscribed to. Called when the owning
        /// <see cref="WizshBoneGUI"/> is destroyed (end of session): the events outlive the shell, so its handlers
        /// would otherwise keep running against destroyed GUI objects in every later session.
        /// </summary>
        public void Dispose()
        {
            ProfileSyncHelper.ProfileReceived -= OnProfileSynced;
            ProfileManager.ActiveProfileDataReplaced -= OnActiveProfileDataReplaced;
            m_messagesPanel.Dispose();

            if (m_tabViews[ShellTab.Redeems] is RedeemsTab redeemsTab)
                redeemsTab.Dispose();

            if (m_tabViews[ShellTab.Viewers] is ViewersTab viewersTab)
                viewersTab.Dispose();
        }

        /// <summary>
        /// Re-reads Twitch auth state into the top bar. Called by <see cref="WizshBoneGUI"/> every
        /// frame while the shell is visible.
        /// </summary>
        public void RefreshTopBar()
        {
            if (m_panel != null)
            {
                m_topBar.Refresh();
                m_messagesPanel.Refresh();
            }
        }

        /// <summary>
        /// Lets Home pick up live redeems/chatting changes that didn't come from its own toggles.
        /// Called by <see cref="WizshBoneGUI"/> every frame while the shell is visible.
        /// </summary>
        public void RefreshLiveTab()
        {
            if (m_panel != null && m_activeTab == ShellTab.Home && m_tabViews[ShellTab.Home] is HomeTab homeTab)
                homeTab.SyncLiveState();
        }

        /// <summary>
        /// Re-reads the active profile name into the sidebar's "Profile: {name}" group header.
        /// Called by <see cref="WizshBoneGUI"/> every frame while the shell is visible, same as
        /// <see cref="RefreshTopBar"/> - see <see cref="ShellSidebar.RefreshProfileGroupLabel"/>.
        /// </summary>
        public void RefreshSidebar()
        {
            if (m_panel != null)
                m_sidebar.RefreshProfileGroupLabel();
        }

        /// <summary>
        /// Shows the shell (building it if this is the first time it's ever been opened this
        /// session) and jumps straight to Home's history section. Used by
        /// harmony/LoginPatchesWBTI.cs's quit/logout confirm dialogs' "Open History" cancel
        /// option, which can fire before the player has ever pressed F3 - unlike
        /// <see cref="ShellTopBar.OnOpenHistoryRequested"/>/<c>RedeemsTab.OnOpenHistoryRequested</c>,
        /// which only fire while the shell is already open.
        /// </summary>
        public void ShowHistory(TwitchAuth auth, TwitchCustomRewards customRewards)
        {
            Show(auth, customRewards);
            m_openHistory?.Invoke();
        }

        /// <summary>
        /// Shows the News dialog over the shell if the embedded news is newer than the last one the
        /// player closed. Called by <see cref="WizshBoneGUI.ShowShell"/> (the F3 open, which always
        /// starts on Home) - deliberately not from <see cref="Show"/>/<see cref="ShowHistory"/>, so
        /// opening straight onto History never shows it.
        /// </summary>
        public void ShowNewsIfUnseen()
        {
            if (!IsVisible)
                return;

            if (NewsHelper.TryGetUnseenNews(out NewsData news))
                ShowNews(news);
        }

        private void OpenNews()
        {
            NewsData news = NewsHelper.LoadNews();
            if (news == null)
            {
                ToastNotifications.Show("No news available.", ToastType.Warning);
                return;
            }

            ShowNews(news);
        }

        private void ShowNews(NewsData news)
        {
            m_newsDialog.Show(news, () => NewsHelper.MarkSeen(news));
        }

        private void OpenLeaderboards()
        {
            m_leaderboardsDialog.Show();
        }

        private void BuildGUI(TwitchAuth auth, TwitchCustomRewards customRewards)
        {
            m_sidebar.Create(m_panel, SelectTab, Close, OpenNews, OpenLeaderboards);
            m_topBar.Create(m_panel, ShellSidebar.Width, auth, customRewards);
            ToastNotifications.Init(m_panel);

            GameObject content = GuiHelper.CreateRegion(
                m_panel, "Content",
                anchorMin: new Vector2(0f, 0f),
                anchorMax: new Vector2(1f, 1f),
                offsetMin: new Vector2(ShellSidebar.Width, 0f),
                offsetMax: new Vector2(0f, -ShellTopBar.Height));

            foreach (ShellTab tab in ShellTabExtensions.All)
                m_tabRoots[tab] = m_tabViews[tab].Create(content);

            // Over the content, under the toasts (ToastNotifications puts its container last on every toast).
            m_messagesPanel.Create(m_panel, syncId => Game.instance?.gameObject.GetComponent<WizshBoneGUI>()?.ShowSyncStatus(syncId));
            m_topBar.OnMessagesRequested = m_messagesPanel.Toggle;

            // Resolved before HomeTab's callback wiring below, since HomeTab's "Create a new redeem"
            // button needs to call RedeemsTab.OpenCreate() after switching tabs - wired here rather
            // than threaded through IShellTabView.Create, since no other tab needs cross-tab
            // navigation (yet).
            RedeemsTab redeemsTab = m_tabViews[ShellTab.Redeems] as RedeemsTab;

            Action openHistory = null;
            if (m_tabViews[ShellTab.Home] is HomeTab homeTab)
            {
                // History lives as an inline section owned by HomeTab (see
                // RedeemHistorySection/HomeTab.ShowHistory), not a shell-level overlay - so opening
                // it from a different tab (RedeemsTab's/ShellTopBar's "Open history" confirm-dialog
                // cancel options) means switching to Home first, then telling it to show the
                // section - the same "navigate then act" shape used below for "Create a new redeem",
                // just in reverse.
                openHistory = () =>
                {
                    ShellTab from = m_activeTab;
                    SelectTab(ShellTab.Home);
                    m_historyReturnTab = from; // after SelectTab, which resets it

                    // SelectTab(Home) above also highlighted Home in the sidebar (needed since
                    // RedeemHistorySection lives inside HomeTab's GameObject tree, so Home's root
                    // has to be the active one) - override that highlight back to the tab history
                    // was actually opened from, so e.g. opening from Redeems doesn't visually look
                    // like it navigated to Home. m_activeTab itself stays Home; only the sidebar's
                    // highlight is overridden.
                    if (from != ShellTab.Home)
                        m_sidebar.SetActiveTab(from);

                    homeTab.ShowHistory();
                };

                // Back from history returns to whichever tab it was opened from (Home's own
                // "View history" button never goes through openHistory, so it stays on Home).
                homeTab.OnHistoryBack = () =>
                {
                    ShellTab target = m_historyReturnTab;
                    m_historyReturnTab = ShellTab.Home;
                    if (target != ShellTab.Home)
                        SelectTab(target);
                };

                m_topBar.OnOpenHistoryRequested = openHistory;
                m_openHistory = openHistory;

                if (redeemsTab != null)
                {
                    homeTab.OnCreateRedeemRequested = () =>
                    {
                        SelectTab(ShellTab.Redeems);
                        redeemsTab.OpenCreate();
                    };
                }
            }

            // RedeemsTab's Test action needs to close the whole shell panel first (so the player
            // can actually see the effect play out) without holding a reference to this shell
            // class itself - same "wire a callback after construction" pattern as HomeTab above.
            if (redeemsTab != null)
            {
                redeemsTab.OnCloseRequested = Close;
                redeemsTab.OnOpenHistoryRequested = openHistory;
            }

            // ProfilesTab's switch-profile confirm dialog offers "Open history" too.
            if (m_tabViews[ShellTab.Profiles] is ProfilesTab profilesTab)
                profilesTab.OnOpenHistoryRequested = openHistory;

            GuiHelper.AddPanelBorder(m_panel, inset: 0f, thickness: GuiHelper.PanelBorderThickness, color: GuiHelper.PanelBorderColor);

            m_newsDialog.Init();
            m_leaderboardsDialog.Init();

            // BuildGUI runs once per shell, so these subscribe once; Dispose unsubscribes at the end of the session.
            ProfileSyncHelper.ProfileReceived += OnProfileSynced;
            ProfileManager.ActiveProfileDataReplaced += OnActiveProfileDataReplaced;

            SelectTab(ShellTab.Home);
        }

        /// <summary>
        /// An accepted sync just landed on disk. Re-reads whatever tab is showing (the others
        /// refresh themselves when selected). If it replaced the active profile, the open editor
        /// was already closed by <see cref="OnActiveProfileDataReplaced"/>.
        /// </summary>
        private void OnProfileSynced(string profileName)
        {
            if (IsVisible)
                m_tabViews[m_activeTab].Refresh();
        }

        /// <summary>
        /// The active profile's redeems/settings were replaced wholesale (switch, import, reload,
        /// sync). Closes any redeem editor open on the old data - from whichever tab triggered it -
        /// then re-reads whatever tab is showing, so nothing on screen keeps showing or editing
        /// stale data.
        /// </summary>
        private void OnActiveProfileDataReplaced(ProfileManager.ActiveProfileChange reason)
        {
            if (m_tabViews[ShellTab.Redeems] is RedeemsTab redeemsTab)
                redeemsTab.OnActiveProfileReplaced(reason);

            if (IsVisible)
                m_tabViews[m_activeTab].Refresh();
        }

        private void SelectTab(ShellTab tab)
        {
            m_historyReturnTab = ShellTab.Home;

            foreach (KeyValuePair<ShellTab, GameObject> kvp in m_tabRoots)
                kvp.Value.SetActive(kvp.Key == tab);

            m_activeTab = tab;
            m_sidebar.SetActiveTab(tab);
            m_tabViews[tab].Refresh();
        }
    }
}
