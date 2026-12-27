using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Configs;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Gui.Tabs
{
    /// <summary>
    /// Settings tab content - built directly against RedesignUI.dc.html's structure: a title +
    /// one scrollable body holding 6 sections in a
    /// fixed order (Redeems, Chatting, Creatures, Indestructible, Safezones, Status HUD), each a header
    /// followed by 1- or 2-column field cards. Every field writes straight through
    /// ProfileSettingsHelper.Current + <see cref="ProfileSettingsPersistHelper.Persist"/> on
    /// change - no Save button. Hand-wired per field via <see cref="GuiFieldBuilder"/>'s generic
    /// widgets (no reflection over the settings object). Fields the mockup doesn't show (chattingCullingRange, the
    /// allowRedeemsOnBoats) are intentionally omitted, matching the mockup. The Status HUD section
    /// is not in the mockup - it was dropped by mistake and re-added so the HUD position stays
    /// configurable.
    /// </summary>
    internal class SettingsTab : IShellTabView
    {
        private GameObject m_root;
        private GameObject m_scrollContent;
        private float m_cursorY;

        // On a locked built-in profile, the settings that aren't the player's own (creatures,
        // indestructible, safezones) are view-only: CreateRow puts a CanvasGroup with `interactable`
        // off on each such row, which disables every input/toggle/reset button in it while keeping
        // the values visible. Which rows get it is decided per section (see m_lockNewRows). The
        // player's own settings stay editable: exactly the ones
        // ProfileSettingsData.CopyPersonalSettingsFrom keeps (Redeems, Chatting, Deaths, Status HUD
        // and "Show safe zone message").
        private bool m_isLocked;
        private bool m_lockNewRows;
        private Text m_descriptionText;

        // The "sounds loaded" label of the newest rebuild, kept up to date by DeathSoundHelper.OnReloaded.
        private static Text s_deathSoundStatus;
        private static bool s_deathSoundSubscribed;

        private const string DescriptionNormal = "Settings are specific to each profile.";
        private const string DescriptionLocked = "This is a built-in profile - only your own settings (Redeems, Chatting, Deaths, Status HUD) can be changed.";

        // Fresh, never-persisted instance used only to read each field's original default (for
        // the reset button next to text fields) without duplicating the literals from
        // ProfileSettingsData.cs here.
        private static readonly ProfileSettingsData Defaults = new ProfileSettingsData();

        // ── layout constants (same derived-from-shell-size pattern as ProfilesTab.cs) ──────────
        private const float ContentWidth = WizshBoneShellGUI.PanelWidth - ShellSidebar.Width;
        private const float ContentMargin = 30f;
        private const float ScrollContentWidth = ContentWidth - 2f * ContentMargin - ScrollableList.ScrollbarWidth;

        private const float TitleY = -30f;
        private const float TitleWidth = 300f;
        private const float DescriptionY = -50f;
        private const float ScrollTopInset = 72f;

        private const float SectionHeaderHeight = 35f;
        private const float SectionGap = 10f;
        private const float RowHeight = 120f;
        private const float RowSpacing = 10f;
        // The mockup's paired fields (e.g. "Enable redeems on login" + "Auto resolve") are two flex
        // columns inside ONE bordered card, not two separate cards with a gap between them - so the
        // two cells here sit flush against each other rather than being spaced apart.
        private const float ColGap = 0f;

        // GuiHelper.CreateTitle's text (used for section headers) doesn't pin a top pivot the way
        // CreateRow/CreateCell explicitly do - Jotunn's CreateText centers it - so a header placed
        // flush at the content's own top edge (y = 0) pokes its upper half above the viewport mask
        // and gets clipped when scrolled all the way up. This starting inset keeps the first
        // section header's top edge at/below that boundary, mirroring ProfilesTab's ListTopPadding.
        private const float ListTopPadding = 15f;

        public GameObject Create(GameObject parent)
        {
            m_root = UIContainer.Create(parent, "SettingsTab");

            float leftEdgeX = -(ContentWidth / 2f) + ContentMargin;
            GuiHelper.CreateTitle("Settings", m_root, new Vector2(leftEdgeX + TitleWidth / 2f, TitleY), width: TitleWidth);
            m_descriptionText = GuiHelper.CreateTabDescription(
                DescriptionNormal,
                m_root, new Vector2(0f, DescriptionY), width: ContentWidth - 2f * ContentMargin);

            m_scrollContent = ScrollableList.CreateStretched(
                m_root, "SettingsScroll",
                offsetMin: new Vector2(ContentMargin, ContentMargin),
                offsetMax: new Vector2(-ContentMargin, -ScrollTopInset),
                autoHideScrollbar: true);

            Rebuild();

            return m_root;
        }

        public void Refresh()
        {
            Rebuild();
        }

        private void Rebuild()
        {
            GuiHelper.ClearContainer(m_scrollContent);
            m_cursorY = -ListTopPadding;

            m_isLocked = ProfileManager.IsReadOnlyProfile(ProfileManager.ActiveProfile);
            m_descriptionText.text = m_isLocked ? DescriptionLocked : DescriptionNormal;

            BuildRedeemsSection();
            BuildChattingSection();
            BuildCreaturesSection();
            BuildIndestructibleSection();
            BuildSafezonesSection();
            BuildDeathsSection();
            BuildHudSection();

            ScrollableList.SetContentHeight(m_scrollContent, Mathf.Abs(m_cursorY));
        }

        // ── sections ─────────────────────────────────────────────────────────────────────────

        private void BuildRedeemsSection()
        {
            SectionHeader("Redeems");

            // The whole Redeems section is the player's own (see m_isLocked) - editable on a locked
            // profile too.
            m_lockNewRows = false;
            BoolFieldRow(
                ("Enable redeems on login", "Automatically turns redeems on when you connect",
                    () => ProfileSettingsHelper.Current.enableRedeemsOnLogin,
                    v => ProfileSettingsHelper.Current.enableRedeemsOnLogin = v,
                    Defaults.enableRedeemsOnLogin),
                ("Auto resolve", "Whether the redeems are resolved automaticly",
                    () => ProfileSettingsHelper.Current.autoResolveRedeems,
                    v => ProfileSettingsHelper.Current.autoResolveRedeems = v,
                    Defaults.autoResolveRedeems));

            GameObject prefixRow = CreateRow();
            float cellWidth = (ScrollContentWidth - ColGap) / 2f;
            BuildStringCell(prefixRow, -cellWidth / 2f - ColGap / 2f, cellWidth,
                "Redeem prefix", "Added in front of every redeem title. No trailing space needed, it's added automatically. Max 6 characters.",
                () => ProfileSettingsHelper.Current.redeemTitlePrefix,
                v =>
                {
                    RedeemManager.OnPrefixChanged(ProfileSettingsHelper.Current.redeemTitlePrefix, v);
                    ProfileSettingsHelper.Current.redeemTitlePrefix = v;
                },
                Defaults.redeemTitlePrefix,
                maxLength: ProfileSettingsHelper.MaxPrefixLength);
            BuildBoolCell(prefixRow, cellWidth / 2f + ColGap / 2f, cellWidth,
                ("Reject when in menus", "Auto reject and refund redeems while the game is paused or a menu is open, including the WizshBone window",
                    () => ProfileSettingsHelper.Current.rejectWhenPaused,
                    v => ProfileSettingsHelper.Current.rejectWhenPaused = v,
                    Defaults.rejectWhenPaused));

            BoolFieldRow(
                ("Reject when sleeping", "Auto reject and refund redeems while the streamer is in bed",
                    () => ProfileSettingsHelper.Current.rejectWhenSleeping,
                    v => ProfileSettingsHelper.Current.rejectWhenSleeping = v,
                    Defaults.rejectWhenSleeping),
                ("Reject when teleporting", "Auto reject and refund redeems while the streamer is teleporting",
                    () => ProfileSettingsHelper.Current.rejectWhenTeleporting,
                    v => ProfileSettingsHelper.Current.rejectWhenTeleporting = v,
                    Defaults.rejectWhenTeleporting));

            // Persist runs ApplyToLiveComponents, which re-syncs the redeems on Twitch when this changes.
            BoolFieldRow(
                ("Per-player boss kills", "Boss and creature kill conditions count your own kills. Off: the world's kills, shared with every player in it",
                    () => ProfileSettingsHelper.Current.progressionPerPlayer,
                    v => ProfileSettingsHelper.Current.progressionPerPlayer = v,
                    Defaults.progressionPerPlayer));
        }

        private void BuildHudSection()
        {
            SectionHeader("Status HUD");

            // The HUD is a purely local display preference - editable on a locked profile, kept on a sync.
            // Persist runs ApplyToLiveComponents, which repositions the live HUD immediately.
            m_lockNewRows = false;

            List<DropdownOption> positionOptions = Enum.GetValues(typeof(HudPosition))
                .Cast<HudPosition>()
                .Select(p => new DropdownOption(p.ToString(), HudPositionLabel(p)))
                .ToList();

            EnumFieldRow("HUD position", "Where the status HUD is shown. Set to Custom to use the X and Y offset below.",
                positionOptions,
                () => ProfileSettingsHelper.Current.hudPosition.ToString(),
                v =>
                {
                    if (Enum.TryParse(v, out HudPosition position))
                        ProfileSettingsHelper.Current.hudPosition = position;
                },
                Defaults.hudPosition.ToString());

            FloatFieldRow(
                ("HUD custom offset X", "Horizontal offset from the screen center when HUD position is Custom",
                    () => ProfileSettingsHelper.Current.hudOffsetX,
                    v => ProfileSettingsHelper.Current.hudOffsetX = v,
                    Defaults.hudOffsetX),
                ("HUD custom offset Y", "Vertical offset from the screen center when HUD position is Custom",
                    () => ProfileSettingsHelper.Current.hudOffsetY,
                    v => ProfileSettingsHelper.Current.hudOffsetY = v,
                    Defaults.hudOffsetY));
        }

        private void BuildDeathsSection()
        {
            SectionHeader("Deaths");

            // Like the HUD, purely local display and audio preferences - editable on a locked profile, kept on a sync.
            m_lockNewRows = false;

            BoolFieldRow(
                ("Show death counter", "Shows how many times this character has died at the top of the screen.",
                    () => ProfileSettingsHelper.Current.showDeathCounter,
                    v => ProfileSettingsHelper.Current.showDeathCounter = v,
                    Defaults.showDeathCounter),
                ("Show top death causers", "Lists the three viewers who caused the most deaths in this world under the death counter. Only shown while the death counter is.",
                    () => ProfileSettingsHelper.Current.showTopDeathCausers,
                    v => ProfileSettingsHelper.Current.showTopDeathCausers = v,
                    Defaults.showTopDeathCausers));

            BoolFieldRow(
                ("Show total death count", "On counts this character's deaths in every world. Off counts only the current world.",
                    () => ProfileSettingsHelper.Current.showTotalDeathCount,
                    v => ProfileSettingsHelper.Current.showTotalDeathCount = v,
                    Defaults.showTotalDeathCount),
                ("Enable death sounds", "Plays a random sound from the deathsounds folder when you die.",
                    () => ProfileSettingsHelper.Current.deathSoundsEnabled,
                    v => ProfileSettingsHelper.Current.deathSoundsEnabled = v,
                    Defaults.deathSoundsEnabled));

            GameObject soundRow = CreateRow();
            ForEachCell(2, (x, width, i) =>
            {
                if (i == 0)
                    BuildFloatCell(soundRow, x, width,
                        ("Death sound volume", "From 0.0 (silent) to 1.0. Applied on top of Valheim's master and sound effect volume.",
                            () => ProfileSettingsHelper.Current.deathSoundVolume,
                            v => ProfileSettingsHelper.Current.deathSoundVolume = Mathf.Clamp01(v),
                            Defaults.deathSoundVolume));
                else
                    BuildReloadDeathSoundsCell(soundRow, x, width);
            });
        }

        private static void BuildReloadDeathSoundsCell(GameObject row, float x, float width)
        {
            GameObject cell = CreateCell(row, x, width);
            GuiHelper.CreateCardTitle(cell, "Reload death sounds", width - 24f);
            GuiHelper.CreateCardButton(cell, "Reload", width, DeathSoundHelper.Reload);
            s_deathSoundStatus = GuiHelper.CreateCardDescription(cell, DeathSoundStatusText(), width - 24f, height: 38f);

            // One subscription for all rebuilds: it updates the label of the newest one.
            if (!s_deathSoundSubscribed)
            {
                DeathSoundHelper.OnReloaded += UpdateDeathSoundStatus;
                s_deathSoundSubscribed = true;
            }
        }

        private static void UpdateDeathSoundStatus()
        {
            // The label is destroyed with the cells of the rebuild it belongs to.
            if (s_deathSoundStatus != null)
                s_deathSoundStatus.text = DeathSoundStatusText();
        }

        private static string DeathSoundStatusText()
        {
            return $"{DeathSoundHelper.LoadedCount} sound(s) loaded (.wav, .ogg, .mp3), played for at most {DeathSoundHelper.MaxPlaySeconds:0} seconds. Files over {DeathSoundHelper.MaxClipSeconds:0} seconds are skipped.";
        }

        private static string HudPositionLabel(HudPosition position)
        {
            switch (position)
            {
                case HudPosition.BottomRight: return "Bottom right";
                case HudPosition.BottomLeft: return "Bottom left";
                case HudPosition.AboveMinimap: return "Above minimap";
                case HudPosition.UnderMinimap: return "Under minimap";
                default: return "Custom";
            }
        }

        private void BuildChattingSection()
        {
            SectionHeader("Chatting");

            // Chatting doesn't affect redeems or game mechanics - editable on a locked profile, kept on a sync.
            m_lockNewRows = false;
            BoolFieldRow(
                ("Enable in-game chatting feature", "Whether viewer chat messages are shown above creatures in-game",
                    () => ProfileSettingsHelper.Current.chattingEnabled,
                    v => ProfileSettingsHelper.Current.chattingEnabled = v,
                    Defaults.chattingEnabled),
                ("Free-for-all claiming", "First viewer to type !claim gets the creature, instead of only the selected user",
                    () => ProfileSettingsHelper.Current.chattingClaimFreeForAll,
                    v => ProfileSettingsHelper.Current.chattingClaimFreeForAll = v,
                    Defaults.chattingClaimFreeForAll));

            StringFieldRow("Chatting black list", "Prevents bots or viewers from being chosen for the chat feature",
                () => ProfileSettingsHelper.Current.chattingBlackList,
                v => ProfileSettingsHelper.Current.chattingBlackList = v,
                Defaults.chattingBlackList,
                isValid: TwitchChatting.IsUserBlacklistValid);

            IntFieldRow(
                ("Claim duration", "0 means permanent",
                    () => ProfileSettingsHelper.Current.chattingClaimDuration,
                    v => ProfileSettingsHelper.Current.chattingClaimDuration = v,
                    Defaults.chattingClaimDuration),
                ("Max chat balloons", "Max balloons shown at once",
                    () => ProfileSettingsHelper.Current.chattingMaxTalkers,
                    v => ProfileSettingsHelper.Current.chattingMaxTalkers = v,
                    Defaults.chattingMaxTalkers));

            FloatFieldRow(
                ("Scan radius", "Meters around player to scan for targets",
                    () => ProfileSettingsHelper.Current.chattingRadius,
                    v => ProfileSettingsHelper.Current.chattingRadius = v,
                    Defaults.chattingRadius),
                ("Scan interval", "Seconds between chat scans",
                    () => ProfileSettingsHelper.Current.chattingInterval,
                    v => ProfileSettingsHelper.Current.chattingInterval = v,
                    Defaults.chattingInterval));
        }

        private void BuildCreaturesSection()
        {
            SectionHeader("Creatures");
            m_lockNewRows = m_isLocked;

            BoolFieldRow(
                ("Same faction", "Spawned creatures won't attack each other",
                    () => ProfileSettingsHelper.Current.creaturesSameFaction,
                    v => ProfileSettingsHelper.Current.creaturesSameFaction = v,
                    Defaults.creaturesSameFaction),
                ("Health/damage scaling", "Scale spawned creatures by biome tier",
                    () => ProfileSettingsHelper.Current.creaturesScaling,
                    v => ProfileSettingsHelper.Current.creaturesScaling = v,
                    Defaults.creaturesScaling));

            FloatFieldRow(
                ("Damage scaling per biome tier", "Multiplier added per biome tier",
                    () => ProfileSettingsHelper.Current.creaturesDamageScale,
                    v => ProfileSettingsHelper.Current.creaturesDamageScale = v,
                    Defaults.creaturesDamageScale),
                ("Health scaling per biome tier", "Multiplier added per biome tier",
                    () => ProfileSettingsHelper.Current.creaturesHealthScale,
                    v => ProfileSettingsHelper.Current.creaturesHealthScale = v,
                    Defaults.creaturesHealthScale));

            FloatFieldRow(
                ("Max creature amount", "Max creatures spawned by the mod at once",
                    () => ProfileSettingsHelper.Current.creaturesMaxAmount,
                    v => ProfileSettingsHelper.Current.creaturesMaxAmount = v,
                    Defaults.creaturesMaxAmount),
                ("Max creature radius", "Meters from player creatures can spawn",
                    () => ProfileSettingsHelper.Current.creaturesMaxRadius,
                    v => ProfileSettingsHelper.Current.creaturesMaxRadius = v,
                    Defaults.creaturesMaxRadius));

            FloatFieldRow(
                ("Friendly follow radius with emote", "Meters friendly creatures will follow when emoted at",
                    () => ProfileSettingsHelper.Current.creaturesFollowRadius,
                    v => ProfileSettingsHelper.Current.creaturesFollowRadius = v,
                    Defaults.creaturesFollowRadius));
        }

        private void BuildIndestructibleSection()
        {
            SectionHeader("Indestructible");
            m_lockNewRows = m_isLocked;

            BoolFieldRow(
                ("Boats", "Makes boats you build from now on indestructible. Saved on each boat, so already built boats keep what they got",
                    () => ProfileSettingsHelper.Current.indestructibleBoats,
                    v => ProfileSettingsHelper.Current.indestructibleBoats = v,
                    Defaults.indestructibleBoats),
                ("Chests", "Makes chests you build from now on indestructible. Saved on each chest, so already built chests keep what they got",
                    () => ProfileSettingsHelper.Current.indestructibleChests,
                    v => ProfileSettingsHelper.Current.indestructibleChests = v,
                    Defaults.indestructibleChests));

            BoolFieldRow(
                ("Portals", "Makes portals you build from now on indestructible. Saved on each portal, so already built portals keep what they got",
                    () => ProfileSettingsHelper.Current.indestructiblePortals,
                    v => ProfileSettingsHelper.Current.indestructiblePortals = v,
                    Defaults.indestructiblePortals),
                ("Crops", "Makes crops you plant from now on indestructible. Saved on each crop, so already planted crops keep what they got",
                    () => ProfileSettingsHelper.Current.indestructibleVegetables,
                    v => ProfileSettingsHelper.Current.indestructibleVegetables = v,
                    Defaults.indestructibleVegetables));
        }

        private void BuildSafezonesSection()
        {
            SectionHeader("Safezones");
            m_lockNewRows = m_isLocked;

            GameObject buildableRow = CreateRow();
            ForEachCell(2, (x, width, i) =>
            {
                if (i == 0)
                    BuildBoolCell(buildableRow, x, width,
                        ("Twitch Ward buildable", "Disable to hide the ward from the Hammer build menu",
                            () => ProfileSettingsHelper.Current.wardEnabled,
                            v => ProfileSettingsHelper.Current.wardEnabled = v,
                            Defaults.wardEnabled));
                else
                    BuildIntCell(buildableRow, x, width,
                        ("Max Twitch Wards", "Most wards that can exist in the world at once. 0 means unlimited. Existing wards are kept if you lower it.",
                            () => ProfileSettingsHelper.Current.wardMaxCount,
                            v => ProfileSettingsHelper.Current.wardMaxCount = v,
                            Defaults.wardMaxCount));
            });

            // Show safe zone message is a personal preference that stays editable on a locked
            // profile (unlike the recipe next to it), so the row itself is unlocked and only the
            // recipe cell is locked.
            GameObject recipeRow = CreateRow(lockRow: false);
            ForEachCell(2, (x, width, i) =>
            {
                if (i == 0)
                {
                    BuildStringCell(recipeRow, x, width,
                        "Twitch Ward recipe", "Comma-separated item:amount pairs required to craft the ward",
                        () => ProfileSettingsHelper.Current.wardRecipe,
                        v =>
                        {
                            ProfileSettingsHelper.Current.wardRecipe = v;
                            ProfileSettingsHelper.ApplyWardRecipeSoon();
                        },
                        Defaults.wardRecipe,
                        isValid: v => RecipeHelper.GetAsPieceRequirementArray(v, null, null, out _) != null,
                        locked: m_isLocked);
                }
                else
                {
                    BuildBoolCell(recipeRow, x, width,
                        ("Show safe zone message", "Shows \"Streamer is in a safe zone!\" on screen while you are inside a safe zone.",
                            () => ProfileSettingsHelper.Current.showSafeZoneMessage,
                            v => ProfileSettingsHelper.Current.showSafeZoneMessage = v,
                            Defaults.showSafeZoneMessage));
                }
            });

            BoolFieldRow(
                ("Ward burns spawned creatures", "Damages mod-spawned creatures that enter the ward. For wards you build from now on; change a built ward on the ward itself",
                    () => ProfileSettingsHelper.Current.wardBurnCreatures,
                    v => ProfileSettingsHelper.Current.wardBurnCreatures = v,
                    Defaults.wardBurnCreatures),
                ("Ward pushes out spawned creatures", "Knocks mod-spawned creatures back outside the ward. For wards you build from now on; change a built ward on the ward itself",
                    () => ProfileSettingsHelper.Current.wardPushCreatures,
                    v => ProfileSettingsHelper.Current.wardPushCreatures = v,
                    Defaults.wardPushCreatures));

            BoolFieldRow(
                ("Add safezone to traders", "Creates a safezone around trader NPCs",
                    () => ProfileSettingsHelper.Current.safezoneTraders,
                    v => ProfileSettingsHelper.Current.safezoneTraders = v,
                    Defaults.safezoneTraders),
                ("Add safezone to boats", "For boats you build from now on. Saved on each boat, so already built boats keep what they got",
                    () => ProfileSettingsHelper.Current.safezoneBoats,
                    v => ProfileSettingsHelper.Current.safezoneBoats = v,
                    Defaults.safezoneBoats));
        }

        // ── generic row builders ────────────────────────────────────────────────────────────

        private void SectionHeader(string title)
        {
            // The previous row already leaves RowSpacing below it; SectionGap on top of that doubles
            // the space above a header. Skipped for the first header, which sits at ListTopPadding.
            if (m_cursorY < -ListTopPadding)
                m_cursorY -= SectionGap;

            Text header = GuiHelper.CreateTitle(title, m_scrollContent, new Vector2(0f, m_cursorY), width: ScrollContentWidth);
            GuiHelper.PivotToTop(header.rectTransform, m_cursorY);
            m_cursorY -= SectionHeaderHeight;
        }

        private void BoolFieldRow(params (string Title, string Description, Func<bool> Get, Action<bool> Set, bool Default)[] fields)
        {
            GameObject row = CreateRow();
            ForEachCell(fields.Length, (x, width, i) => BuildBoolCell(row, x, width, fields[i]));
        }

        private static void BuildBoolCell(GameObject row, float x, float width, (string Title, string Description, Func<bool> Get, Action<bool> Set, bool Default) f, bool locked = false)
        {
            GameObject cell = CreateCell(row, x, width, locked);
            GuiHelper.CreateCardTitle(cell, f.Title, width - 24f);
            // The toggle stays its usual fixed left-aligned width (see CreateBoolField) - only
            // the reset button's position comes from FieldAndResetLayout here.
            (_, _, float resetCenterX) = GuiHelper.FieldAndResetLayout(width);
            Toggle toggle = GuiFieldBuilder.CreateBoolField(cell, new Vector2(0f, -56f), width - 24f, f.Get(), v => { f.Set(v); ProfileSettingsPersistHelper.Persist(); });
            // Toggle.isOn is a no-op when already equal to the target value, so this only fires
            // the listener above (and persists) when a reset actually changes anything.
            GuiHelper.CreateResetButton(cell, resetCenterX, -58f, () => toggle.isOn = f.Default);
            GuiHelper.CreateCardDescription(cell, f.Description, width - 24f);
        }

        private void IntFieldRow(params (string Title, string Description, Func<int> Get, Action<int> Set, int Default)[] fields)
        {
            GameObject row = CreateRow();
            ForEachCell(fields.Length, (x, width, i) => BuildIntCell(row, x, width, fields[i]));
        }

        private static void BuildIntCell(GameObject row, float x, float width, (string Title, string Description, Func<int> Get, Action<int> Set, int Default) f, bool locked = false)
        {
            GameObject cell = CreateCell(row, x, width, locked);
            GuiHelper.CreateCardTitle(cell, f.Title, width - 24f);
            (float fieldWidth, float fieldCenterX, float resetCenterX) = GuiHelper.FieldAndResetLayout(width);
            InputField input = GuiFieldBuilder.CreateIntField(cell, new Vector2(fieldCenterX, -58f), fieldWidth, f.Get(), v => { f.Set(v); ProfileSettingsPersistHelper.Persist(); });
            GuiHelper.CreateResetButton(cell, resetCenterX, -58f, () => input.text = f.Default.ToString());
            GuiHelper.CreateCardDescription(cell, f.Description, width - 24f);
        }

        private void FloatFieldRow(params (string Title, string Description, Func<float> Get, Action<float> Set, float Default)[] fields)
        {
            GameObject row = CreateRow();
            ForEachCell(fields.Length, (x, width, i) => BuildFloatCell(row, x, width, fields[i]));
        }

        private static void BuildFloatCell(GameObject row, float x, float width, (string Title, string Description, Func<float> Get, Action<float> Set, float Default) f, bool locked = false)
        {
            GameObject cell = CreateCell(row, x, width, locked);
            GuiHelper.CreateCardTitle(cell, f.Title, width - 24f);
            (float fieldWidth, float fieldCenterX, float resetCenterX) = GuiHelper.FieldAndResetLayout(width);
            InputField input = GuiFieldBuilder.CreateFloatField(cell, new Vector2(fieldCenterX, -58f), fieldWidth, f.Get(), v => { f.Set(v); ProfileSettingsPersistHelper.Persist(); });
            GuiHelper.CreateResetButton(cell, resetCenterX, -58f, () => input.text = f.Default.ToString("G"));
            GuiHelper.CreateCardDescription(cell, f.Description, width - 24f);
        }

        private void EnumFieldRow(string title, string description, List<DropdownOption> options, Func<string> get, Action<string> set, string defaultValue)
        {
            GameObject row = CreateRow();
            GameObject cell = CreateCell(row, 0f, ScrollContentWidth);
            GuiHelper.CreateCardTitle(cell, title, ScrollContentWidth - 24f);

            (float fieldWidth, float fieldCenterX, float resetCenterX) = GuiHelper.FieldAndResetLayout(ScrollContentWidth);

            SearchableDropdown dropdown = new SearchableDropdown();
            dropdown.Build(cell, new Vector2(fieldCenterX, -58f), fieldWidth, GuiFieldBuilder.FieldHeight, options, get(), showSearch: false);
            dropdown.OnValueChanged += v => { set(v); ProfileSettingsPersistHelper.Persist(); };

            // SearchableDropdown.Value only repaints the label and doesn't raise OnValueChanged, so
            // a reset writes back and persists explicitly (same as Step2RowLayout.DropdownRow).
            GuiHelper.CreateResetButton(cell, resetCenterX, -58f, () =>
            {
                dropdown.Value = defaultValue;
                set(defaultValue);
                ProfileSettingsPersistHelper.Persist();
            });

            GuiHelper.CreateCardDescription(cell, description, ScrollContentWidth - 24f);
        }

        private static readonly Color InvalidFieldColor = Color.red;

        private void StringFieldRow(string title, string description, Func<string> get, Action<string> set, string defaultValue, int maxLength = 0, Func<string, bool> isValid = null)
        {
            GameObject row = CreateRow();
            BuildStringCell(row, 0f, ScrollContentWidth, title, description, get, set, defaultValue, maxLength, isValid);
        }

        private static void BuildStringCell(GameObject row, float x, float width, string title, string description, Func<string> get, Action<string> set, string defaultValue, int maxLength = 0, Func<string, bool> isValid = null, bool locked = false)
        {
            GameObject cell = CreateCell(row, x, width, locked);
            GuiHelper.CreateCardTitle(cell, title, width - 24f);

            (float fieldWidth, float fieldCenterX, float resetCenterX) = GuiHelper.FieldAndResetLayout(width);

            InputField input = GuiFieldBuilder.CreateInputField(cell, new Vector2(fieldCenterX, -58f), fieldWidth, get(), maxLength: maxLength);
            Color normalColor = input.textComponent.color;

            // A saved value can be invalid too.
            if (isValid != null && !isValid(get()))
                input.textComponent.color = InvalidFieldColor;

            input.onValueChanged.AddListener(v =>
            {
                set(v);
                ProfileSettingsPersistHelper.Persist();
                if (isValid != null)
                    input.textComponent.color = isValid(v) ? normalColor : InvalidFieldColor;
            });

            // Setting InputField.text (rather than calling set()/Persist() directly) reuses the
            // onValueChanged listener above, so a reset gets the exact same persist + validity-color
            // behavior as typing the default value in by hand.
            GuiHelper.CreateResetButton(cell, resetCenterX, -58f, () => input.text = defaultValue);

            GuiHelper.CreateCardDescription(cell, description, width - 24f);
        }

        /// <summary>
        /// Splits a row into 1 or 2 equal-width cells and invokes <paramref name="build"/> once
        /// per cell with that cell's center-x, width, and index - shared by every *FieldRow method
        /// above so the 1-vs-2-column math lives in one place.
        /// </summary>
        private static void ForEachCell(int count, Action<float, float, int> build)
        {
            if (count == 1)
            {
                build(0f, ScrollContentWidth, 0);
                return;
            }

            float cellWidth = (ScrollContentWidth - ColGap) / 2f;
            build(-cellWidth / 2f - ColGap / 2f, cellWidth, 0);
            build(cellWidth / 2f + ColGap / 2f, cellWidth, 1);
        }

        /// <param name="lockRow">Overrides <see cref="m_lockNewRows"/> for this row; null follows it.</param>
        private GameObject CreateRow(bool? lockRow = null)
        {
            GameObject row = new GameObject("Row");
            row.transform.SetParent(m_scrollContent.transform, false);

            RectTransform rt = row.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(ScrollContentWidth, RowHeight);
            rt.anchoredPosition = new Vector2(0f, m_cursorY);

            if (lockRow ?? m_lockNewRows)
                row.AddComponent<CanvasGroup>().interactable = false;

            m_cursorY -= RowHeight + RowSpacing;
            return row;
        }

        /// <param name="locked">View-only, like a locked row but for just this cell (a row can mix locked and editable cells).</param>
        private static GameObject CreateCell(GameObject row, float x, float width, bool locked = false)
        {
            GameObject cell = GuiHelper.CreateCard(row, new Vector2(x, 0f), width, RowHeight);

            if (locked)
                cell.AddComponent<CanvasGroup>().interactable = false;

            return cell;
        }
    }
}
