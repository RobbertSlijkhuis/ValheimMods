using Jotunn.Entities;
using Jotunn.Managers;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using WizshBoneTwitchIntegration.Gui;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Profile sync as an offer (SYNC_ISSUES.md decisions 1, 2, 13 and 14). A sync is sent to every other player online;
    /// each one is asked (a center message, the offer dialog when the window opens) and accepts or declines. Nothing is
    /// written to a player's disk without them accepting.
    ///
    /// All messages go through the server, the one source of truth for who an offer went to and who still has to answer
    /// (a client is only connected to the server, see Jotunn's CustomRPC.SendPackage):
    /// 1. Sender -> server (<see cref="RpcOffer"/>): syncId, profile name, profile.yaml. The syncId is made by the sender,
    ///    so its status entry exists at once.
    /// 2. Server: checks it, adds the sender's uid and name (from its own peer list, never from the package), sends it to
    ///    every other player (<see cref="RpcDeliver"/>, its own game too on a host, not on a dedicated server), keeps who
    ///    still has to answer, and tells the sender who it went to (<see cref="RpcReceivers"/>).
    /// 3. Receiver: keeps the newest offer per profile name (at most <see cref="MaxOffers"/>), answers
    ///    <see cref="SyncAnswer.Replaced"/> for the one a newer one pushed out.
    /// 4. Receiver -> server (<see cref="RpcAnswer"/>): the answer. The server only takes it from a player still waiting to
    ///    answer that sync, adds their name and passes it to the sender (<see cref="RpcStatus"/>).
    /// 5. The server checks its open syncs every <see cref="LeftCheckSeconds"/> s: a receiver no longer connected gets
    ///    <see cref="SyncAnswer.Left"/>; a sync whose sender left is dropped.
    ///
    /// No message is ever resent: a lost answer can only happen when a game leaves, which step 5 reports as Left.
    /// Everything here is for this session only (<see cref="ResetSession"/>).
    /// </summary>
    internal static class ProfileSyncHelper
    {
        private const string RpcOffer = "WBTI_SyncOffer";
        private const string RpcDeliver = "WBTI_SyncDeliver";
        private const string RpcReceivers = "WBTI_SyncReceivers";
        private const string RpcAnswer = "WBTI_SyncAnswer";
        private const string RpcStatus = "WBTI_SyncStatus";

        private static CustomRPC s_rpcOffer;
        private static CustomRPC s_rpcDeliver;
        private static CustomRPC s_rpcReceivers;
        private static CustomRPC s_rpcAnswer;
        private static CustomRPC s_rpcStatus;

        // A real profile.yaml is a few KB to a few hundred KB; anything near this is not one.
        private const int MaxYamlLength = 2_000_000;

        /// <summary>How many offers a player keeps waiting at once (one per profile name).</summary>
        public const int MaxOffers = 5;

        private const float LeftCheckSeconds = 2f;

        public enum SyncAnswer { Waiting, Accepted, Declined, Failed, Replaced, Left }

        /// <summary>A sync this player received and hasn't answered yet (or has, see <see cref="Answer"/>).</summary>
        internal class SyncOffer
        {
            public string SyncId;
            public string SenderName;
            public string ProfileName;

            /// <summary>
            /// The offered profile, read once when the offer arrived; the dialog and the accept both use it. The accept
            /// changes it (it fills in this player's own settings): fine, because an answered offer is always removed.
            /// </summary>
            public ModData Data;

            public DateTime ReceivedAt;
            public SyncAnswer Answer = SyncAnswer.Waiting;
        }

        /// <summary>A sync this player sent, with each receiver's answer as the server reports it.</summary>
        internal class SentSync
        {
            public string SyncId;
            public string ProfileName;
            public DateTime SentAt;

            /// <summary>False until the server said who it went to.</summary>
            public bool ReceiversKnown;

            /// <summary>Set when the server didn't send it on (e.g. an invalid profile).</summary>
            public string Error;

            public readonly List<SentSyncReceiver> Receivers = new List<SentSyncReceiver>();

            public bool IsDone => ReceiversKnown && Receivers.All(r => r.Answer != SyncAnswer.Waiting);
        }

        internal class SentSyncReceiver
        {
            public long Uid;
            public string Name;
            public SyncAnswer Answer = SyncAnswer.Waiting;
        }

        // On the server: a sync it passed on, and who still has to answer.
        private class OpenSync
        {
            public long SenderUid;
            public readonly Dictionary<long, string> Pending = new Dictionary<long, string>();
        }

        // This player's offers, oldest first.
        private static readonly List<SyncOffer> s_offers = new List<SyncOffer>();
        private static readonly Dictionary<string, SentSync> s_sent = new Dictionary<string, SentSync>();
        private static readonly Dictionary<string, OpenSync> s_open = new Dictionary<string, OpenSync>();
        private static Coroutine s_leftCheck;

        /// <summary>
        /// Raised (on the main thread) after an accepted sync has been written to disk and, if it is the active one,
        /// reloaded - argument is the profile name. The GUI uses it to refresh whatever it is showing (an editor open on
        /// replaced active-profile data is closed by <see cref="ProfileManager.ActiveProfileDataReplaced"/>).
        /// </summary>
        public static event Action<string> ProfileReceived;

        /// <summary>Raised when an offer was added, answered or dropped.</summary>
        public static event Action OffersChanged;

        /// <summary>Raised when a sent sync got its receivers or an answer.</summary>
        public static event Action<SentSync> SentSyncChanged;

        /// <summary>The offers waiting for an answer, oldest first.</summary>
        public static IReadOnlyList<SyncOffer> Offers => s_offers;

        public static SyncOffer NextOffer => s_offers.Count > 0 ? s_offers[0] : null;

        /// <summary>
        /// Must be called during plugin Awake() so Jotunn registers the RPCs in time. Each message has its own RPC, with
        /// one handler for both sides: a host handles a message to itself as the server (Jotunn's CustomRPC calls
        /// serverReceive for it), and each handler checks whether it is on the right side.
        /// </summary>
        public static void Init()
        {
            s_rpcOffer = NetworkManager.Instance.AddRPC(RpcOffer, RPC_Offer, RPC_Offer);
            s_rpcDeliver = NetworkManager.Instance.AddRPC(RpcDeliver, RPC_Deliver, RPC_Deliver);
            s_rpcReceivers = NetworkManager.Instance.AddRPC(RpcReceivers, RPC_Receivers, RPC_Receivers);
            s_rpcAnswer = NetworkManager.Instance.AddRPC(RpcAnswer, RPC_Answer, RPC_Answer);
            s_rpcStatus = NetworkManager.Instance.AddRPC(RpcStatus, RPC_Status, RPC_Status);
        }

        /// <summary>Forgets every offer, sent sync and open sync. Called when a new game session starts.</summary>
        public static void ResetSession()
        {
            s_offers.Clear();
            s_sent.Clear();
            s_open.Clear();
            s_leftCheck = null;   // its ZNet is gone with the old session
        }

        // ── sender ──────────────────────────────────────────────────────────

        /// <summary>
        /// Offers <paramref name="profileName"/> to every other player online. It doesn't have to be the active one.
        /// Returns the new sync (its receivers arrive later, see <see cref="SentSyncChanged"/>), or null with
        /// <paramref name="error"/> set.
        /// </summary>
        public static SentSync SendProfileToAll(string profileName, out string error)
        {
            error = null;

            if (s_rpcOffer == null || ZNet.instance == null || ZRoutedRpc.instance == null)
            {
                error = "Not connected to a game.";
                return null;
            }

            // A locked profile's content is fixed (put back to stock before every read), so a synced copy couldn't stay.
            if (ProfileManager.IsLockedProfile(profileName))
            {
                error = "Locked built-in profiles can't be synced.";
                return null;
            }

            string yamlPath = ProfileManager.GetRedeemPath(profileName);

            if (!File.Exists(yamlPath))
            {
                error = $"Profile '{profileName}' has no profile file.";
                return null;
            }

            string yaml;

            try
            {
                yaml = File.ReadAllText(yamlPath);
            }
            catch (Exception e)
            {
                // E.g. the file is open in another program; shown in the "Sync failed" toast.
                Jotunn.Logger.LogWarning($"[WBTI] Could not read profile '{profileName}' to sync it: {e}");
                error = $"Profile '{profileName}' can't be read: {e.Message}";
                return null;
            }

            if (yaml.Length > MaxYamlLength)
            {
                error = $"Profile '{profileName}' is too large to sync.";
                return null;
            }

            SentSync sent = new SentSync
            {
                SyncId = Guid.NewGuid().ToString("N"),
                ProfileName = profileName,
                SentAt = DateTime.Now,
            };
            s_sent[sent.SyncId] = sent;

            ZPackage pkg = new ZPackage();
            pkg.Write(sent.SyncId);
            pkg.Write(profileName);
            pkg.Write(yaml);
            s_rpcOffer.SendPackage(ServerUid(), pkg);

            MessageLog.AddSentSync(sent);
            RaiseSentSyncChanged(sent);
            return sent;
        }

        public static SentSync GetSentSync(string syncId)
        {
            return syncId != null && s_sent.TryGetValue(syncId, out SentSync sent) ? sent : null;
        }

        private static IEnumerator RPC_Receivers(long sender, ZPackage pkg)
        {
            if (sender != ServerUid())
                yield break;

            string syncId = pkg.ReadString();
            string serverError = pkg.ReadString();
            int count = pkg.ReadInt();

            SentSync sent = GetSentSync(syncId);
            if (sent == null)
                yield break;

            for (int i = 0; i < count; i++)
            {
                long uid = pkg.ReadLong();
                string name = pkg.ReadString();

                // An answer may in theory have come in first; keep its row.
                if (sent.Receivers.All(r => r.Uid != uid))
                    sent.Receivers.Add(new SentSyncReceiver { Uid = uid, Name = name });
            }

            sent.ReceiversKnown = true;
            sent.Error = string.IsNullOrEmpty(serverError) ? null : serverError;

            if (sent.Error != null)
                ToastNotifications.Show($"Sync of '{sent.ProfileName}' failed: {sent.Error}", ToastType.Error);
            else if (sent.Receivers.Count == 0)
                ToastNotifications.Show($"Sync of '{sent.ProfileName}': no other players online.", ToastType.Warning);
            else
                ToastNotifications.Show($"Profile '{sent.ProfileName}' sent to {Players(sent.Receivers.Count)} - waiting for their answers.", ToastType.Success);

            RaiseSentSyncChanged(sent);
        }

        private static IEnumerator RPC_Status(long sender, ZPackage pkg)
        {
            if (sender != ServerUid())
                yield break;

            string syncId = pkg.ReadString();
            long uid = pkg.ReadLong();
            string name = pkg.ReadString();
            SyncAnswer answer = (SyncAnswer)pkg.ReadInt();

            SentSync sent = GetSentSync(syncId);
            if (sent == null)
                yield break;

            SentSyncReceiver receiver = sent.Receivers.FirstOrDefault(r => r.Uid == uid);
            if (receiver == null)
            {
                receiver = new SentSyncReceiver { Uid = uid, Name = name };
                sent.Receivers.Add(receiver);
            }

            receiver.Answer = answer;
            RaiseSentSyncChanged(sent);
        }

        // ── server ──────────────────────────────────────────────────────────

        private static IEnumerator RPC_Offer(long sender, ZPackage pkg)
        {
            if (!ZNet.instance.IsServer())
                yield break;

            string syncId = pkg.ReadString();
            string profileName = pkg.ReadString();
            string yaml = pkg.ReadString();

            if (string.IsNullOrEmpty(syncId) || s_open.ContainsKey(syncId))
                yield break;

            string senderName = PlayerName(sender);
            string error = Validate(profileName, yaml);

            var receivers = new List<KeyValuePair<long, string>>();

            if (error == null)
            {
                foreach (ZNetPeer peer in ZNet.instance.GetPeers())
                {
                    if (peer.IsReady() && peer.m_uid != sender)
                        receivers.Add(new KeyValuePair<long, string>(peer.m_uid, PlayerName(peer.m_uid)));
                }

                // A host is a player too; a dedicated server only passes it on.
                if (!ZNet.instance.IsDedicated() && sender != ZNet.GetUID())
                    receivers.Add(new KeyValuePair<long, string>(ZNet.GetUID(), PlayerName(ZNet.GetUID())));
            }
            else
            {
                Jotunn.Logger.LogWarning($"[WBTI] Rejected profile sync '{profileName}' from {senderName}: {error}");
            }

            // The sender hears who it went to before any receiver can answer.
            ZPackage receiversPkg = new ZPackage();
            receiversPkg.Write(syncId);
            receiversPkg.Write(error ?? "");
            receiversPkg.Write(receivers.Count);
            foreach (KeyValuePair<long, string> receiver in receivers)
            {
                receiversPkg.Write(receiver.Key);
                receiversPkg.Write(receiver.Value);
            }
            s_rpcReceivers.SendPackage(sender, receiversPkg);

            if (receivers.Count == 0)
                yield break;

            OpenSync open = new OpenSync { SenderUid = sender };
            foreach (KeyValuePair<long, string> receiver in receivers)
                open.Pending[receiver.Key] = receiver.Value;
            s_open[syncId] = open;

            foreach (KeyValuePair<long, string> receiver in receivers)
            {
                ZPackage deliverPkg = new ZPackage();
                deliverPkg.Write(syncId);
                deliverPkg.Write(senderName);
                deliverPkg.Write(profileName);
                deliverPkg.Write(yaml);
                s_rpcDeliver.SendPackage(receiver.Key, deliverPkg);
            }

            Jotunn.Logger.LogWarning($"[WBTI] Profile sync '{profileName}' from {senderName} sent on to {receivers.Count} player(s).");

            if (s_leftCheck == null)
                s_leftCheck = ZNet.instance.StartCoroutine(CheckForLeftPlayers());
        }

        private static IEnumerator RPC_Answer(long sender, ZPackage pkg)
        {
            if (!ZNet.instance.IsServer())
                yield break;

            string syncId = pkg.ReadString();
            SyncAnswer answer = (SyncAnswer)pkg.ReadInt();

            // Only from a player this sync went to, once.
            if (!s_open.TryGetValue(syncId, out OpenSync open) || !open.Pending.TryGetValue(sender, out string name))
                yield break;

            if (answer == SyncAnswer.Waiting || answer == SyncAnswer.Left)
                yield break;

            open.Pending.Remove(sender);
            SendStatus(syncId, open.SenderUid, sender, name, answer);

            if (open.Pending.Count == 0)
                s_open.Remove(syncId);
        }

        // Reports a receiver who left before answering, and drops a sync whose sender left.
        private static IEnumerator CheckForLeftPlayers()
        {
            WaitForSeconds wait = new WaitForSeconds(LeftCheckSeconds);

            while (s_open.Count > 0)
            {
                yield return wait;

                if (ZNet.instance == null)
                    break;

                foreach (string syncId in s_open.Keys.ToList())
                {
                    OpenSync open = s_open[syncId];

                    if (!IsConnected(open.SenderUid))
                    {
                        s_open.Remove(syncId);
                        continue;
                    }

                    foreach (long uid in open.Pending.Keys.ToList())
                    {
                        if (IsConnected(uid))
                            continue;

                        SendStatus(syncId, open.SenderUid, uid, open.Pending[uid], SyncAnswer.Left);
                        open.Pending.Remove(uid);
                    }

                    if (open.Pending.Count == 0)
                        s_open.Remove(syncId);
                }
            }

            s_leftCheck = null;
        }

        private static void SendStatus(string syncId, long senderUid, long receiverUid, string receiverName, SyncAnswer answer)
        {
            ZPackage pkg = new ZPackage();
            pkg.Write(syncId);
            pkg.Write(receiverUid);
            pkg.Write(receiverName);
            pkg.Write((int)answer);
            s_rpcStatus.SendPackage(senderUid, pkg);
        }

        private static bool IsConnected(long uid)
        {
            return uid == ZNet.GetUID() || ZNet.instance.GetPeer(uid) != null;
        }

        // ── receiver ────────────────────────────────────────────────────────

        private static IEnumerator RPC_Deliver(long sender, ZPackage pkg)
        {
            if (sender != ServerUid())
                yield break;

            SyncOffer offer = new SyncOffer
            {
                SyncId = pkg.ReadString(),
                SenderName = pkg.ReadString(),
                ProfileName = pkg.ReadString(),
                ReceivedAt = DateTime.Now,
            };

            string yaml = pkg.ReadString();

            // Windows ignores capitals in folder names, so "myprofile" is this player's "MyProfile". From here on the
            // offer uses this player's own spelling, so every name comparison (the active profile, the offers,
            // the backups) matches the folder it writes to.
            offer.ProfileName = ProfileManager.GetExistingProfileName(offer.ProfileName);

            // Checked again here: the name goes into a file path. The profile is read here, once, and kept: an
            // unreadable one could never be answered.
            string error = Validate(offer.ProfileName, yaml) ?? ReadOffer(yaml, out offer.Data);
            if (error != null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Rejected profile sync '{offer.ProfileName}' from {offer.SenderName}: {error}");
                SendAnswer(offer, SyncAnswer.Failed);
                yield break;
            }

            // The newest offer per profile name wins; the one it pushes out is answered Replaced.
            SyncOffer older = s_offers.FirstOrDefault(o => string.Equals(o.ProfileName, offer.ProfileName, StringComparison.OrdinalIgnoreCase));
            if (older != null)
                Drop(older, SyncAnswer.Replaced);

            if (s_offers.Count >= MaxOffers)
                Drop(s_offers[0], SyncAnswer.Replaced);

            s_offers.Add(offer);
            MessageLog.AddReceivedSync(offer);
            OnOffersChanged();
        }

        /// <summary>
        /// Takes the offered profile: backs up the profile it replaces, keeps this player's own settings
        /// (<see cref="ProfileSettingsData.CopyPersonalSettingsFrom"/>; a profile this player didn't have keeps the
        /// sender's), writes it and reloads it when it is the active one. Answers Accepted, or Failed with
        /// <paramref name="error"/> set.
        /// </summary>
        public static bool Accept(SyncOffer offer, out string error)
        {
            error = null;

            if (!s_offers.Contains(offer))
            {
                error = "This offer is no longer waiting (a newer one replaced it).";
                return false;
            }

            try
            {
                ApplyOffer(offer);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Accepting profile sync '{offer.ProfileName}' failed: {e}");
                error = e.Message;
                Drop(offer, SyncAnswer.Failed);
                OnOffersChanged();
                return false;
            }

            Drop(offer, SyncAnswer.Accepted);
            OnOffersChanged();

            // Its own try/catch: a GUI refresh problem doesn't make the accept fail.
            try
            {
                ProfileReceived?.Invoke(offer.ProfileName);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning("[WBTI] ProfileSyncHelper.ProfileReceived handler failed: " + e);
            }

            return true;
        }

        public static void Decline(SyncOffer offer)
        {
            if (!s_offers.Contains(offer))
                return;

            Drop(offer, SyncAnswer.Declined);
            OnOffersChanged();
        }

        private static void ApplyOffer(SyncOffer offer)
        {
            // Matched again: the player may have made or renamed a profile since the offer came in.
            string name = ProfileManager.GetExistingProfileName(offer.ProfileName);

            ModData incoming = offer.Data;
            if (incoming == null)
                throw new InvalidDataException("the received profile can't be read.");

            incoming.settings = incoming.settings ?? new ProfileSettingsData();

            string path = ProfileManager.GetRedeemPath(name);

            // A profile is its folder (CreateProfile, GetProfiles); its profile.yaml can be missing (left over from a
            // crash or a cleanup by hand). Then there is nothing to back up or keep, but the folder isn't made again.
            bool folderExisted = ProfileManager.ProfileExists(name);
            bool fileExisted = File.Exists(path);

            if (folderExisted)
            {
                if (ProfileManager.IsReadOnlyProfile(name))
                    throw new InvalidOperationException($"'{name}' is a read-only profile.");

                ProfileSettingsData own = fileExisted ? ReadOwnSettings(name) : null;

                if (own != null)
                    incoming.settings.CopyPersonalSettingsFrom(own);
            }
            else if (!ProfileManager.CreateProfile(name, out string createError))
            {
                throw new InvalidOperationException(createError);
            }

            try
            {
                // The backup is made once the new version is safely written, before it is swapped in. A failed backup
                // throws, so the profile isn't replaced without one.
                FileReplaceHelper.WriteThenSwap(path,
                    p => ExtraConfigHelper.WriteRedeemsConfig(p, incoming.settings, incoming.creatureGroups, incoming.redeems),
                    fileExisted ? () => ProfileBackupHelper.Add(name, ProfileBackupHelper.SourceSync, offer.SenderName) : (Func<Action>)null);
            }
            catch
            {
                // A profile made just for this sync goes again; it never got its content.
                if (!folderExisted)
                    ProfileManager.DeleteProfile(name);

                throw;
            }

            Jotunn.Logger.LogWarning($"[WBTI] Accepted profile sync '{name}' from {offer.SenderName}.");

            if (name != ProfileManager.ActiveProfile)
                return;

            if (!ProfileManager.ReloadActiveProfile(ProfileManager.ActiveProfileChange.Sync))
                Jotunn.Logger.LogWarning($"[WBTI] Profile sync '{name}' was written, but reloading it failed.");
        }

        // The active profile's settings are the ones in memory; any other profile's come from its file.
        private static ProfileSettingsData ReadOwnSettings(string profileName)
        {
            if (profileName == ProfileManager.ActiveProfile)
                return ProfileSettingsHelper.Current;

            ProfileSettingsData settings = ExtraConfigHelper.ReadRedeemsConfig(ProfileManager.GetRedeemPath(profileName))?.settings;

            // MIGRATION(1.0.0): a profile whose settings still live in settings.yaml.
            if (settings == null && File.Exists(ProfileManager.GetSettingsPath(profileName)))
                settings = ExtraConfigHelper.ReadSettingsConfig(ProfileManager.GetSettingsPath(profileName));

            return settings;
        }

        // Takes the offer out of the list and sends its answer. The caller raises OffersChanged.
        private static void Drop(SyncOffer offer, SyncAnswer answer)
        {
            s_offers.Remove(offer);
            SendAnswer(offer, answer);
            MessageLog.NotifyChanged();
        }

        private static void SendAnswer(SyncOffer offer, SyncAnswer answer)
        {
            offer.Answer = answer;

            if (s_rpcAnswer == null || ZNet.instance == null)
                return;

            ZPackage pkg = new ZPackage();
            pkg.Write(offer.SyncId);
            pkg.Write((int)answer);
            s_rpcAnswer.SendPackage(ServerUid(), pkg);
        }

        private static void OnOffersChanged()
        {
            StatusMessages.SetSyncOffer(s_offers.Count, NextOffer);

            try
            {
                OffersChanged?.Invoke();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning("[WBTI] ProfileSyncHelper.OffersChanged handler failed: " + e);
            }
        }

        private static void RaiseSentSyncChanged(SentSync sent)
        {
            MessageLog.NotifyChanged();

            try
            {
                SentSyncChanged?.Invoke(sent);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning("[WBTI] ProfileSyncHelper.SentSyncChanged handler failed: " + e);
            }
        }

        // ── shared ──────────────────────────────────────────────────────────

        /// <summary>
        /// Added and removed redeems of <paramref name="offer"/> compared with this player's own profile of that name,
        /// by redeem id (titles may be renamed). Both empty when the player doesn't have the profile: then everything is
        /// new, see <paramref name="isNewProfile"/>.
        /// </summary>
        public static void CompareRedeems(SyncOffer offer, out List<string> added, out List<string> removed, out bool isNewProfile, out int incomingCount)
        {
            added = new List<string>();
            removed = new List<string>();

            List<RedeemData> incoming = offer.Data?.redeems ?? new List<RedeemData>();
            incomingCount = incoming.Count;

            string path = ProfileManager.GetRedeemPath(offer.ProfileName);
            isNewProfile = !File.Exists(path);

            if (isNewProfile)
                return;

            List<RedeemData> own = ExtraConfigHelper.ReadRedeemsConfig(path)?.redeems ?? new List<RedeemData>();

            var ownIds = new HashSet<string>(own.Select(r => r.id));
            var incomingIds = new HashSet<string>(incoming.Select(r => r.id));

            added.AddRange(incoming.Where(r => !ownIds.Contains(r.id)).Select(r => r.title));
            removed.AddRange(own.Where(r => !incomingIds.Contains(r.id)).Select(r => r.title));
        }

        public static string Describe(SyncAnswer answer)
        {
            switch (answer)
            {
                case SyncAnswer.Accepted: return "accepted";
                case SyncAnswer.Declined: return "declined";
                case SyncAnswer.Failed:   return "failed";
                case SyncAnswer.Replaced: return "replaced by a newer sync";
                case SyncAnswer.Left:     return "left the game";
                default:                  return "waiting";
            }
        }

        private static string Validate(string profileName, string yaml)
        {
            if (!ProfileManager.IsValidProfileName(profileName, out string nameError))
                return $"invalid name ({nameError})";

            if (ProfileManager.IsLockedProfile(profileName))
                return "locked built-in profiles can't be synced";

            if (string.IsNullOrEmpty(yaml) || yaml.Length > MaxYamlLength)
                return "empty or too large";

            return null;
        }

        // Reads the offered profile into data. Returns an error, or null when it could be read.
        private static string ReadOffer(string yaml, out ModData data)
        {
            data = null;

            try
            {
                data = ExtraConfigHelper.ReadRedeemsConfigFromText(yaml);
                return data == null ? "the profile can't be read" : null;
            }
            catch (Exception e)
            {
                return "the profile can't be read: " + e.Message;
            }
        }

        // The server's id: this game's own on the server, otherwise the one peer a client has (ZRoutedRpc's own
        // GetServerPeerID is private).
        private static long ServerUid()
        {
            if (ZNet.instance == null)
                return 0L;

            return ZNet.instance.IsServer() ? ZNet.GetUID() : ZNet.instance.GetServerPeer()?.m_uid ?? 0L;
        }

        // On the server: a player's name from its own peer list (set by the server in ZNet.RPC_PeerInfo), never from a
        // package. A host's own name comes from its player profile.
        private static string PlayerName(long uid)
        {
            if (uid == ZNet.GetUID())
                return Game.instance?.GetPlayerProfile()?.GetName() ?? "Host";

            string name = ZNet.instance.GetPeer(uid)?.m_playerName;
            return string.IsNullOrEmpty(name) ? "Unknown player" : name;
        }

        private static string Players(int count)
        {
            return count == 1 ? "1 player" : $"{count} players";
        }
    }
}
