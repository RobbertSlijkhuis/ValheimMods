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
    /// creature's owner only, never after taking ownership (see "Never take ownership to write" in CLAUDE.md).
    ///
    /// The game that makes a change sends it once to the server, also when it owns the creature itself. The server
    /// keeps one queue per creature and hands only the first request to the owner. The owner writes it (or turns it
    /// down) and replies. A request the owner did not apply - it had just left, or ownership was changing hands - is
    /// handed again to the next owner. Only after the server's own copy of the ZDO shows the change does the next
    /// request go out. Nothing is ever resent by the game that made the change, so an older request can't land after
    /// a newer one, and nothing is lost on a handover or a disconnect.
    ///
    /// Global RPCs with the creature's ZDOID, not ones on the creature's ZNetView: the owner's copy of an unclaimed
    /// creature has no TwitchCreaturePersistentData to register a per-object RPC on.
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

        private enum Kind
        {
            // Gives the creature to a viewer (a takeover too). Always accepted.
            Claim = 0,

            // The numbered name and the managing streamer of a claim. Only for the same viewer, and only when the
            // claim is unstamped (an adoption) or already this streamer's.
            Display = 1,

            // Releases the viewer's claim. Only while the creature is still that viewer's.
            Release = 2,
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
            public string UserName = "";
            public string ChannelId = "";
            public bool Permanent;

            // Null: leave the shown name as it is.
            public string DisplayName;

            // Null: leave the Tameable's saved name as it is.
            public string TamedName;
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

            // The owner turned it down (the Display/Release checks in Apply).
            public bool TurnedDown;

            // The owner that replied "not owner", and the owner revision the server saw then: the request goes out
            // again only once the server's view of the owner has changed.
            public long RefusedBy;
            public ushort RefusedRevision;

            public bool SeenZdo;
            public float UnknownSince = -1f;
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

        /// <summary>
        /// Gives the creature to <paramref name="userName"/>, with the colors the claiming game has for that viewer.
        /// <paramref name="tamedName"/> null leaves the saved name.
        /// </summary>
        public static void RequestClaim(ZDO zdo, string userName, string channelId, bool permanent, string tamedName, ViewerColors colors)
        {
            Send(new Request
            {
                Id = zdo.m_uid, Kind = Kind.Claim, UserName = userName, ChannelId = channelId, Permanent = permanent,
                TamedName = tamedName, Author = LocalAuthor(), Colors = colors,
            });
        }

        /// <summary>The numbered name of a claim, and the streamer who numbers it (an adoption when it was unstamped).</summary>
        public static void RequestDisplay(ZDO zdo, string userName, string channelId, string displayName, string tamedName)
        {
            Send(new Request
            {
                Id = zdo.m_uid, Kind = Kind.Display, UserName = userName, ChannelId = channelId, DisplayName = displayName,
                TamedName = tamedName, Author = LocalAuthor(),
            });
        }

        /// <summary>Releases the viewer's claim and puts <paramref name="tamedName"/> back (null leaves the saved name).</summary>
        public static void RequestRelease(ZDO zdo, string userName, string tamedName)
        {
            Send(new Request
            {
                Id = zdo.m_uid, Kind = Kind.Release, UserName = userName, TamedName = tamedName, Author = LocalAuthor(),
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
                Advance(id);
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

                queue.Add(new Entry { Request = request });

                if (queue.Count == 1)
                    Advance(id);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("ClaimRequestHelper.RPC_Request failed: " + e);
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
                        ZDO zdo = ZDOMan.instance.GetZDO(id);
                        entry.State = State.Waiting;
                        entry.RefusedBy = entry.Target;
                        entry.RefusedRevision = zdo != null ? zdo.OwnerRevision : (ushort)0;
                        break;

                    default:
                        entry.TurnedDown = true;
                        break;
                }

                Advance(id);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("ClaimRequestHelper.RPC_Result failed: " + e);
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

            // Nobody to give it to yet. The server gives the creature an owner (ZDOMan.ReleaseNearbyZDOS), and an
            // owner that said "not owner" is only asked again once the server's view of the owner has changed.
            if (owner == 0L || (owner == entry.RefusedBy && zdo.OwnerRevision == entry.RefusedRevision))
                return false;

            if (owner == ZDOMan.GetSessionID())
            {
                if (!Apply(entry.Request, zdo))
                    return true;

                entry.Target = owner;
                entry.State = State.AwaitCopy;
                entry.AppliedRevision = zdo.DataRevision;
                return IsDone(entry.Request, zdo);
            }

            if (!IsReachable(owner))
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

        // This game, or a connected game that a routed RPC is delivered to (ZRoutedRpc.RouteRPC).
        private static bool IsReachable(long uid)
        {
            if (uid == ZDOMan.GetSessionID())
                return true;

            ZNetPeer peer = ZNet.instance != null ? ZNet.instance.GetPeer(uid) : null;
            return peer != null && peer.IsReady();
        }

        // ---- Owner ----

        private static void RPC_Apply(long sender, ZDOID id, ZPackage pkg)
        {
            try
            {
                long ticket = pkg.ReadLong();
                Request request = Read(pkg);
                request.Id = id;

                ZDO zdo = ZDOMan.instance?.GetZDO(id);
                Outcome outcome;

                if (zdo == null || !zdo.IsOwner())
                    outcome = Outcome.NotOwner;
                else
                    outcome = Apply(request, zdo) ? Outcome.Applied : Outcome.TurnedDown;

                ZPackage reply = new ZPackage();
                reply.Write(ticket);
                reply.Write((int)outcome);
                reply.Write(zdo != null ? zdo.DataRevision : 0u);
                ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcResult, id, reply);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("ClaimRequestHelper.RPC_Apply failed: " + e);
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
                    return claim.userName == request.UserName && claim.channelId == request.ChannelId && claim.permanent == request.Permanent
                        && (request.DisplayName == null || claim.displayName == request.DisplayName)
                        && (request.Colors == null || ViewerColors.Same(claim.colors, request.Colors)) && IsNameDone(request, zdo);

                case Kind.Display:
                    if (claim.userName != request.UserName || (claim.channelId != "" && claim.channelId != request.ChannelId))
                        return true;

                    return claim.channelId == request.ChannelId && claim.displayName == request.DisplayName && IsNameDone(request, zdo);

                default:
                    return claim.userName != request.UserName;
            }
        }

        // The owner only writes the name of a tamed creature (Tameable.RPC_SetName), so that is not waited for otherwise.
        private static bool IsNameDone(Request request, ZDO zdo)
        {
            if (request.TamedName == null || zdo.GetString(ZDOVars.s_tamedName, "") == request.TamedName)
                return true;

            Tameable tameable = FindTameable(request.Id);
            return tameable == null || !tameable.IsTamed();
        }

        // Owner only. False when the request is turned down.
        private static bool Apply(Request request, ZDO zdo)
        {
            ClaimData claim = ClaimData.Read(zdo);

            switch (request.Kind)
            {
                case Kind.Claim:
                    // A new claimant starts without a shown name; the same claimant keeps its name unless one is given.
                    if (claim.userName != request.UserName)
                        claim = new ClaimData { userName = request.UserName, colors = new ViewerColors() };

                    claim.channelId = request.ChannelId;
                    claim.permanent = request.Permanent;

                    if (request.DisplayName != null)
                        claim.displayName = request.DisplayName;

                    // Every claim takes the claiming game's colors, also from the same viewer again.
                    if (request.Colors != null)
                        claim.colors = request.Colors;

                    claim.Write(zdo);
                    TwitchBasePersistentData.SetFlag(zdo, PersistentComponentFlags.Creature, true);
                    break;

                case Kind.Display:
                    if (claim.userName != request.UserName || (claim.channelId != "" && claim.channelId != request.ChannelId))
                        return false;

                    claim.channelId = request.ChannelId;
                    claim.displayName = request.DisplayName ?? claim.displayName;
                    claim.Write(zdo);
                    break;

                default:
                    if (claim.userName != request.UserName)
                        return false;

                    ClaimData.Clear(zdo);
                    TwitchBasePersistentData.SetFlag(zdo, PersistentComponentFlags.Creature, false);
                    break;
            }

            // In the same step as the claim, so the name never ends up with an older claim's.
            if (request.TamedName != null)
            {
                // The same as Tameable.RPC_SetName, which only names a tamed creature.
                Tameable tameable = FindTameable(request.Id);

                if (tameable != null && tameable.IsTamed())
                {
                    zdo.Set(ZDOVars.s_tamedName, request.TamedName);
                    zdo.Set(ZDOVars.s_tamedNameAuthor, request.Author);
                }
            }

            return true;
        }

        private static void Write(ZPackage pkg, Request request)
        {
            pkg.Write((int)request.Kind);
            pkg.Write(request.UserName ?? "");
            pkg.Write(request.ChannelId ?? "");
            pkg.Write(request.Permanent);
            pkg.Write(request.DisplayName != null);
            pkg.Write(request.DisplayName ?? "");
            pkg.Write(request.TamedName != null);
            pkg.Write(request.TamedName ?? "");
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
                UserName = pkg.ReadString(),
                ChannelId = pkg.ReadString(),
                Permanent = pkg.ReadBool(),
            };

            bool hasDisplayName = pkg.ReadBool();
            string displayName = pkg.ReadString();
            bool hasTamedName = pkg.ReadBool();
            string tamedName = pkg.ReadString();

            request.DisplayName = hasDisplayName ? displayName : null;
            request.TamedName = hasTamedName ? tamedName : null;
            request.Author = pkg.ReadString();

            bool hasColors = pkg.ReadBool();
            string color = pkg.ReadString();
            string emissionColor = pkg.ReadString();

            request.Colors = hasColors ? new ViewerColors { color = color, emissionColor = emissionColor } : null;
            return request;
        }

        private static Tameable FindTameable(ZDOID id)
        {
            GameObject instance = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(id) : null;
            return instance != null ? instance.GetComponent<Tameable>() : null;
        }

        // As vanilla Tameable.SetText: who typed the name.
        private static string LocalAuthor()
        {
            return PlatformManager.DistributionPlatform.LocalUser.IsSignedIn
                ? PlatformManager.DistributionPlatform.LocalUser.PlatformUserID.ToString()
                : "host";
        }
    }
}
