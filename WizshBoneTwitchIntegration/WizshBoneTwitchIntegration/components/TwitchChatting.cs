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
        private string m_chosenUser;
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
            RefreshIndexDisplayForOwner(assignment.userName);
        }

        // A creature whose claim was re-assigned in place (another viewer took it over) keeps its claim component;
        // the old assignment is swapped for the new one.
        public void ReplaceCreatureAssignment(TwitchCreatureAssignment oldAssignment, TwitchCreatureAssignment newAssignment)
        {
            m_creatureAssignments.Remove(oldAssignment);
            RefreshIndexDisplayForOwner(oldAssignment.userName);
            AddCreatureAssignment(newAssignment);
        }

        // Numbering is skipped on every client until it is the claim authority, so claims that were
        // restored before the streamer finished logging in need numbering once they are.
        public void RefreshAllDisplayIndexes()
        {
            foreach (string userName in m_creatureAssignments.Select(a => a.userName).Distinct().ToList())
                RefreshIndexDisplayForOwner(userName);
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
            RefreshIndexDisplayForOwner(assignment.userName);
        }

        // Only counts manually-claimed (non-spawn) creatures currently loaded near a player.
        // Lowercased on both sides since callers pass either the raw stored assignment.userName
        // (from AddCreatureAssignment/RemoveCreatureAssignment) or an already-lowercased incoming
        // chat/command username (from UnclaimForUser) - never assume either side's casing.
        // Only claims this client's streamer manages (see TwitchCreatureClaim.IsNumberedBy) - another
        // streamer's claims are numbered by their own client, and a client that isn't logged in numbers none.
        private List<TwitchCreatureAssignment> NonSpawnSiblings(string userName)
        {
            string channel = ClaimChannel;

            return m_creatureAssignments
                .Where(a => a.userName.ToLower() == userName.ToLower() && (a.creature.GetComponent<TwitchCreatureClaim>()?.IsNumberedBy(channel) ?? false))
                .OrderBy(a => a.claimedAt)
                .ToList();
        }

        // Renumbers (or clears) the [n] suffix shown in a claimed creature's name for every one of
        // this owner's other currently-loaded manual claims - called whenever one is added/removed,
        // since the whole set's numbering can shift when membership changes.
        private void RefreshIndexDisplayForOwner(string userName)
        {
            List<TwitchCreatureAssignment> siblings = NonSpawnSiblings(userName);

            for (int i = 0; i < siblings.Count; i++)
            {
                TwitchCreatureClaim claim = siblings[i].creature?.GetComponent<TwitchCreatureClaim>();
                claim?.SetDisplayIndex(siblings.Count >= 2 ? (int?)(i + 1) : null);
            }
        }

        // Single resolution point for both the real "!unclaim" chat command (TwitchChat.cs) and the
        // WBTIUnclaim admin command - resolves the full set of matching assignments up front, from
        // one stable snapshot, THEN releases them. Releasing a claim renumbers its still-remaining
        // siblings (RefreshIndexDisplayForOwner) - resolving everyone who matches before releasing
        // anyone means that renumbering can never change which claim(s) this call already decided
        // to target, unlike re-deriving "who's number N" fresh after each release mid-loop. Only
        // sends release requests: each claim goes once its ZDO shows the release.
        public void UnclaimForUser(string userName, string target)
        {
            List<TwitchCreatureAssignment> owned = m_creatureAssignments
                .Where(a => a.userName.ToLower() == userName.ToLower())
                .ToList();

            List<TwitchCreatureAssignment> toRelease;

            if (string.IsNullOrEmpty(target))
            {
                toRelease = owned;
            }
            else if (int.TryParse(target, out int index))
            {
                List<TwitchCreatureAssignment> nonSpawnSiblings = NonSpawnSiblings(userName);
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

        public bool ContainsCreatureAssignment(string userName)
        {
            return m_creatureAssignments.Find(item => item.userName.ToLower() == userName.ToLower()) != null;
        }

        public List<TwitchCreatureAssignment> GetAllCreatureAssignments()
        {
            return m_creatureAssignments;
        }

        public TwitchCreatureAssignment GetCreatureAssignment(string userName)
        {
            return m_creatureAssignments.Find(item => item.userName.ToLower() == userName.ToLower());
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
                // whoever types "!claim" first (see AcceptClaim/TwitchChat's dispatch).
                if (ProfileSettingsHelper.Current.chattingClaimFreeForAll)
                {
                    m_chosenUser = null;
                    m_chosenPrefab = obj.gameObject;
                    m_chat.Send($"A {CreatureHelper.StripColorTags(Localization.instance.Localize(character.m_name))} is up for claiming! Type \"!claim\" to claim it!");
                    break;
                }

                List<string> users = m_chat.GetUsersInChatHistory();
                // Case-insensitive, like ContainsCreatureAssignment: chat names are lowercase, a "claim:" name keeps its case.
                List<string> assignedUsers = m_creatureAssignments.Select(item => item.userName.ToLower()).ToList();
                users.RemoveAll(item => assignedUsers.Contains(item.ToLower()));

                if (users.Count == 0)
                {
                    return;
                }

                int index = Random.Range(0, users.Count);
                string chosenUser = users[index];

                if (ContainsCreatureAssignment(chosenUser))
                {
                    continue;
                }

                m_chosenUser = chosenUser;
                m_chosenPrefab = obj.gameObject;
                m_chat.Send($"{chosenUser} you have been selected to become a {CreatureHelper.StripColorTags(Localization.instance.Localize(character.m_name))}! Type \"!claim\" to accept.");
                break;
            }
        }

        // userName is the actual chatter who typed "!claim" - TwitchChat.cs has already gated on
        // whether that's allowed to trigger this at all (only m_chosenUser, unless free-for-all).
        public void AcceptClaim(string userName)
        {
            if (m_chosenPrefab == null)
            {
                return;
            }

            // Free-for-all skips this check on purpose: first to type "!claim" wins, regardless of
            // how many claims they already hold. Only the non-free-for-all path limits one per user.
            if (!ProfileSettingsHelper.Current.chattingClaimFreeForAll && ContainsCreatureAssignment(userName))
            {
                return;
            }

            GameObject creature = m_chosenPrefab;
            m_chosenUser = null;
            m_chosenPrefab = null;

            // The offer was checked at scan time, but time passes between the offer and this accept: another game may
            // have claimed it, or it finished taming, meanwhile. Checked here against this game's copy of the ZDO; the
            // owner turns down what this copy doesn't show yet (ClaimRequestHelper.TurnsDownChatClaim).
            if (!IsClaimable(creature))
                return;

            Character character = creature.GetComponent<Character>();

            if (character != null && character.IsTamed())
                return;

            // The claim shows, and is announced in chat (AnnounceClaim), once the owner has written it.
            ClaimHelper.RequestClaim(creature, userName, permanent: false);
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

        public string GetChosenUser()
        {
            return m_chosenUser;
        }

        // Whether there's a pending auto-scan claim offer waiting to be accepted - used by the
        // free-for-all "!claim" dispatch in TwitchChat.cs, which has no single pre-selected user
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
