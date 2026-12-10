using System;
using UnityEngine;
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
        // (see DeathCreditHelper); absent for the streamer's own and test redeems, so they never credit.
        private static readonly int s_redeemerHash = "WBTI_Redeemer".GetStableHashCode();
        private string m_redeemerId;
        private string m_redeemerRawTitle;

        public bool HasRedeemer => !string.IsNullOrEmpty(m_redeemerId);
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
        }

        // The id of the redeem that spawned this object (RedeemData.id), which the persistent components resolve
        // their config by. Only those components store it (TwitchPersistentDamage, TwitchPiecePersistentData,
        // TwitchCreaturePersistentData, TwitchSurpriseChest); other redeem objects, e.g. the time stop zone, have none.
        // Unlike the redeemer tag above it is also stored for test and streamer redeems.
        // Absent on objects saved before ids were stored; those resolve by title and get the id written on load.
        private static readonly int s_redeemIdHash = "WBTI_RedeemId".GetStableHashCode();
        private string m_redeemId;

        public string RedeemId => m_redeemId;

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

                // Boats, chests, portals and crops carry their own indestructible/safe zone settings. The ward adds its
                // own (TwitchSafeZoneControls), as it is a custom piece.
                TwitchBuiltSettings.Kind? builtKind = TwitchBuiltSettings.KindOf(gameObject);
                if (builtKind != null)
                    TwitchBuiltSettings.Ensure(gameObject, builtKind.Value);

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

                if (flags.HasFlag(PersistentComponentFlags.ShipSafeZone))
                    TwitchSafeZone.AttachToShip(gameObject);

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

        // A manual creature claim is made (or renamed/released) by whichever client owns the chat, long
        // after other clients loaded the creature - and a ZDO has no change event, while Awake-time
        // rehydration only covers creatures that load afterwards. So every claimable instance (anything
        // with a BaseAI, or a Tameable for non-creature claims like a Rocky) polls its claim field and
        // hands any change to TwitchCreaturePersistentData. The first read here is the baseline, so a
        // creature that rehydrates normally in Awake isn't applied twice. An old claim moved to its own
        // keys gets the mover's colors saved, so that move can be a change: OnZdoChanged then recolors,
        // without the claim effect.
        private const float ClaimWatchInterval = 1f;
        private ClaimData m_lastClaimData;

        private void StartClaimWatcher()
        {
            if (gameObject.GetComponent<BaseAI>() == null && gameObject.GetComponent<Tameable>() == null)
                return;

            m_lastClaimData = ClaimData.Read(m_netView.GetZDO());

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

                m_lastClaimData = current;

                TwitchCreaturePersistentData creatureData = gameObject.GetComponent<TwitchCreaturePersistentData>();

                if (creatureData != null)
                    creatureData.OnZdoChanged();
                else if (current.IsClaimed)
                {
                    // Its Awake rehydrates from the ZDO. A live claim, so its Start plays the claim effect with the colors.
                    gameObject.AddComponent<TwitchCreaturePersistentData>().ApplyColors(removeOld: false, playEffect: true);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchBasePersistentData.WatchClaim failed: " + e);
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
