using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// The profile settings that act on a built object, saved on the object itself (SYNC_ISSUES.md decision 3): whether
    /// it is indestructible, whether a boat has its safe zone, and whether a boat's or ward's zone pushes and burns
    /// spawned creatures. Every game reads the same ZDO value, so players with different profiles see the same world.
    ///
    /// Written once, from a player's settings: for a new build the builder's (the placing game owns the new object).
    /// An object built before this existed gets them from the first player whose game loads it: the owner writes its
    /// own, a player who isn't the owner sends theirs to the owner (<see cref="InitRpc"/>), and the owner writes
    /// whichever comes first. A dedicated server never uses its own settings: it has no player, and it owns the
    /// objects around (0,0,0) for good (its reference position never moves), so it only writes what a player sent.
    /// Until then every game uses its own settings, as before. Already built objects keep what they got; only a ward
    /// can be changed later (its panel, <see cref="TwitchSafeZoneControls"/>).
    /// </summary>
    internal class TwitchBuiltSettings : MonoBehaviour
    {
        public enum Kind
        {
            Boat,
            Chest,
            Portal,
            Crop,
            Ward,
        }

        // Saved in ZDOs: never renumber, only append.
        [Flags]
        public enum Flags
        {
            None           = 0,
            Set            = 1 << 0, // the value has been written; without it the rest means nothing
            Indestructible = 1 << 1,
            SafeZone       = 1 << 2,
            PushCreatures  = 1 << 3,
            BurnCreatures  = 1 << 4,
        }

        private static readonly int s_settingsHash = "WBTI_BuiltSettings".GetStableHashCode();

        // MIGRATION(1.0.3): objects built before this have no value. A player's game that isn't the owner sends its
        // settings to the owner (the first to arrive is written, later ones are ignored).
        private const string InitRpc = "WBTI_BuiltSettings_Init";

        // MIGRATION(1.0.3): a player's game keeps trying until the value is in the ZDO: the request can be lost, and an
        // object may have no owner yet (the server hands one out within 2 s).
        private const float WriteRetryInterval = 2f;

        private const Flags KnownFlags = Flags.Set | Flags.Indestructible | Flags.SafeZone | Flags.PushCreatures | Flags.BurnCreatures;

        private ZNetView m_netView;
        private Kind m_kind;
        private Flags m_flags;
        private bool m_initialized;

        /// <summary>
        /// Adds the settings to <paramref name="root"/> (the object with the ZNetView) if it has none yet, and returns them.
        /// </summary>
        public static TwitchBuiltSettings Ensure(GameObject root, Kind kind)
        {
            TwitchBuiltSettings settings = root.GetComponent<TwitchBuiltSettings>();

            if (settings == null)
                settings = root.AddComponent<TwitchBuiltSettings>();

            settings.Init(kind);
            return settings;
        }

        /// <summary>The kind of built object <paramref name="root"/> is, or null when it carries no built settings.</summary>
        public static Kind? KindOf(GameObject root)
        {
            if (root.GetComponent<Ship>() != null)
                return Kind.Boat;

            if (root.GetComponent<TeleportWorld>() != null)
                return Kind.Portal;

            if (root.GetComponent<Container>() != null && root.GetComponent<Piece>()?.m_primaryTarget == true)
                return Kind.Chest;

            if (root.GetComponent<Plant>()?.m_needCultivatedGround == true)
                return Kind.Crop;

            return null;
        }

        /// <summary>What a game with these profile settings gives a new object of this kind.</summary>
        public static Flags FromSettings(Kind kind, ProfileSettingsData settings)
        {
            Flags flags = Flags.Set;

            switch (kind)
            {
                case Kind.Boat:
                    if (settings.indestructibleBoats) flags |= Flags.Indestructible;
                    if (settings.safezoneBoats) flags |= Flags.SafeZone;
                    if (settings.wardPushCreatures) flags |= Flags.PushCreatures;
                    if (settings.wardBurnCreatures) flags |= Flags.BurnCreatures;
                    break;
                case Kind.Chest:
                    if (settings.indestructibleChests) flags |= Flags.Indestructible;
                    break;
                case Kind.Portal:
                    if (settings.indestructiblePortals) flags |= Flags.Indestructible;
                    break;
                case Kind.Crop:
                    if (settings.indestructibleVegetables) flags |= Flags.Indestructible;
                    break;
                case Kind.Ward:
                    if (settings.wardPushCreatures) flags |= Flags.PushCreatures;
                    if (settings.wardBurnCreatures) flags |= Flags.BurnCreatures;
                    break;
            }

            return flags;
        }

        /// <summary>
        /// Whether the object has <paramref name="flag"/>: from its ZDO once written, from this game's own settings until then.
        /// </summary>
        public bool Has(Flags flag)
        {
            Flags flags = m_flags.HasFlag(Flags.Set) ? m_flags : FromSettings(m_kind, ProfileSettingsHelper.Current);
            return (flags & flag) != 0;
        }

        /// <summary>Re-reads the ZDO, for a value that can change after it was written (a ward's push and burn).</summary>
        public void Refresh()
        {
            if (m_netView == null || !m_netView.IsValid())
                return;

            m_flags = (Flags)m_netView.GetZDO().GetInt(s_settingsHash, 0);
        }

        /// <summary>
        /// Turns <paramref name="flag"/> on or off in the ZDO. Owner only (see "Never take ownership to write" in
        /// CLAUDE.md): another game sends the change to the owner, which calls this.
        /// </summary>
        public void SetFlag(Flags flag, bool on)
        {
            if (m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                return;

            Refresh();

            Flags flags = m_flags.HasFlag(Flags.Set) ? m_flags : FromSettings(m_kind, ProfileSettingsHelper.Current);
            flags = on ? flags | flag : flags & ~flag;

            Write(flags | Flags.Set);
        }

        private void Init(Kind kind)
        {
            if (m_initialized)
                return;

            m_netView = GetComponent<ZNetView>();

            if (m_netView == null || !m_netView.IsValid())
                return;

            m_initialized = true;
            m_kind = kind;

            // Every game registers it: any game can be (or become) the owner.
            m_netView.Register<int>(InitRpc, RPC_Init);

            Refresh();

            if (m_flags.HasFlag(Flags.Set))
                return;

            // A dedicated server has no player of its own: it waits for a player's settings (RPC_Init).
            if (ZNet.instance == null || ZNet.instance.IsDedicated())
                return;

            if (!TryGiveOwnSettings())
                InvokeRepeating(nameof(GiveOwnSettingsUntilSet), WriteRetryInterval, WriteRetryInterval);
        }

        // MIGRATION(1.0.3): objects built before this have no value.
        // Runs on a player's game until the value is in the ZDO.
        private void GiveOwnSettingsUntilSet()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                Refresh();

                if (m_flags.HasFlag(Flags.Set) || TryGiveOwnSettings())
                    CancelInvoke(nameof(GiveOwnSettingsUntilSet));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchBuiltSettings.GiveOwnSettingsUntilSet failed: " + e);
            }
        }

        // A player's game: the owner writes its own settings (true: done), any other game sends them to the owner and
        // keeps checking (false). Without an owner yet nothing is sent: it would go to every game, and none would act.
        private bool TryGiveOwnSettings()
        {
            Flags own = FromSettings(m_kind, ProfileSettingsHelper.Current);

            if (m_netView.IsOwner())
            {
                Write(own);
                return true;
            }

            if (m_netView.GetZDO().HasOwner())
                m_netView.InvokeRPC(InitRpc, (int)own);

            return false;
        }

        // MIGRATION(1.0.3): the owner writes the first player's settings it gets. A later or repeated request is
        // ignored, so one that arrives late or twice changes nothing.
        private void RPC_Init(long sender, int value)
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                    return;

                Refresh();

                if (m_flags.HasFlag(Flags.Set))
                    return;

                Write(((Flags)value & KnownFlags) | Flags.Set);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchBuiltSettings.RPC_Init failed: " + e);
            }
        }

        private void Write(Flags flags)
        {
            m_netView.GetZDO().Set(s_settingsHash, (int)flags);
            m_flags = flags;
        }
    }
}
