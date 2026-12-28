using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Server only: gives every redeem object whose time is up to a player who has it loaded, at any distance. The game
    /// itself only does so within about 96 m (ZNetScene.PointInsideActiveArea) while objects load much further out, and
    /// only the owner removes an expired object (TwitchPersistentDestruction.Tick), so without this it would stay loaded
    /// until a player comes close.
    /// </summary>
    internal static class ExpiredObjectHelper
    {
        // Reused every round.
        private static readonly List<ZDO> s_near = new List<ZDO>();
        private static readonly List<ZDO> s_distant = new List<ZDO>();
        private static readonly HashSet<ZDOID> s_handedOut = new HashSet<ZDOID>();

        /// <summary>
        /// Right after the game's own round (ZDOMan.ReleaseZDOS, every 2 s), which takes these objects back from their
        /// owner each time. The players are walked in a fixed order, so an object goes back to the same player every
        /// round: two games never both break it, which would drop everything twice.
        /// </summary>
        public static void HandOut(ZDOMan zdoMan)
        {
            s_handedOut.Clear();

            // A dedicated server has no player of its own.
            if (!ZNet.instance.IsDedicated())
                HandOutTo(zdoMan, ZDOMan.GetSessionID(), ZNet.instance.GetReferencePosition(), ZNet.instance.GetSyncedSimulationDistance());

            foreach (ZNetPeer peer in ZNet.instance.GetPeers())
            {
                if (peer.IsReady())
                    HandOutTo(zdoMan, peer.m_uid, peer.GetRefPos(), peer.m_simulationDistance);
            }
        }

        private static void HandOutTo(ZDOMan zdoMan, long uid, Vector3 position, SimulationDistance simulationDistance)
        {
            s_near.Clear();
            s_distant.Clear();
            zdoMan.FindSectorObjects(ZoneSystem.GetZone(position), simulationDistance, s_near, s_distant);

            HandOutTo(zdoMan, uid, s_near);
            HandOutTo(zdoMan, uid, s_distant);
        }

        private static void HandOutTo(ZDOMan zdoMan, long uid, List<ZDO> loaded)
        {
            foreach (ZDO zdo in loaded)
            {
                if (!TwitchPersistentDestruction.IsExpired(zdo))
                    continue;

                // Its owner is close enough for the game's own rule and removes it itself. An owner that isn't can be a
                // player who died and respawned far away: the game doesn't take the object back from them then.
                if (zdo.HasOwner() && zdoMan.IsInPeerActiveArea(zdo.GetPosition(), zdo.GetOwner()))
                    continue;

                if (s_handedOut.Add(zdo.m_uid))
                    zdo.SetOwner(uid);
            }
        }
    }
}
