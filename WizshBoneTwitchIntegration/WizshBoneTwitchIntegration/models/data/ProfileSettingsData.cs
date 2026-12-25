using WizshBoneTwitchIntegration.Configs;

namespace WizshBoneTwitchIntegration.Models
{
    /// <summary>
    /// The "rules" settings that are scoped per-profile (as opposed to General/Debug/Performance,
    /// which stay global BepInEx config) - persisted in profiles/&lt;name&gt;/profile.yaml's
    /// "settings:" key (see ModData.settings) and edited through the Rules tab. Defaults
    /// mirror what these settings used to default to as BepInEx
    /// ConfigEntry&lt;T&gt; values in PluginConfig.cs.
    /// </summary>
    internal class ProfileSettingsData
    {
        // Chatting
        public bool chattingEnabled = true;
        public string chattingBlackList = "Nightbot, StreamElements";
        public int chattingClaimDuration = 300;
        public float chattingCullingRange = 50f;
        public float chattingInterval = 30f;
        public float chattingRadius = 60f;
        public int chattingMaxTalkers = 5;
        public bool chattingClaimFreeForAll = false;

        // Creatures
        public bool creaturesSameFaction = false;
        public float creaturesMaxAmount = 100f;
        public float creaturesMaxRadius = 100f;
        public bool creaturesScaling = true;
        public float creaturesDamageScale = 0.15f;
        public float creaturesHealthScale = 0.15f;
        public float creaturesFollowRadius = 30f;

        // Indestructible
        public bool indestructibleBoats = false;
        public bool indestructibleChests = false;
        public bool indestructiblePortals = false;
        public bool indestructibleVegetables = false;

        // Redeems
        public bool enableRedeemsOnLogin = true;
        public bool autoResolveRedeems = true;
        public string redeemTitlePrefix = "WBTI";
        public int redeemsDiscountPercent = 0;

        // Kill conditions of redeems and creatures (ProgressionConditions): true = this player's own kills
        // (their character's kill stats), false = the world's keys, shared by everyone in the world.
        // Material conditions are always the player's own.
        public bool progressionPerPlayer = true;

        // Rejections: auto reject (cancel + refund) redeems that arrive while the streamer is in
        // one of these states.
        public bool rejectWhenPaused = true;
        public bool rejectWhenSleeping = true;
        public bool rejectWhenTeleporting = true;

        // Twitch Ward
        public bool wardEnabled = true;
        public string wardRecipe = "FineWood:5, GreydwarfEye:5, SurtlingCore:1";
        public bool wardBurnCreatures = false;
        public bool wardPushCreatures = true;
        public float wardPushForce = 2000f;
        public int wardMaxCount = 0; // 0 = unlimited

        // Safezones
        public bool safezoneTraders = true;
        public bool safezoneBoats = false;

        // HUD
        public HudPosition hudPosition = HudPosition.UnderMinimap;
        public float hudOffsetX;
        public float hudOffsetY;
        public bool showDeathCounter = true;
        public bool showTopDeathCausers = false;
        public bool showTotalDeathCount = true; // false = only the current world's deaths
        public bool showSafeZoneMessage = true;

        // Death sounds (audio files in the deathsounds folder, see DeathSoundHelper)
        public bool deathSoundsEnabled = true;
        public float deathSoundVolume = 1f; // 0..1, on top of Valheim's master/SFX volume

        /// <summary>
        /// Copies the player's own settings: the ones an accepted sync keeps (SYNC_ISSUES.md
        /// decision 4) and a locked built-in profile still lets its user change. That is the
        /// Settings tab's whole Redeems section (login, auto resolve, prefix, the three rejects,
        /// per-player progression) plus the discount, all of Chatting, Deaths and Status HUD, and "Show safe zone message".
        /// Everything else is the profile's shared content. Keep in sync with the Settings/Home tab
        /// rows that stay editable on a locked profile.
        /// </summary>
        public void CopyPersonalSettingsFrom(ProfileSettingsData source)
        {
            redeemTitlePrefix = source.redeemTitlePrefix;
            rejectWhenPaused = source.rejectWhenPaused;
            rejectWhenSleeping = source.rejectWhenSleeping;
            rejectWhenTeleporting = source.rejectWhenTeleporting;

            chattingEnabled = source.chattingEnabled;
            chattingBlackList = source.chattingBlackList;
            chattingClaimDuration = source.chattingClaimDuration;
            chattingCullingRange = source.chattingCullingRange;
            chattingInterval = source.chattingInterval;
            chattingRadius = source.chattingRadius;
            chattingMaxTalkers = source.chattingMaxTalkers;
            chattingClaimFreeForAll = source.chattingClaimFreeForAll;

            enableRedeemsOnLogin = source.enableRedeemsOnLogin;
            autoResolveRedeems = source.autoResolveRedeems;
            redeemsDiscountPercent = source.redeemsDiscountPercent;
            progressionPerPlayer = source.progressionPerPlayer;

            hudPosition = source.hudPosition;
            hudOffsetX = source.hudOffsetX;
            hudOffsetY = source.hudOffsetY;
            showDeathCounter = source.showDeathCounter;
            showTopDeathCausers = source.showTopDeathCausers;
            showTotalDeathCount = source.showTotalDeathCount;
            showSafeZoneMessage = source.showSafeZoneMessage;

            deathSoundsEnabled = source.deathSoundsEnabled;
            deathSoundVolume = source.deathSoundVolume;
        }
    }
}
