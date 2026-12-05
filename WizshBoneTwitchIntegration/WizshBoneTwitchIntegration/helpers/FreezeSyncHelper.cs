using UnityEngine;
using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// The network side of a time stop freeze (TwitchFreezeData, TwitchPhysicsFreezeData).
    ///
    /// No ownership changes hands: some things only happen on the owner's game (the AI, Aoe hits, moving a synced
    /// object), and the owner freezes what it owns itself. The zone prefab (TimeStopZone_WBTI) is a distant object, so
    /// every game that owns something inside a zone has that zone loaded.
    ///
    /// Zone question: a creature restored frozen on load, whose zone this game doesn't have, can't tell "the zone is gone"
    /// from "the zone hasn't arrived yet". The server holds every ZDO, so the creature's owner asks it.
    /// </summary>
    internal static class FreezeSyncHelper
    {
        private const string ZoneQueryRpc = "WBTI_Freeze_ZoneQuery";
        private const string ZoneAnswerRpc = "WBTI_Freeze_ZoneAnswer";

        // See FlashBangHelper.RegisterRpc - ZRoutedRpc.Register throws on a duplicate name and the
        // instance is recreated per session, so remember which one we already registered on.
        private static ZRoutedRpc s_registeredRpc;

        // Called from GameStart_Postfix (ZRoutedRpc is created in ZNet.Awake, too late for Game.Awake).
        public static void RegisterRpc()
        {
            ZRoutedRpc rpc = ZRoutedRpc.instance;

            if (rpc == null || ReferenceEquals(rpc, s_registeredRpc))
                return;

            rpc.Register<ZDOID, ZDOID>(ZoneQueryRpc, RPC_ZoneQuery);
            rpc.Register<ZDOID, ZDOID, bool>(ZoneAnswerRpc, RPC_ZoneAnswer);
            s_registeredRpc = rpc;
        }

        /// <summary>The creature's owner asks the server whether the zone still exists and still covers the creature.</summary>
        public static void AskZone(ZDOID creature, ZDOID zone)
        {
            ZRoutedRpc.instance?.InvokeRoutedRPC(ZoneQueryRpc, creature, zone);
        }

        // On the server, which holds every ZDO: their current positions, and the zone's radius.
        private static void RPC_ZoneQuery(long sender, ZDOID creature, ZDOID zone)
        {
            try
            {
                if (ZDOMan.instance == null || ZRoutedRpc.instance == null)
                    return;

                ZDO zoneZdo = ZDOMan.instance.GetZDO(zone);
                ZDO creatureZdo = ZDOMan.instance.GetZDO(creature);

                bool covers = zoneZdo != null && creatureZdo != null && TwitchTimeStopZone.Covers(zoneZdo, creatureZdo.GetPosition());

                ZRoutedRpc.instance.InvokeRoutedRPC(sender, ZoneAnswerRpc, creature, zone, covers);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("FreezeSyncHelper.RPC_ZoneQuery failed: " + e);
            }
        }

        private static void RPC_ZoneAnswer(long sender, ZDOID creature, ZDOID zone, bool covers)
        {
            try
            {
                GameObject instance = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(creature) : null;

                if (instance != null)
                    instance.GetComponent<TwitchFreezeData>()?.OnZoneAnswer(zone, covers);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("FreezeSyncHelper.RPC_ZoneAnswer failed: " + e);
            }
        }

        /// <summary>
        /// From the BaseAI.UpdateAI prefix, so only on the owner, and only while the AI runs (a frozen creature's AI is
        /// switched off): the creature isn't frozen here, so a freeze record still in its ZDO is left over from a removal
        /// that was missed (no owner at the time). It is removed before the AI acts.
        /// </summary>
        public static void ClearStaleRecord(BaseAI ai)
        {
            ZNetView netView = ai.GetComponent<ZNetView>();

            if (netView == null || !netView.IsValid() || !netView.IsOwner())
                return;

            ZDO zdo = netView.GetZDO();

            if (!TwitchFreezeData.HasRecord(zdo) || ai.GetComponent<TwitchFreezeData>() != null)
                return;

            TwitchFreezeData.ClearRecord(zdo);
        }
    }
}
