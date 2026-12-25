using System.Collections.Generic;
using System.Linq;
using Splatform;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Every change to a manual claim (ClaimData's keys, and the Tameable name that goes with it) is written by the
    /// creature's owner only, never after taking ownership (see "Never take ownership to write" in CLAUDE.md). No game
    /// shows a claim before the ZDO has it (ClaimHelper), but a request can't be retried by a person: expiry and numbering
    /// are sent by the game itself, and a claim accepted from chat is announced once it shows. So none may be lost.
    ///
    /// The game that makes a change sends it once to the server, also when it owns the creature itself. The server
    /// keeps one queue per creature and hands only the first request to the owner. The owner writes it (or turns it
    /// down) and replies. A request the owner did not apply - it had just left, or ownership was changing hands - is
    /// handed again to the next owner. Only after the server's own copy of the ZDO shows the change does the next
    /// request go out. Nothing is ever resent by the game that made the change, so an older request can't land after
    /// a newer one, and nothing is lost on a handover or a disconnect.
    ///
    /// Rules the server keeps to, so a request can neither get stuck nor be applied out of order:
    /// - At most one hand-out of a request is on its way at a time. A new hand-out only goes out after the reply to the
    ///   last one, or after its target has left (a routed RPC to a game that left is dropped, so no reply will come).
    /// - A request is only handed to an owner that knows it owns the creature: the server has sent it, or received from
    ///   it, the creature's current owner revision (ZDOMan.ZDOPeer.m_zdos). The ZDO data and the routed RPC go over the
    ///   same connection, so the request arrives after the ownership. A "not owner" reply puts the request back to wait.
    /// - The owner always replies, also when applying throws (then "turned down", never "not owner").
    ///
    /// Global RPCs with the creature's ZDOID, not ones on the creature's ZNetView: the owner's copy of an unclaimed
    /// creature has no claim components to register a per-object RPC on.
    /// </summary>
    internal static class ClaimRequestHelper
    {
        // Claiming game -> server.
        private const string RpcRequest = "WBTI_Claim_Request";

        // Server -> owner, and the owner's reply.
        private const string RpcApply = "WBTI_Claim_Apply";
        private const string RpcResult = "WBTI_Claim_Result";

        // How long the server keeps a request for a creature it doesn't know yet. A game that spawned the creature
        // itself sends its ZDO in batches (every 0.05 s, later while its send queue is full), an RPC at once.
        private const float UnknownZdoTimeout = 10f;

        // A request still in the queue after this long is logged once: something keeps it from going out.
        private const float StuckWarningTime = 30f;

        private enum Kind
        {
            // Gives the creature to a viewer. Turned down on an object from a redeem. A "claim:" rename (permanent) can
            // take a claimed creature over; a "!claim" (timed) can't, and isn't applied to a tame (see TurnsDownChatClaim).
            Claim = 0,

            // The numbered name and the managing streamer of a claim. Only for the same viewer, and only when the
            // claim is unstamped (an adoption) or already this streamer's.
            Display = 1,

            // Releases the viewer's claim. Only while the creature is still that viewer's.
            Release = 2,

            // The same viewer's new Twitch ID and display name, with the numbered name that goes with it: a viewer who
            // chats under a new display name, or a claim saved before claims had IDs getting its ID (MIGRATION(1.0.3)).
            // Only while the claim is still the viewer the sender saw (MatchUserId, MatchUserName), and with the same
            // streamer rule as Display.
            Viewer = 3,
        }

        // The owner's reply.
        private enum Outcome
        {
            Applied = 0,
            TurnedDown = 1,
            NotOwner = 2,
        }

        private sealed class Request
        {
            public ZDOID Id;
            public Kind Kind;

            // The viewer: who to claim for, whose claim to number or release, or (Viewer) the new ID and display name.
            public string UserId = "";
            public string UserName = "";

            public string ChannelId = "";
            public bool Permanent;

            // Display and Viewer: the numbered name.
            public string DisplayName;

            // Viewer only: the claim's viewer as the sender saw it.
            public string MatchUserId = "";
            public string MatchUserName = "";

            // Who asked, saved with the Tameable name the owner writes (as vanilla Tameable.SetText).
            public string Author = "";

            // A claim's viewer colors, looked up by the game that made it. Null for the other kinds.
            public ViewerColors Colors;
        }

        private enum State
        {
            // Not with any owner.
            Waiting,

            // Sent to Target, waiting for its reply.
            Sent,

            // Target applied it; waiting until the server's own copy shows it, or has Target's data from that write on.
            AwaitCopy,
        }

        // A request in the server's queue for one creature.
        private sealed class Entry
        {
            public Request Request;

            public State State = State.Waiting;
            public long Target;
            public long Ticket;

            // Target's DataRevision right after it applied the request: any copy of Target's data at this revision or
            // later holds the write, also when a later write (a vanilla rename) changed the values again.
            public uint AppliedRevision;

            // The owner turned it down (the checks in Apply).
            public bool TurnedDown;

            public bool SeenZdo;
            public float UnknownSince = -1f;

            // Since when it is the first of its queue, the one being handled (WarnIfStuck): time spent behind earlier
            // requests for the same creature doesn't count.
            public float FirstSince;
            public bool WarnedStuck;
        }

        // Server only.
        private static readonly Dictionary<ZDOID, List<Entry>> s_queues = new Dictionary<ZDOID, List<Entry>>();
        private static long s_nextTicket;

        // See FlashBangHelper.RegisterRpc - ZRoutedRpc.Register throws on a duplicate name and the
        // instance is recreated per session, so remember which one we already registered on.
        private static ZRoutedRpc s_registeredRpc;

        // Called from GameStart_Postfix (ZRoutedRpc is created in ZNet.Awake, too late for Game.Awake).
        public static void RegisterRpc()
        {
            ZRoutedRpc rpc = ZRoutedRpc.instance;

            if (rpc == null || ReferenceEquals(rpc, s_registeredRpc))
                return;

            rpc.Register<ZDOID, ZPackage>(RpcRequest, RPC_Request);
            rpc.Register<ZDOID, ZPackage>(RpcApply, RPC_Apply);
            rpc.Register<ZDOID, ZPackage>(RpcResult, RPC_Result);
            s_registeredRpc = rpc;

            s_queues.Clear();
        }

        /// <summary>Gives the creature to the viewer, with the colors the claiming game has for that viewer.</summary>
        public static void RequestClaim(ZDO zdo, string userId, string userName, string channelId, bool permanent, ViewerColors colors)
        {
            Send(new Request
            {
                Id = zdo.m_uid, Kind = Kind.Claim, UserId = userId ?? "", UserName = userName, ChannelId = channelId,
                Permanent = permanent, Author = LocalAuthor(), Colors = colors,
            });
        }

        /// <summary>The numbered name of a claim, and the streamer who numbers it (an adoption when it was unstamped).</summary>
        public static void RequestDisplay(ZDO zdo, string userId, string userName, string channelId, string displayName)
        {
            Send(new Request
            {
                Id = zdo.m_uid, Kind = Kind.Display, UserId = userId ?? "", UserName = userName, ChannelId = channelId,
                DisplayName = displayName, Author = LocalAuthor(),
            });
        }

        /// <summary>Releases the viewer's claim; the owner puts the creature's earlier name back.</summary>
        public static void RequestRelease(ZDO zdo, string userId, string userName)
        {
            Send(new Request
            {
                Id = zdo.m_uid, Kind = Kind.Release, UserId = userId ?? "", UserName = userName, Author = LocalAuthor(),
            });
        }

        /// <summary>
        /// The claim's viewer (as this game sees it: <paramref name="matchUserId"/>, <paramref name="matchUserName"/>) gets
        /// their Twitch ID and current display name, with the numbered name for it, from the streamer who numbers it.
        /// </summary>
        public static void RequestViewer(ZDO zdo, string matchUserId, string matchUserName, string userId, string userName, string channelId, string displayName)
        {
            Send(new Request
            {
                Id = zdo.m_uid, Kind = Kind.Viewer, MatchUserId = matchUserId ?? "", MatchUserName = matchUserName ?? "",
                UserId = userId ?? "", UserName = userName, ChannelId = channelId, DisplayName = displayName, Author = LocalAuthor(),
            });
        }

        // Sent once, to the server, which keeps the order (a Display right after this game's own Claim comes after it).
        private static void Send(Request request)
        {
            if (ZRoutedRpc.instance == null)
                return;

            ZPackage pkg = new ZPackage();
            Write(pkg, request);

            // To the server; on the host this runs RPC_Request right here.
            ZRoutedRpc.instance.InvokeRoutedRPC(RpcRequest, request.Id, pkg);
        }

        /// <summary>On the server: moves every queue along (an owner that changed or left). Called every half second (TwitchChatting).</summary>
        public static void Tick()
        {
            if (ZDOMan.instance == null || ZRoutedRpc.instance == null || ZNet.instance == null || !ZNet.instance.IsServer())
                return;

            foreach (ZDOID id in s_queues.Keys.ToList())
            {
                Advance(id);
                WarnIfStuck(id);
            }
        }

        // ---- Server ----

        private static void RPC_Request(long sender, ZDOID id, ZPackage pkg)
        {
            try
            {
                if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null)
                    return;

                Request request = Read(pkg);
                request.Id = id;

                if (!s_queues.TryGetValue(id, out List<Entry> queue))
                {
                    queue = new List<Entry>();
                    s_queues[id] = queue;
                }

                queue.Add(new Entry { Request = request, FirstSince = Time.time });

                if (queue.Count == 1)
                    Advance(id);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ClaimRequestHelper.RPC_Request failed: " + e);
            }
        }

        private static void RPC_Result(long sender, ZDOID id, ZPackage pkg)
        {
            try
            {
                if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null)
                    return;

                long ticket = pkg.ReadLong();
                Outcome outcome = (Outcome)pkg.ReadInt();
                uint appliedRevision = pkg.ReadUInt();

                if (!s_queues.TryGetValue(id, out List<Entry> queue) || queue.Count == 0)
                    return;

                Entry entry = queue[0];

                // A reply to an earlier hand-out of this request, or to one that is already done.
                if (entry.State != State.Sent || entry.Ticket != ticket)
                    return;

                switch (outcome)
                {
                    case Outcome.Applied:
                        entry.State = State.AwaitCopy;
                        entry.AppliedRevision = appliedRevision;
                        break;

                    case Outcome.NotOwner:
                        // That game doesn't own the creature by now, or no longer has it, and wrote nothing. Back to waiting:
                        // Tick hands it out again, at most every half second, to whoever owns it in the server's copy
                        // (KnowsItOwns). Still the same request, first in its queue, so nothing newer can be overtaken.
                        entry.State = State.Waiting;
                        return;

                    default:
                        entry.TurnedDown = true;
                        break;
                }

                Advance(id);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ClaimRequestHelper.RPC_Result failed: " + e);
            }
        }

        // Handles the first request of the creature's queue, and the ones after it as long as each is done at once.
        private static void Advance(ZDOID id)
        {
            while (s_queues.TryGetValue(id, out List<Entry> queue) && queue.Count > 0)
            {
                if (!Step(id, queue[0]))
                    return;

                queue.RemoveAt(0);

                if (queue.Count == 0)
                    s_queues.Remove(id);
                else
                    queue[0].FirstSince = Time.time;
            }
        }

        // Moves one request along. True once it is done: applied and in the server's copy, turned down, or the
        // creature is gone.
        private static bool Step(ZDOID id, Entry entry)
        {
            if (entry.TurnedDown)
                return true;

            ZDO zdo = ZDOMan.instance.GetZDO(id);

            if (zdo == null)
            {
                // Known before and gone now: the creature was destroyed.
                if (entry.SeenZdo)
                    return true;

                if (entry.UnknownSince < 0f)
                    entry.UnknownSince = Time.time;

                return Time.time - entry.UnknownSince >= UnknownZdoTimeout;
            }

            entry.SeenZdo = true;
            long owner = zdo.GetOwner();

            switch (entry.State)
            {
                case State.Sent:
                    // Its reply comes over the same connection; only a target that left never answers.
                    if (IsReachable(entry.Target))
                        return false;

                    entry.State = State.Waiting;
                    break;

                case State.AwaitCopy:
                    if (IsDone(entry.Request, zdo))
                        return true;

                    if (owner == entry.Target && IsReachable(entry.Target))
                    {
                        // The server's copy keeps the higher DataRevision (ZDOMan.RPC_ZDOData): at the applied one or
                        // later it holds the owner's write, even if the values changed again since. Otherwise the owner's
                        // data is still on its way.
                        return zdo.DataRevision >= entry.AppliedRevision;
                    }

                    // It left or handed the creature over before its data arrived: the next owner applies it again
                    // (the same values, so twice does no harm).
                    entry.State = State.Waiting;
                    break;
            }

            // Nobody to give it to yet: the server gives the creature an owner (ZDOMan.ReleaseNearbyZDOS).
            if (owner == 0L)
                return false;

            if (owner == ZDOMan.GetSessionID())
            {
                if (!ApplySafely(entry.Request, zdo))
                    return true;

                entry.Target = owner;
                entry.State = State.AwaitCopy;
                entry.AppliedRevision = zdo.DataRevision;
                return IsDone(entry.Request, zdo);
            }

            if (!IsReachable(owner) || !KnowsItOwns(owner, zdo))
                return false;

            entry.Target = owner;
            entry.Ticket = ++s_nextTicket;
            entry.State = State.Sent;

            ZPackage pkg = new ZPackage();
            pkg.Write(entry.Ticket);
            Write(pkg, entry.Request);
            ZRoutedRpc.instance.InvokeRoutedRPC(owner, RpcApply, id, pkg);
            return false;
        }

        // Whether the owner has the creature's current owner revision: the server sent it the ZDO with it (ZDOMan.SendZDOs)
        // or got it from that game (ZDOMan.RPC_ZDOData), the two places that update ZDOPeer.m_zdos. A request sent after
        // that arrives after it, over the same connection. Equality, not "at least": OwnerRevision is a ushort and wraps.
        private static bool KnowsItOwns(long owner, ZDO zdo)
        {
            ZDOMan.ZDOPeer peer = ZDOMan.instance.GetPeer(owner);
            return peer != null && peer.m_zdos.TryGetValue(zdo.m_uid, out ZDOMan.ZDOPeer.PeerZDOInfo info) && info.m_ownerRevision == zdo.OwnerRevision;
        }

        // This game, or a connected game that a routed RPC is delivered to (ZRoutedRpc.RouteRPC).
        private static bool IsReachable(long uid)
        {
            if (uid == ZDOMan.GetSessionID())
                return true;

            ZNetPeer peer = ZNet.instance != null ? ZNet.instance.GetPeer(uid) : null;
            return peer != null && peer.IsReady();
        }

        private static void WarnIfStuck(ZDOID id)
        {
            if (!s_queues.TryGetValue(id, out List<Entry> queue) || queue.Count == 0)
                return;

            Entry entry = queue[0];

            if (entry.WarnedStuck || Time.time - entry.FirstSince < StuckWarningTime)
                return;

            entry.WarnedStuck = true;

            ZDO zdo = ZDOMan.instance.GetZDO(id);
            string owner = zdo != null ? zdo.GetOwner().ToString() : "unknown ZDO";

            Jotunn.Logger.LogWarning($"[WBTI] Claim request {entry.Request.Kind} for '{entry.Request.UserName}' ({entry.Request.UserId}) on creature {id} has waited {Time.time - entry.FirstSince:0} s first in its queue (state {entry.State}, target {entry.Target}, owner {owner}, {queue.Count} in its queue).");
        }

        // ---- Owner ----

        private static void RPC_Apply(long sender, ZDOID id, ZPackage pkg)
        {
            long ticket;
            Request request;

            try
            {
                ticket = pkg.ReadLong();
                request = Read(pkg);
                request.Id = id;
            }
            catch (System.Exception e)
            {
                // Without the ticket no reply can be matched; the server logs the request as stuck (WarnIfStuck).
                Jotunn.Logger.LogError("[WBTI] ClaimRequestHelper.RPC_Apply could not read the request: " + e);
                return;
            }

            ZDO zdo = ZDOMan.instance?.GetZDO(id);
            Outcome outcome;

            if (zdo == null || !zdo.IsOwner())
                outcome = Outcome.NotOwner;
            else
                outcome = ApplySafely(request, zdo) ? Outcome.Applied : Outcome.TurnedDown;

            try
            {
                ZPackage reply = new ZPackage();
                reply.Write(ticket);
                reply.Write((int)outcome);
                reply.Write(zdo != null ? zdo.DataRevision : 0u);
                ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcResult, id, reply);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ClaimRequestHelper.RPC_Apply could not reply: " + e);
            }
        }

        // An exception counts as turned down, so the queue moves on. Never as "not owner": that would hand it out again.
        private static bool ApplySafely(Request request, ZDO zdo)
        {
            try
            {
                return Apply(request, zdo);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] ClaimRequestHelper.Apply failed for {request.Kind} on {request.Id}, turned down: {e}");
                return false;
            }
        }

        // ---- Shared ----

        // Whether this copy of the ZDO shows the change, or shows that the owner turns it down (the checks in Apply,
        // on the same data).
        private static bool IsDone(Request request, ZDO zdo)
        {
            ClaimData claim = ClaimData.Read(zdo);

            switch (request.Kind)
            {
                case Kind.Claim:
                    if (ClaimHelper.IsRedeemCreature(zdo) || TurnsDownChatClaim(request, claim, ClaimHelper.CanSaveName(zdo, out _, out _)))
                        return true;

                    return claim.userId == request.UserId && claim.userName == request.UserName && claim.channelId == request.ChannelId
                        && claim.permanent == request.Permanent
                        && (request.Colors == null || ViewerColors.Same(claim.colors, request.Colors))
                        && IsNameDone(zdo, ClaimHelper.ClaimedTamedName(claim));

                case Kind.Display:
                    if (!IsRequestViewer(claim, request) || !MayNumber(claim, request))
                        return true;

                    return claim.channelId == request.ChannelId && claim.displayName == request.DisplayName
                        && IsNameDone(zdo, ClaimHelper.ClaimedTamedName(claim));

                case Kind.Viewer:
                    if (claim.userId == request.UserId && claim.userName == request.UserName && claim.channelId == request.ChannelId
                        && claim.displayName == request.DisplayName && IsNameDone(zdo, ClaimHelper.ClaimedTamedName(claim)))
                        return true;

                    return TurnsDownViewer(claim, request);

                default:
                    return !IsRequestViewer(claim, request);
            }
        }

        // The owner only saves a name where the game would (ClaimHelper.CanSaveName), so that is not waited for otherwise.
        private static bool IsNameDone(ZDO zdo, string expected)
        {
            return !ClaimHelper.CanSaveName(zdo, out _, out _) || zdo.GetString(ZDOVars.s_tamedName, "") == expected;
        }

        // Owner only. False when the request is turned down. The saved name is worked out here, from the claim, in the
        // same step, so it never ends up with an older claim's.
        private static bool Apply(Request request, ZDO zdo)
        {
            ClaimData claim = ClaimData.Read(zdo);
            bool canSaveName = ClaimHelper.CanSaveName(zdo, out bool isCreature, out string pieceName);

            switch (request.Kind)
            {
                case Kind.Claim:
                    // A creature from a redeem stays its redeemer's.
                    if (ClaimHelper.IsRedeemCreature(zdo) || TurnsDownChatClaim(request, claim, canSaveName))
                        return false;

                    // The name it had before it was claimed, put back on release. A takeover keeps the first one.
                    if (!claim.IsClaimed)
                        ClaimData.WritePreviousTamedName(zdo, zdo.GetString(ZDOVars.s_tamedName, ""));

                    // A new claimant starts without a shown name; the same viewer keeps its numbered name (the streamer
                    // that numbers it sends a new one for a changed name, TwitchCreatureClaim.UpdateClaim) and gets the
                    // request's ID and display name: a claim saved before claims had IDs gets its ID this way too.
                    if (!IsRequestViewer(claim, request))
                        claim = new ClaimData { colors = new ViewerColors() };

                    claim.userId = request.UserId;
                    claim.userName = request.UserName;
                    claim.channelId = request.ChannelId;
                    claim.permanent = request.Permanent;

                    // Every claim takes the claiming game's colors, also from the same viewer again.
                    if (request.Colors != null)
                        claim.colors = request.Colors;

                    claim.Write(zdo);
                    TwitchBasePersistentData.SetFlag(zdo, PersistentComponentFlags.Creature, true);

                    if (canSaveName)
                        SaveName(zdo, ClaimHelper.ClaimedTamedName(claim), request.Author);

                    break;

                case Kind.Display:
                    if (!IsRequestViewer(claim, request) || !MayNumber(claim, request))
                        return false;

                    claim.channelId = request.ChannelId;
                    claim.displayName = request.DisplayName ?? claim.displayName;
                    claim.Write(zdo);

                    if (canSaveName)
                        SaveName(zdo, ClaimHelper.ClaimedTamedName(claim), request.Author);

                    break;

                case Kind.Viewer:
                    if (TurnsDownViewer(claim, request))
                        return false;

                    claim.userId = request.UserId;
                    claim.userName = request.UserName;
                    claim.channelId = request.ChannelId;
                    claim.displayName = request.DisplayName ?? claim.displayName;
                    claim.Write(zdo);

                    if (canSaveName)
                        SaveName(zdo, ClaimHelper.ClaimedTamedName(claim), request.Author);

                    break;

                default:
                    if (!IsRequestViewer(claim, request))
                        return false;

                    string previousTamedName = ClaimData.ReadPreviousTamedName(zdo);

                    ClaimData.Clear(zdo);
                    TwitchBasePersistentData.SetFlag(zdo, PersistentComponentFlags.Creature, false);

                    if (canSaveName)
                        SaveName(zdo, ClaimHelper.ReleasedTamedName(previousTamedName, isCreature, pieceName), request.Author);

                    break;
            }

            return true;
        }

        // Whether the claim is the request's viewer (ViewerIdentity: by ID, by name only where one has none).
        private static bool IsRequestViewer(ClaimData claim, Request request)
        {
            return claim.IsClaimed && ViewerIdentity.Same(claim.userId, claim.userName, request.UserId, request.UserName);
        }

        // Display and Viewer: only for a claim nobody numbers yet (an adoption) or already numbered by this streamer.
        private static bool MayNumber(ClaimData claim, Request request)
        {
            return claim.channelId == "" || claim.channelId == request.ChannelId;
        }

        // Viewer: turned down when the claim isn't the viewer the sender saw any more, or when another streamer numbers it.
        private static bool TurnsDownViewer(ClaimData claim, Request request)
        {
            return !claim.IsClaimed
                || !ViewerIdentity.Same(claim.userId, claim.userName, request.MatchUserId, request.MatchUserName)
                || !MayNumber(claim, request);
        }

        // See ClaimHelper.TurnsDownChatClaim. tamed is the ZDO's (ClaimHelper.CanSaveName), so also one tamed a moment ago counts.
        private static bool TurnsDownChatClaim(Request request, ClaimData claim, bool tamed)
        {
            return ClaimHelper.TurnsDownChatClaim(request.Permanent, request.UserId, request.UserName, claim, tamed);
        }

        // The same as Tameable.RPC_SetName.
        private static void SaveName(ZDO zdo, string tamedName, string author)
        {
            zdo.Set(ZDOVars.s_tamedName, tamedName);
            zdo.Set(ZDOVars.s_tamedNameAuthor, author);
        }

        private static void Write(ZPackage pkg, Request request)
        {
            pkg.Write((int)request.Kind);
            pkg.Write(request.UserId ?? "");
            pkg.Write(request.UserName ?? "");
            pkg.Write(request.MatchUserId ?? "");
            pkg.Write(request.MatchUserName ?? "");
            pkg.Write(request.ChannelId ?? "");
            pkg.Write(request.Permanent);
            pkg.Write(request.DisplayName != null);
            pkg.Write(request.DisplayName ?? "");
            pkg.Write(request.Author ?? "");
            pkg.Write(request.Colors != null);
            pkg.Write(request.Colors?.color ?? "");
            pkg.Write(request.Colors?.emissionColor ?? "");
        }

        private static Request Read(ZPackage pkg)
        {
            Request request = new Request
            {
                Kind = (Kind)pkg.ReadInt(),
                UserId = pkg.ReadString(),
                UserName = pkg.ReadString(),
                MatchUserId = pkg.ReadString(),
                MatchUserName = pkg.ReadString(),
                ChannelId = pkg.ReadString(),
                Permanent = pkg.ReadBool(),
            };

            bool hasDisplayName = pkg.ReadBool();
            string displayName = pkg.ReadString();

            request.DisplayName = hasDisplayName ? displayName : null;
            request.Author = pkg.ReadString();

            bool hasColors = pkg.ReadBool();
            string color = pkg.ReadString();
            string emissionColor = pkg.ReadString();

            request.Colors = hasColors ? new ViewerColors { color = color, emissionColor = emissionColor } : null;
            return request;
        }

        /// <summary>As vanilla Tameable.SetText: who typed the name.</summary>
        public static string LocalAuthor()
        {
            return PlatformManager.DistributionPlatform.LocalUser.IsSignedIn
                ? PlatformManager.DistributionPlatform.LocalUser.PlatformUserID.ToString()
                : "host";
        }
    }
}
