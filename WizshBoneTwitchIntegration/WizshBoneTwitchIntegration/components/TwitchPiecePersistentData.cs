using System;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// A piece placed by a redeem. Whether it drops its materials when destroyed is kept in its ZDO, so it is the same
    /// for everyone, also without the redeem. Its presence alone also marks the piece for IndestructibleHelper and the
    /// remove commands.
    /// </summary>
    internal class TwitchPiecePersistentData : MonoBehaviour
    {
        private static readonly int s_allowDropsHash = "WBTI_Piece_AllowDrops".GetStableHashCode();

        // MIGRATION(1.0.3): 1.0.2 pieces (also MigrationRetryInterval below).
        // Saved by the released 1.0.0 to 1.0.2 as "redeemerName|title". Only read, to migrate those pieces.
        private static readonly int s_oldDataHash = "WBTIPersistentPieceData".GetStableHashCode();

        private const float MigrationRetryInterval = 2f;

        private ZNetView m_netView;

        // MIGRATION(1.0.3): 1.0.2 pieces.
        // A piece from 1.0.2: its redeem's setting, null when this client doesn't have the redeem.
        private bool? m_oldAllowDrops;
        private bool m_isOld;

        // The materials taken off while drops are off, to put back if the saved setting turns out to allow them.
        private Piece.Requirement[] m_removedResources;

        public void Awake()
        {
            try
            {
                m_netView = gameObject.GetComponent<ZNetView>();

                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

                if (zdo.GetBool(s_allowDropsHash, out bool allowDrops))
                {
                    ApplyAllowDrops(allowDrops);
                    return;
                }

                // Just added to a piece that is being placed; SetData follows.
                // MIGRATION(1.0.3): 1.0.2 pieces, from here to the end of the try block.
                string oldData = zdo.GetString(s_oldDataHash, "");

                if (oldData == "")
                    return;

                m_isOld = true;
                m_oldAllowDrops = FindOldAllowDrops(oldData);

                // Until it is migrated, a client with the redeem applies it itself, as before.
                if (m_oldAllowDrops.HasValue)
                    ApplyAllowDrops(m_oldAllowDrops.Value);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchPiecePersistentData.Awake failed: " + e);
            }
        }

        // MIGRATION(1.0.3): 1.0.2 pieces.
        public void Start()
        {
            if (m_isOld)
                InvokeRepeating(nameof(MigrateOldPiece), 0f, MigrationRetryInterval);
        }

        /// <summary>At spawn, by the spawning client (the owner then).</summary>
        public void SetData(CustomRewardEvent customRewardEvent, SpawnAbilityData spawnAbilityData)
        {
            m_netView.GetZDO().Set(s_allowDropsHash, spawnAbilityData.allowDrops);

            TwitchBasePersistentData baseData = gameObject.GetComponent<TwitchBasePersistentData>();
            baseData?.SetFlag(PersistentComponentFlags.Piece, true);
            baseData?.SetRedeemId(customRewardEvent.RedeemId);

            ApplyAllowDrops(spawnAbilityData.allowDrops);
        }

        // MIGRATION(1.0.3): 1.0.2 pieces.
        // "redeemerName|title": a redeemer name has no '|', so the title is everything after the first one.
        private bool? FindOldAllowDrops(string oldData)
        {
            int separator = oldData.IndexOf('|');

            if (separator < 0)
                return null;

            string title = oldData.Substring(separator + 1);
            TwitchBasePersistentData baseData = gameObject.GetComponent<TwitchBasePersistentData>();
            RedeemData redeem = RedeemHelper.FindRedeem(baseData?.RedeemId, title);

            if (redeem?.spawnAbilityData == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not find redeem '{title}' of an old piece, skipping its settings.");
                return null;
            }

            // A piece saved before ids were stored gets its id written now (by its owner).
            baseData?.SetRedeemId(redeem.id);
            return redeem.spawnAbilityData.allowDrops;
        }

        // MIGRATION(1.0.3): 1.0.2 pieces.
        // Repeats until the ZDO holds the setting of this old piece: written here once this client owns it and has the
        // redeem, or by another owner meanwhile.
        private void MigrateOldPiece()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

                if (zdo.GetBool(s_allowDropsHash, out bool allowDrops))
                {
                    CancelInvoke(nameof(MigrateOldPiece));
                    ApplyAllowDrops(allowDrops);
                    return;
                }

                if (!m_oldAllowDrops.HasValue || !m_netView.IsOwner())
                    return;

                CancelInvoke(nameof(MigrateOldPiece));
                zdo.Set(s_allowDropsHash, m_oldAllowDrops.Value);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchPiecePersistentData.MigrateOldPiece failed: " + e);
            }
        }

        // Can run twice for an old piece: first with this client's redeem, then with what its owner saved, which wins.
        private void ApplyAllowDrops(bool allowDrops)
        {
            Piece piece = gameObject.GetComponent<Piece>();

            if (piece == null)
                return;

            if (!allowDrops && m_removedResources == null)
            {
                m_removedResources = piece.m_resources;
                piece.m_resources = new Piece.Requirement[0];
            }
            else if (allowDrops && m_removedResources != null)
            {
                piece.m_resources = m_removedResources;
                m_removedResources = null;
            }
        }
    }
}
