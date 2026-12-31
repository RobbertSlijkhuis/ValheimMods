using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.TwitchIntegration
{
    internal class TwitchChatting : MonoBehaviour
    {
        private TwitchAuth m_auth;
        private TwitchChat m_chat;
        private List<TwitchCreatureAssignment> m_creatureAssignments = new List<TwitchCreatureAssignment>();
        private List<string> m_userBlacklist = new List<string>();
        public bool m_enabled;
        public UnityEvent<TwitchChatMessage> onNewMessage = new UnityEvent<TwitchChatMessage>();

        public float m_scanRadius = ProfileSettingsHelper.Current.chattingRadius;
        public float m_scanInterval = ProfileSettingsHelper.Current.chattingInterval;
        // The viewer an auto-scan claim offer was made to (Twitch ID), and the creature.
        private string m_chosenUserId;
        private GameObject m_chosenPrefab;

        public void Awake()
        {
            try
            {
                // Claim changes (ClaimRequestHelper): on the server, hands queued requests to a creature's new owner.
                // First, so nothing in the chat setup below can skip it.
                InvokeRepeating(nameof(TickClaimRequests), 0.5f, 0.5f);

                m_auth = Game.instance.gameObject.GetComponent<TwitchAuth>();
                m_chat = Game.instance.gameObject.GetComponent<TwitchChat>();
                m_enabled = ProfileSettingsHelper.Current.chattingEnabled;

                DeserializeUserBlackList(ProfileSettingsHelper.Current.chattingBlackList);

                InvokeRepeatingScan();
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchChatting.Awake failed: " + e);
            }
        }

        private void TickClaimRequests()
        {
            try
            {
                ClaimRequestHelper.Tick();
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchChatting.TickClaimRequests failed: " + e);
            }
        }

        // The Twitch ID of the channel this client is streaming - or "" when it isn't logged in. An ID, so a
        // streamer who changes their Twitch name keeps their claims. Stamped into every "!claim" claim (see
        // ClaimData) so that, with several streamers in one world, only the streamer a claim belongs to runs
        // its expiry and numbers it: chat, "!unclaim <n>" and the claimant's activity only exist on that
        // streamer's client. Evaluated live - the streamer logs in after the world has loaded.
        public string ClaimChannel
        {
            get
            {
                if (m_auth == null || !m_auth.m_loggedIn || m_auth.m_userInfo == null)
                    return "";

                return m_auth.m_userInfo.channelId ?? "";
            }
        }

        public void AddCreatureAssignment(TwitchCreatureAssignment assignment)
        {
            m_creatureAssignments.Add(assignment);
            RefreshIndexDisplayForOwner(assignment);
        }

        // A creature whose claim was re-assigned in place (another viewer took it over) keeps its claim component;
        // the old assignment is swapped for the new one.
        public void ReplaceCreatureAssignment(TwitchCreatureAssignment oldAssignment, TwitchCreatureAssignment newAssignment)
        {
            m_creatureAssignments.Remove(oldAssignment);
            RefreshIndexDisplayForOwner(oldAssignment);
            AddCreatureAssignment(newAssignment);
        }

        // Numbering is skipped on every client until it is the claim authority, so claims that were
        // restored before the streamer finished logging in need numbering once they are. Once per viewer.
        public void RefreshAllDisplayIndexes()
        {
            List<TwitchCreatureAssignment> viewers = new List<TwitchCreatureAssignment>();

            foreach (TwitchCreatureAssignment assignment in m_creatureAssignments)
            {
                if (!viewers.Any(viewer => viewer.SameViewer(assignment)))
                    viewers.Add(assignment);
            }

            foreach (TwitchCreatureAssignment viewer in viewers)
                RefreshIndexDisplayForOwner(viewer);
        }

        // Only drops the assignment. The claim component goes on its own: when the creature goes away, or when the ZDO
        // shows a release (ClaimHelper.Apply).
        public void RemoveCreatureAssignment(TwitchCreatureAssignment assignment)
        {
            if (assignment == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] Could not find creature assignment to remove!");
                return;
            }

            m_creatureAssignments.Remove(assignment);
            RefreshIndexDisplayForOwner(assignment);
        }

        // Only counts manually-claimed (non-spawn) creatures currently loaded near a player, of the viewer isViewer picks.
        // Only claims this client's streamer manages (see TwitchCreatureClaim.IsNumberedBy) - another
        // streamer's claims are numbered by their own client, and a client that isn't logged in numbers none.
        private List<TwitchCreatureAssignment> NonSpawnSiblings(Func<TwitchCreatureAssignment, bool> isViewer)
        {
            string channel = ClaimChannel;

            return m_creatureAssignments
                .Where(a => isViewer(a) && (a.creature.GetComponent<TwitchCreatureClaim>()?.IsNumberedBy(channel) ?? false))
                .OrderBy(a => a.claimedAt)
                .ToList();
        }

        /// <summary>
        /// Renumbers (or clears) the [n] suffix shown in a claimed creature's name for every one of this viewer's
        /// currently-loaded manual claims - called whenever one is added/removed, since the whole set's numbering can shift
        /// when membership changes, and when the viewer's name changed (TwitchCreatureClaim.UpdateClaim).
        /// </summary>
        public void RefreshIndexDisplayForOwner(TwitchCreatureAssignment viewer)
        {
            List<TwitchCreatureAssignment> siblings = NonSpawnSiblings(viewer.SameViewer);

            for (int i = 0; i < siblings.Count; i++)
            {
                TwitchCreatureClaim claim = siblings[i].creature?.GetComponent<TwitchCreatureClaim>();
                claim?.SetDisplayIndex(siblings.Count >= 2 ? (int?)(i + 1) : null);
            }
        }

        /// <summary>A claim's shown name: the viewer's name, with "[n]" when the viewer has several claims.</summary>
        public static string NumberedName(string userName, int? index)
        {
            return index.HasValue ? $"{userName} [{index}]" : userName;
        }

        /// <summary>The numbered name the claim of <paramref name="assignment"/> gets with <paramref name="userName"/>, as numbering gives it now.</summary>
        public string NumberedNameFor(TwitchCreatureAssignment assignment, string userName)
        {
            List<TwitchCreatureAssignment> siblings = NonSpawnSiblings(assignment.SameViewer);
            int position = siblings.IndexOf(assignment);

            return NumberedName(userName, siblings.Count >= 2 && position >= 0 ? (int?)(position + 1) : null);
        }

        /// <summary>"!unclaim" from chat: the chatter's claims, by their Twitch ID (by name for a claim without one).</summary>
        public void UnclaimForChatter(TwitchChatMessage message, string target)
        {
            UnclaimFor(a => a.Matches(message), target);
        }

        /// <summary>WBTIUnclaim: the claims of the viewer with this name (any capitals), as the claims show it.</summary>
        public void UnclaimForName(string userName, string target)
        {
            UnclaimFor(a => string.Equals(a.userName, userName, StringComparison.OrdinalIgnoreCase), target);
        }

        // Single resolution point for both the real "!unclaim" chat command (ChatCommandHelper) and the
        // WBTIUnclaim admin command - resolves the full set of matching assignments up front, from
        // one stable snapshot, THEN releases them. Releasing a claim renumbers its still-remaining
        // siblings (RefreshIndexDisplayForOwner) - resolving everyone who matches before releasing
        // anyone means that renumbering can never change which claim(s) this call already decided
        // to target, unlike re-deriving "who's number N" fresh after each release mid-loop. Only
        // sends release requests: each claim goes once its ZDO shows the release.
        private void UnclaimFor(Func<TwitchCreatureAssignment, bool> isViewer, string target)
        {
            List<TwitchCreatureAssignment> owned = m_creatureAssignments
                .Where(isViewer)
                .ToList();

            List<TwitchCreatureAssignment> toRelease;

            if (string.IsNullOrEmpty(target))
            {
                toRelease = owned;
            }
            else if (int.TryParse(target, out int index))
            {
                List<TwitchCreatureAssignment> nonSpawnSiblings = NonSpawnSiblings(isViewer);
                TwitchCreatureAssignment match = index >= 1 && index <= nonSpawnSiblings.Count ? nonSpawnSiblings[index - 1] : null;
                toRelease = match != null ? new List<TwitchCreatureAssignment> { match } : new List<TwitchCreatureAssignment>();
            }
            else
            {
                toRelease = owned
                    .Where(a => a.creature?.GetComponent<TwitchCreatureClaim>()?.MatchesNameTarget(target) ?? false)
                    .ToList();
            }

            foreach (TwitchCreatureAssignment assignment in toRelease)
                assignment.creature?.GetComponent<TwitchCreatureClaim>()?.RequestRelease();
        }

        public bool ContainsCreatureAssignment(TwitchCreatureAssignment assignment)
        {
            return m_creatureAssignments.Contains(assignment);
        }

        // Whether the chatter has a claim or a creature from a redeem on this game.
        private bool HasAssignment(TwitchChatMessage message)
        {
            return m_creatureAssignments.Any(item => item.Matches(message));
        }

        public List<TwitchCreatureAssignment> GetAllCreatureAssignments()
        {
            return m_creatureAssignments;
        }

        public bool CanCreatureTalk(GameObject creature)
        {
            int maxTalkers = ProfileSettingsHelper.Current.chattingMaxTalkers;

            if (maxTalkers <= 0 || Player.m_localPlayer == null)
                return true;

            Vector3 playerPos = Player.m_localPlayer.transform.position;

            return m_creatureAssignments
                .Where(item => item.creature != null)
                .OrderBy(item => Vector3.Distance(playerPos, item.creature.transform.position))
                .Take(maxTalkers)
                .Any(item => item.creature == creature);
        }

        // Delay before the first scan after the scan timer is restarted because the interval setting
        // changed - keeps a settings edit from triggering an instant scan.
        public const float RestartGracePeriod = 10f;

        public void InvokeRepeatingScan(float initialDelay = 0f)
        {
            CancelInvoke(nameof(ChattingScan));
            InvokeRepeating(nameof(ChattingScan), initialDelay, m_scanInterval);
        }

        public void ChattingScan()
        {
            try
            {
                ScanAndAssignUsers();
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchChatting.ChattingScan failed: " + e);
            }
        }

        // Whether a creature can be offered or claimed from chat: not claimed in its ZDO and not from a redeem. A claim
        // component without a ZDO claim is a creature from a redeem. Right after a "!claim", until this game's copy of the
        // ZDO has the claim (up to about 2 s on a streamer whose game is a client), the creature can still be offered;
        // a second "!claim" on it is then turned down by the owner (ClaimRequestHelper.Apply), so it can't be taken over.
        private bool IsClaimable(GameObject creature)
        {
            if (creature == null || creature.GetComponent<TwitchCreatureClaim>() != null)
                return false;

            ZNetView netView = creature.GetComponent<ZNetView>();

            if (netView == null || !netView.IsValid())
                return false;

            ZDO zdo = netView.GetZDO();

            return !ClaimData.Read(zdo).IsClaimed && !ClaimHelper.IsRedeemCreature(zdo);
        }

        public void ScanAndAssignUsers(bool bypassGate = false)
        {
            if (!bypassGate && (!m_auth.m_loggedIn || !m_enabled))
                return;

            List<GameObject> creatures = new List<GameObject>();

            // Player is likely dead
            if (Player.m_localPlayer == null)
                return;

            Collider[] objects = Physics.OverlapSphere(Player.m_localPlayer.transform.position, m_scanRadius, LayerMask.GetMask("character"));

            foreach (Collider obj in objects)
            {
                Character character = obj.gameObject.GetComponent<Character>();
                // BaseAI (not MonsterAI) so AnimalAI-driven creatures (e.g. Deer) are eligible too -
                // claiming itself never touches MonsterAI-specific behavior (see TwitchCreatureClaim).
                BaseAI baseAI = obj.gameObject.GetComponent<BaseAI>();

                if (baseAI == null || !IsClaimable(obj.gameObject))
                    continue;

                // Tamed creatures are never eligible for the auto-scan offer, regardless of settings -
                // viewers should never be able to accidentally claim someone's tame this way. IsTamed, not m_tamed: on a
                // game that doesn't own the creature, the game refreshes m_tamed from the ZDO only inside IsTamed.
                if (character != null && character.IsTamed())
                    continue;

                // Free-for-all: no user is pre-selected - the creature just becomes claimable by
                // whoever types "!claim" first (see AcceptClaim/ChatCommandHelper).
                if (ProfileSettingsHelper.Current.chattingClaimFreeForAll)
                {
                    m_chosenUserId = null;
                    m_chosenPrefab = obj.gameObject;
                    m_chat.Send($"A {CreatureHelper.StripColorTags(Localization.instance.Localize(character.m_name))} is up for claiming! Type \"!claim\" to claim it!");
                    break;
                }

                // Viewers who chatted lately and have no claim or redeem creature yet (by Twitch ID).
                List<TwitchChatMessage> viewers = m_chat.GetViewersInChatHistory();
                viewers.RemoveAll(HasAssignment);

                if (viewers.Count == 0)
                {
                    return;
                }

                TwitchChatMessage chosen = viewers[UnityEngine.Random.Range(0, viewers.Count)];
                string chosenName = chosen.displayName != "" ? chosen.displayName : chosen.userName;

                m_chosenUserId = chosen.userId;
                m_chosenPrefab = obj.gameObject;
                m_chat.Send($"{chosenName} you have been selected to become a {CreatureHelper.StripColorTags(Localization.instance.Localize(character.m_name))}! Type \"!claim\" to accept.");
                break;
            }
        }

        /// <summary>Whether the chatter is the streamer of this chat (by Twitch ID).</summary>
        public bool IsStreamer(TwitchChatMessage message)
        {
            return !string.IsNullOrEmpty(message.userId) && message.userId == ClaimChannel;
        }

        /// <summary>Whether the chatter is the viewer the open claim offer was made to (by Twitch ID).</summary>
        public bool IsChosenViewer(TwitchChatMessage message)
        {
            return !string.IsNullOrEmpty(m_chosenUserId) && message.userId == m_chosenUserId;
        }

        // message is the chatter who typed "!claim" - ChatCommandHelper has already gated on
        // whether that's allowed to trigger this at all (only the chosen viewer, unless free-for-all).
        public void AcceptClaim(TwitchChatMessage message)
        {
            if (m_chosenPrefab == null)
            {
                return;
            }

            // Free-for-all skips this check on purpose: first to type "!claim" wins, regardless of
            // how many claims they already hold. Only the non-free-for-all path limits one per user.
            if (!ProfileSettingsHelper.Current.chattingClaimFreeForAll && HasAssignment(message))
            {
                return;
            }

            GameObject creature = m_chosenPrefab;
            m_chosenUserId = null;
            m_chosenPrefab = null;

            // The offer was checked at scan time, but time passes between the offer and this accept: another game may
            // have claimed it, or it finished taming, meanwhile. Checked here against this game's copy of the ZDO; the
            // owner turns down what this copy doesn't show yet (ClaimRequestHelper.TurnsDownChatClaim).
            if (!IsClaimable(creature))
                return;

            Character character = creature.GetComponent<Character>();

            if (character != null && character.IsTamed())
                return;

            // The claim shows, and is announced in chat (AnnounceClaim), once the owner has written it. The viewers file
            // knows viewers by their login.
            string displayName = message.displayName != "" ? message.displayName : message.userName;
            ClaimHelper.RequestClaim(creature, message.userId, displayName, colorsName: message.userName, permanent: false);
        }

        /// <summary>
        /// Posts "Creature X is now claimed by Y!" in this streamer's chat. Called by ClaimHelper.Apply when a claim from
        /// "!claim" stamped with this game's channel first shows here.
        /// </summary>
        public void AnnounceClaim(string speciesName, string userName)
        {
            if (m_chat == null)
                return;

            m_chat.Send($"Creature {CreatureHelper.StripColorTags(Localization.instance.Localize(speciesName ?? ""))} is now claimed by {userName}!");
        }

        /// <summary>
        /// Called by TwitchAuth when the login ends (logout, expiry). A claim offer belongs to the login it was made in:
        /// it is withdrawn, so a chatter of the next login (maybe another channel) can't accept it.
        /// </summary>
        public void OnLoginEnded()
        {
            m_chosenUserId = null;
            m_chosenPrefab = null;
        }

        // Whether there's a pending auto-scan claim offer waiting to be accepted - used by the
        // free-for-all "!claim" dispatch in ChatCommandHelper, which has no single pre-selected user
        // to compare against.
        public bool HasOpenClaim()
        {
            return m_chosenPrefab != null;
        }

        public List<string> GetUserBlacklist()
        {
            return m_userBlacklist;
        }

        public void DeserializeUserBlackList(string value)
        {
            m_userBlacklist = new List<string>();

            if (string.IsNullOrEmpty(value))
                return;

            foreach (string entry in value.Split(','))
            {
                string trimmed = entry.Trim();
                if (trimmed.Length > 0)
                    m_userBlacklist.Add(trimmed.ToLower());
            }
        }

        /// <summary>
        /// A blank list (no entries) is valid - it just blacklists no one. Anything else is only
        /// valid when every comma-separated entry has actual content once trimmed, so a trailing/
        /// leading/double comma (an empty entry) is rejected - see <see cref="DeserializeUserBlackList"/>,
        /// which silently drops those same empty entries rather than blacklisting an empty name.
        /// </summary>
        public static bool IsUserBlacklistValid(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Trim().Length == 0)
                return true;

            foreach (string entry in value.Split(','))
            {
                if (entry.Trim().Length == 0)
                    return false;
            }

            return true;
        }
    }
}
