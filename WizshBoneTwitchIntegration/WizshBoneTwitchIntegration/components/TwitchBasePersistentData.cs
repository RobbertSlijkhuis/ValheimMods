using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Components
{
    [Flags]
    internal enum PersistentComponentFlags
    {
        None         = 0,
        Freeze       = 1 << 0,
        ToggleDoor   = 1 << 1,
        Piece        = 1 << 2,
        HazardDamage      = 1 << 3,

        // No longer used, a boat's builder decides this now (see Awake). Boats in live worlds still have this bit saved,
        // so don't reuse it.
        ShipSafeZone      = 1 << 4,

        Creature          = 1 << 5,
        Destruction       = 1 << 6,

        // Marker only, no component to rehydrate - see TwitchBasePersistentData.IsRedeemSpawn.
        RedeemSpawn       = 1 << 7,

        // Appended after RedeemSpawn rather than renumbered - existing bits are already saved in
        // ZDOs on live worlds, and renumbering would corrupt that saved flag data.
        ShipIdlePhysics   = 1 << 8,
        SpawnScale        = 1 << 9,
        RagdollRecolor    = 1 << 10,
        ImpactSettings    = 1 << 11,
    }

    internal class TwitchBasePersistentData : MonoBehaviour
    {
        private ZNetView m_netView;
        private static readonly int s_activeComponentsHash = "WBTI_ActiveComponents".GetStableHashCode();

        // General marker for "this instance was spawned by a Twitch redeem". Unlike the other
        // PersistentComponentFlags, it isn't gated by redeem config (e.g. duration == 0 / indefinite
        // means no other persistent component ever gets attached) - it's set unconditionally on every
        // redeem spawn so remove commands can still identify Twitch-spawned objects. Pair with a
        // type-specific component (Door, Ship, ImpactEffect, etc.) to narrow down what kind of object it is.
        private bool m_isRedeemSpawn;
        public bool IsRedeemSpawn => m_isRedeemSpawn;

        /// <summary>The redeem marker straight from the ZDO, for code that runs before or without this component.</summary>
        public static bool HasRedeemSpawnMark(ZDO zdo)
        {
            var flags = (PersistentComponentFlags)zdo.GetInt(s_activeComponentsHash, 0);
            return flags.HasFlag(PersistentComponentFlags.RedeemSpawn);
        }

        public void MarkRedeemSpawn()
        {
            m_isRedeemSpawn = true;
            SetFlag(PersistentComponentFlags.RedeemSpawn, true);
        }

        // Who redeemed this object into the world (Twitch user ID + the redeem's raw, prefix-free
        // title), stored once as "id|rawTitle". Same replicate-through-the-ZDO pattern as the other
        // persistent data: the spawning client writes it once (see RedeemerTagHelper), every
        // client's Awake reads it back - no RPC. Used to credit the streamer's death to a redeem
        // (see DeathCreditHelper), and by a redeem creature to know whose chat it shows (TwitchCreatureClaim).
        // Written for every redeem with a redeemer ID, the streamer's own included; absent for a test redeem
        // while the streamer is logged out, which has no ID.
        private static readonly int s_redeemerHash = "WBTI_Redeemer".GetStableHashCode();
        private string m_redeemerId;
        private string m_redeemerRawTitle;

        // World time in ms until which the redeemer counts, for something that only comes out of an object a redeem hit
        // (a falling tree). 0: for as long as the object exists.
        private static readonly int s_redeemerUntilHash = "WBTI_Redeemer_Until".GetStableHashCode();
        private long m_redeemerUntilMs;

        public bool HasRedeemer => !string.IsNullOrEmpty(m_redeemerId) && !IsExpired(m_redeemerUntilMs, RedeemSourceHelper.NowMs);
        public string RedeemerId => m_redeemerId;
        public string RedeemerRawTitle => m_redeemerRawTitle;

        public void SetRedeemer(string id, string rawTitle)
        {
            if (string.IsNullOrEmpty(id))
                return;

            m_redeemerId = id;
            m_redeemerRawTitle = rawTitle ?? "";

            // One-time config: written by the client that spawned the object (always its owner then).
            if (m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                return;

            m_netView.GetZDO().Set(s_redeemerHash, $"{m_redeemerId}|{m_redeemerRawTitle}");
        }

        private void ReadRedeemer()
        {
            string stored = m_netView.GetZDO().GetString(s_redeemerHash, "");
            int separator = stored.IndexOf('|');

            if (separator <= 0)
                return;

            m_redeemerId = stored.Substring(0, separator);
            m_redeemerRawTitle = stored.Substring(separator + 1);
            m_redeemerUntilMs = m_netView.GetZDO().GetLong(s_redeemerUntilHash, 0L);
        }

        /// <summary>Whether a redeemer that counts until the given time no longer does. Pure, for TestDeathCreditCommand.</summary>
        public static bool IsExpired(long untilMs, long nowMs)
        {
            return untilMs != 0L && nowMs > untilMs;
        }

        // What an object that a redeem's object created gets from it (RedeemSourceHelper.HandDown), next to the redeemer:
        // what it may damage, and the damage multiplier of the redeem creature it comes from. The redeem's damage itself
        // is TwitchPersistentDamage's.
        private static readonly int s_handedDownProtectionHash = "WBTI_HandedDown_Protection".GetStableHashCode();
        private static readonly int s_handedDownMultiplierHash = "WBTI_HandedDown_DamageMultiplier".GetStableHashCode();

        /// <summary>
        /// The redeemer straight from the ZDO, null when it has none or it no longer counts. creditUntilMs is 0 when it
        /// counts for as long as the object exists.
        /// </summary>
        public static RedeemCredit? ReadCredit(ZDO zdo, out long creditUntilMs)
        {
            creditUntilMs = 0L;

            string stored = zdo != null ? zdo.GetString(s_redeemerHash, "") : "";
            int separator = stored.IndexOf('|');

            if (separator <= 0)
                return null;

            creditUntilMs = zdo.GetLong(s_redeemerUntilHash, 0L);

            if (IsExpired(creditUntilMs, RedeemSourceHelper.NowMs))
                return null;

            return new RedeemCredit(stored.Substring(0, separator), stored.Substring(separator + 1));
        }

        public static RedeemProtection? ReadHandedDownProtection(ZDO zdo)
        {
            return zdo != null ? RedeemProtection.FromInt(zdo.GetInt(s_handedDownProtectionHash, 0)) : null;
        }

        public static float ReadHandedDownMultiplier(ZDO zdo)
        {
            return zdo != null ? zdo.GetFloat(s_handedDownMultiplierHash, 1f) : 1f;
        }

        /// <summary>On an object this game just created (so it owns it), before this component's Awake reads it.</summary>
        public static void WriteHandedDown(ZDO zdo, RedeemSource source)
        {
            if (source.Credit.HasValue)
            {
                zdo.Set(s_redeemerHash, $"{source.Credit.Value.Id}|{source.Credit.Value.Title}");

                if (source.CreditUntilMs != 0L)
                    zdo.Set(s_redeemerUntilHash, source.CreditUntilMs);
            }

            if (source.Protection.HasValue)
                zdo.Set(s_handedDownProtectionHash, source.Protection.Value.ToInt());

            if (source.DamageMultiplier != 1f)
                zdo.Set(s_handedDownMultiplierHash, source.DamageMultiplier);
        }

        /// <summary>
        /// The redeemer's Twitch ID straight from the ZDO, "" when it has none. For code that may run before this
        /// component's Awake (the order of components' Awake on one object isn't fixed).
        /// </summary>
        public static string ReadRedeemerId(ZDO zdo)
        {
            string stored = zdo != null ? zdo.GetString(s_redeemerHash, "") : "";
            int separator = stored.IndexOf('|');

            return separator > 0 ? stored.Substring(0, separator) : "";
        }

        // The id of the redeem that spawned this object (RedeemData.id), which the persistent components resolve
        // their config by. Only those components store it (TwitchPersistentDamage, TwitchPiecePersistentData,
        // TwitchCreaturePersistentData, TwitchSurpriseChest); other redeem objects, e.g. the time stop zone, have none.
        // Unlike the redeemer tag above it is also stored for a test redeem while the streamer is logged out.
        // Absent on objects saved before ids were stored; those resolve by title and get the id written on load.
        private static readonly int s_redeemIdHash = "WBTI_RedeemId".GetStableHashCode();
        private string m_redeemId;

        public string RedeemId => m_redeemId;

        /// <summary>Whether the ZDO holds the id of the redeem that spawned the object, for code that runs before or without this component.</summary>
        public static bool HasRedeemId(ZDO zdo)
        {
            return ReadRedeemId(zdo) != "";
        }

        public static string ReadRedeemId(ZDO zdo)
        {
            return zdo.GetString(s_redeemIdHash, "");
        }

        /// <summary>On an object this game just created, before this component's Awake reads it.</summary>
        public static void WriteRedeemId(ZDO zdo, string id)
        {
            if (!string.IsNullOrEmpty(id))
                zdo.Set(s_redeemIdHash, id);
        }

        private const float RedeemIdRetryInterval = 2f; // MIGRATION(1.0.3): 1.0.2 objects without a redeem id.

        // Set once: an object keeps the id it was first given, so one whose redeem was deleted is never rebound to
        // another redeem. At spawn the spawner owns the object and the id is written at once. An object saved before
        // ids were stored is migrated by its owner: every game that loads it runs this, and one that isn't the owner
        // waits until it is (the server hands out an owner within 2 s when there is none) or the owner has written it.
        // Never takes ownership (see "Never take ownership to write" in CLAUDE.md).
        public void SetRedeemId(string id)
        {
            if (string.IsNullOrEmpty(id) || !string.IsNullOrEmpty(m_redeemId))
                return;

            m_redeemId = id;

            if (m_netView == null || !m_netView.IsValid())
                return;

            if (m_netView.IsOwner())
                m_netView.GetZDO().Set(s_redeemIdHash, id);
            else // MIGRATION(1.0.3): 1.0.2 objects without a redeem id; at spawn the spawner is the owner.
                InvokeRepeating(nameof(WriteRedeemIdWhenOwner), RedeemIdRetryInterval, RedeemIdRetryInterval);
        }

        // MIGRATION(1.0.3): 1.0.2 objects without a redeem id.
        // Runs until the id is in the ZDO: written here once this client owns the object, or by its owner meanwhile. The
        // owner's id wins: another game can have found a different redeem by title, so this game takes the saved one.
        private void WriteRedeemIdWhenOwner()
        {
            ZDO zdo = m_netView != null && m_netView.IsValid() ? m_netView.GetZDO() : null;

            if (zdo != null)
            {
                string saved = zdo.GetString(s_redeemIdHash, "");

                if (saved != "")
                    m_redeemId = saved;
                else if (!m_netView.IsOwner())
                    return;
                else
                    zdo.Set(s_redeemIdHash, m_redeemId);
            }

            CancelInvoke(nameof(WriteRedeemIdWhenOwner));
        }

        // MIGRATION(1.0.3): commit 6b3f5a53 made boats, chests, portals and crops indestructible by writing -1 into the
        // saved health and keeping the original under "WBTI_origHealth". Commit 65b0dfac replaced that with the damage
        // patches but never wrote the original back, so those objects still have -1, and vanilla skips every hit on an
        // object whose saved health is <= 0 (WearNTear.RPC_Damage/ApplyDamage, Destructible.RPC_Damage): they can't be
        // damaged at all, whatever the indestructible setting says. The owner writes the original back and sets the key
        // to NaN (a removal can't reach other games). Every game that loads the object runs this; one that isn't the owner checks again until the owner has
        // done it or it becomes the owner itself (the server hands out an owner within 2 s when there is none). Never
        // takes ownership (see "Never take ownership to write" in CLAUDE.md).
        private static readonly int s_legacyOrigHealthHash = "WBTI_origHealth".GetStableHashCode();
        private const float LegacyHealthRetryInterval = 2f;

        private void StartLegacyHealthRestore()
        {
            if (float.IsNaN(m_netView.GetZDO().GetFloat(s_legacyOrigHealthHash, float.NaN)))
                return;

            if (!TryRestoreLegacyHealth())
                InvokeRepeating(nameof(RestoreLegacyHealthWhenOwner), LegacyHealthRetryInterval, LegacyHealthRetryInterval);
        }

        private void RestoreLegacyHealthWhenOwner()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid() || TryRestoreLegacyHealth())
                    CancelInvoke(nameof(RestoreLegacyHealthWhenOwner));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchBasePersistentData.RestoreLegacyHealthWhenOwner failed: " + e);
            }
        }

        // True when done: the key is NaN or missing (this owner set it to NaN, or the owner did and this game got the
        // ZDO, or it was never set).
        private bool TryRestoreLegacyHealth()
        {
            ZDO zdo = m_netView.GetZDO();
            float original = zdo.GetFloat(s_legacyOrigHealthHash, float.NaN);

            if (float.IsNaN(original))
                return true;

            if (!m_netView.IsOwner())
                return false;

            // Only the -1 the old code wrote. A piece repaired with the hammer since then already has its health back
            // (vanilla WearNTear.RPC_Repair) and keeps it; only the key is removed.
            if (zdo.GetFloat(ZDOVars.s_health, 0f) < 0f)
            {
                zdo.Set(ZDOVars.s_health, original);

                // Same as vanilla WearNTear.RPC_Repair: every game updates the piece's damage visual.
                if (GetComponent<WearNTear>() != null)
                    m_netView.InvokeRPC(ZNetView.Everybody, "RPC_HealthChanged", original);

                Jotunn.Logger.LogWarning($"[WBTI] Restored the health of '{name}' to {original}: it had -1 from the old indestructible setting.");
            }

            // NaN, not RemoveFloat: a removal stays on this game only (no revision bump, and a received ZDO only adds
            // keys, ZDO.Deserialize), so every other game would keep retrying. NaN reaches every game and the save.
            zdo.Set(s_legacyOrigHealthHash, float.NaN);
            return true;
        }

        public void Awake()
        {
            try
            {
                m_netView = gameObject.GetComponent<ZNetView>();

                if (m_netView == null || !m_netView.IsValid())
                    return;

                // Read before the early return below, which skips objects with no active flags.
                ReadRedeemer();
                m_redeemId = m_netView.GetZDO().GetString(s_redeemIdHash, "");

                StartClaimWatcher();

                // MIGRATION(1.0.3): health left at -1 by the old indestructible setting.
                StartLegacyHealthRestore();

                // Boats, chests, portals and crops carry their own indestructible/safe zone settings. The ward adds its
                // own (TwitchSafeZoneControls), as it is a custom piece.
                TwitchBuiltSettings.Kind? builtKind = TwitchBuiltSettings.KindOf(gameObject);
                if (builtKind != null)
                    TwitchBuiltSettings.Ensure(gameObject, builtKind.Value);

                // Every boat a player built, also before the mod was installed. The game saves who built it; a boat from a
                // redeem has no builder. One that is being built gets its builder after this (ShipPatchesWBTI).
                if (builtKind == TwitchBuiltSettings.Kind.Boat && m_netView.GetZDO().GetLong(ZDOVars.s_creator, 0L) != 0L)
                {
                    TwitchSafeZone.AttachToShip(gameObject);
                    PieceRemovalHelper.AllowRemoval(gameObject);
                }

                if (builtKind == TwitchBuiltSettings.Kind.Crop)
                    AddIfMissing<TwitchCropRemoval>();

                var flags = (PersistentComponentFlags)m_netView.GetZDO().GetInt(s_activeComponentsHash, 0);

                m_isRedeemSpawn = flags.HasFlag(PersistentComponentFlags.RedeemSpawn);

                if (flags == PersistentComponentFlags.None)
                    return;

                if (flags.HasFlag(PersistentComponentFlags.Freeze))
                    AddIfMissing<TwitchFreezeData>();

                if (flags.HasFlag(PersistentComponentFlags.ToggleDoor))
                    AddIfMissing<TwitchDoorPersistentData>();

                if (flags.HasFlag(PersistentComponentFlags.Piece))
                    AddIfMissing<TwitchPiecePersistentData>();

                if (flags.HasFlag(PersistentComponentFlags.HazardDamage))
                    AddIfMissing<TwitchPersistentDamage>();

                if (flags.HasFlag(PersistentComponentFlags.Creature))
                    AddIfMissing<TwitchCreaturePersistentData>();

                if (flags.HasFlag(PersistentComponentFlags.Destruction))
                    AddIfMissing<TwitchPersistentDestruction>();

                if (flags.HasFlag(PersistentComponentFlags.ShipIdlePhysics))
                    AddIfMissing<TwitchShipIdlePhysicsData>();

                if (flags.HasFlag(PersistentComponentFlags.SpawnScale))
                    AddIfMissing<TwitchScaledSpawn>();

                if (flags.HasFlag(PersistentComponentFlags.RagdollRecolor))
                    AddIfMissing<TwitchRagdollRecolor>();

                // MIGRATION(1.0.3): 1.0.2 shower and Detonate objects, the IsOldShowerObject part.
                if (flags.HasFlag(PersistentComponentFlags.ImpactSettings) || TwitchImpactSettings.IsOldShowerObject(gameObject, m_netView.GetZDO()))
                    AddIfMissing<TwitchImpactSettings>();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchBasePersistentData.Awake failed: " + e);
            }
        }

        // A component can already be on the prefab (e.g. TwitchPersistentDestruction on the weather and time stop zones),
        // and a second one would run everything twice.
        private void AddIfMissing<T>() where T : Component
        {
            if (gameObject.GetComponent<T>() == null)
                gameObject.AddComponent<T>();
        }

        // A manual claim lives only in the ZDO, and every game shows it only from there, the game that made it too
        // (see ClaimHelper). A ZDO has no change event, so every claimable instance (anything with a BaseAI, or a
        // Tameable for non-creature claims like a Rocky) polls its claim and hands each change to ClaimHelper.Apply.
        // The first read, here in Awake, sets up a claim the creature loads with (no claim effect); later changes are
        // live (with the effect). m_lastClaimData is the claim as last read from the ZDO, so a release knows which
        // colors to take off; it is never changed any other way.
        private const float ClaimWatchInterval = 1f;
        private ClaimData m_lastClaimData;

        private void StartClaimWatcher()
        {
            if (gameObject.GetComponent<BaseAI>() == null && gameObject.GetComponent<Tameable>() == null)
                return;

            m_lastClaimData = ClaimData.Read(m_netView.GetZDO());

            if (m_lastClaimData.IsClaimed)
                ClaimHelper.Apply(gameObject, new ClaimData(), m_lastClaimData, live: false);

            // Randomized start so every creature loaded in the same frame doesn't poll in the same frame.
            InvokeRepeating(nameof(WatchClaim), ClaimWatchInterval + UnityEngine.Random.value, ClaimWatchInterval);
        }

        private void WatchClaim()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                ClaimData current = ClaimData.Read(m_netView.GetZDO());

                if (current.SameAs(m_lastClaimData))
                    return;

                ClaimData previous = m_lastClaimData;
                m_lastClaimData = current;

                ClaimHelper.Apply(gameObject, previous, current, live: true);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchBasePersistentData.WatchClaim failed: " + e);
            }
        }

        public void SetFlag(PersistentComponentFlags flag, bool active)
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                    return;

                SetFlag(m_netView.GetZDO(), flag, active);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchBasePersistentData.SetFlag failed: " + e);
            }
        }

        /// <summary>The same on a ZDO directly, for an owner that may not have the object loaded. Owner only.</summary>
        public static void SetFlag(ZDO zdo, PersistentComponentFlags flag, bool active)
        {
            if (zdo == null || !zdo.IsOwner())
                return;

            var current = (PersistentComponentFlags)zdo.GetInt(s_activeComponentsHash, 0);
            var updated = active ? (current | flag) : (current & ~flag);
            zdo.Set(s_activeComponentsHash, (int)updated);
        }
    }
}
