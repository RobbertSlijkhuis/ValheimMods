using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// On every crop: lets its owner remove it when a player asks for that with the cultivator
    /// (<see cref="CropRemovalHelper"/>). Only the owner drops the resources and destroys the crop, so two players who
    /// remove it at the same time, or one who removes it while it grows up, can't get them twice. Same as vanilla
    /// WearNTear.Remove, which a crop doesn't have.
    /// </summary>
    internal class TwitchCropRemoval : MonoBehaviour
    {
        private const string RemoveRpc = "WBTI_Crop_Remove";

        private ZNetView m_netView;

        private void Awake()
        {
            m_netView = GetComponent<ZNetView>();

            // Every game registers it: any game can be (or become) the owner.
            if (m_netView != null && m_netView.IsValid())
                m_netView.Register(RemoveRpc, RPC_Remove);
        }

        /// <summary>False once the crop is removed on this game.</summary>
        public bool CanRequest => m_netView != null && m_netView.IsValid();

        /// <summary>
        /// Asks the owner to remove the crop. Sent once: when it gets lost the crop is still there on every game, and the
        /// player can try again.
        /// </summary>
        public void Request()
        {
            if (CanRequest)
                m_netView.InvokeRPC(RemoveRpc);
        }

        private void RPC_Remove(long sender)
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                    return;

                GetComponent<Piece>().DropResources();
                ZNetViewHelper.Destroy(gameObject);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchCropRemoval.RPC_Remove failed: " + e);
            }
        }
    }
}
