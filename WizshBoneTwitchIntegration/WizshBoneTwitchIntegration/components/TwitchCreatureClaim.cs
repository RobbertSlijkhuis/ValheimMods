using System;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// Links a creature to a viewer on this game: the assignment (chat bubbles, "!unclaim", the "[n]" numbering) and its
    /// talk. Two kinds: a creature from a redeem (m_isSpawn, set up by Init or ReInit), and a manual claim, set up, changed
    /// and taken down only by ClaimHelper.Apply from what the ZDO holds. A manual claim never changes the ZDO from here:
    /// expiry, numbering and "!unclaim" send a request (ClaimHelper, ClaimRequestHelper), and the change shows once the ZDO has it.
    /// </summary>
    internal class TwitchCreatureClaim : MonoBehaviour
    {
        private TwitchChatting m_chatting;
        private TwitchChat m_chat;
        private TwitchCreatureInteract m_creatureInteract;
        private TwitchCreatureAssignment m_assignment;
        private ZNetView m_netView;
        private Character m_character;

        public bool m_isSpawn = false;
        private string m_originalName;
        private DateTime m_lastMessageTime;

        // Expiry sent its release request for this claim; it is never sent again (see CheckExpiry).
        private bool m_expiryRequested;

        // The viewer ID and display name ("id|name") a Viewer request was last sent for (see RequestViewerUpdate): sent
        // once per new name, the server's queue doesn't lose it.
        private string m_viewerRequested;

        public string ClaimedUserId => m_assignment?.userId;
        public string ClaimedUserName => m_assignment?.userName;

        // The name the creature had before it was linked to a viewer: Character.m_name, or the Piece name of a
        // non-creature (e.g. a Rocky).
        public string SpeciesName => m_originalName;

        // A redeem creature's talk lines (CreatureData.talkMessage), each with {{user}} filled in.
        private List<string> m_talkMessages;

        public void Awake()
        {
            try
            {
                m_netView = gameObject.GetComponent<ZNetView>();

                if (m_netView == null || !m_netView.IsValid())
                    return;

                m_chatting = Game.instance.gameObject.GetComponent<TwitchChatting>();
                m_chat = Game.instance.gameObject.GetComponent<TwitchChat>();
                m_character = gameObject.GetComponent<Character>();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchCreatureClaim.Awake failed: " + e);
            }
        }

        public void Init(CreatureData creatureData, CustomRewardEvent customRewardEvent)
        {
            if (creatureData == null || customRewardEvent == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] Cannot assign a user to this creature claim, options is null");
                return;
            }

            m_isSpawn = true;
            m_assignment = new TwitchCreatureAssignment(customRewardEvent.RedeemerId, customRewardEvent.RedeemerName, gameObject, ProfileSettingsHelper.Current.chattingClaimDuration);
            m_originalName = m_character?.m_name;

            m_chatting.AddCreatureAssignment(m_assignment);
            SetupTalk(creatureData);
            m_chatting.onNewMessage.AddListener(CheckChatForMessage);
        }

        // A creature from a redeem, set up again from what its ZDO holds (TwitchCreaturePersistentData), or a creature
        // summoned by one (SpawnAbilityExtension). A genuine spawn whose saved settings can't be read has no creatureData.
        // userId: the redeemer's Twitch ID, "" for a redeem without one (a test redeem while logged out): matched by name.
        public void ReInit(string userId, string userName, CreatureData creatureData = null)
        {
            if (userName == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] Cannot assign a user to this creature claim, user name is null");
                return;
            }

            TwitchCreatureAssignment previousAssignment = m_assignment;

            if (previousAssignment != null)
                m_chatting.onNewMessage.RemoveListener(CheckChatForMessage);

            m_isSpawn = true;
            m_assignment = new TwitchCreatureAssignment(userId, userName, gameObject, ProfileSettingsHelper.Current.chattingClaimDuration);

            // Null-safe: some set-up paths (see TwitchCreaturePersistentData.Awake) have no Character component.
            if (m_originalName == null)
                m_originalName = GetOriginalName();

            if (previousAssignment != null)
                m_chatting.ReplaceCreatureAssignment(previousAssignment, m_assignment);
            else
                m_chatting.AddCreatureAssignment(m_assignment);

            SetupTalk(creatureData);
            m_chatting.onNewMessage.AddListener(CheckChatForMessage);
        }

        // ---- Manual claims, called by ClaimHelper.Apply only ----

        /// <summary>A claim this game didn't show yet: the creature loaded with it, or it was just made.</summary>
        public void SetUp(ClaimData claim)
        {
            m_isSpawn = false;

            if (m_originalName == null)
                m_originalName = GetOriginalName();

            m_assignment = new TwitchCreatureAssignment(claim.userId, claim.userName, gameObject, DurationOf(claim));
            m_expiryRequested = false;
            ApplyShownName(claim);

            m_chatting.AddCreatureAssignment(m_assignment);
            m_chatting.onNewMessage.AddListener(CheckChatForMessage);
            StartExpiry();
        }

        /// <summary>Another viewer took the creature over. The old viewer's assignment goes; the chat listener stays.</summary>
        public void ChangeClaimant(ClaimData claim)
        {
            TwitchCreatureAssignment previousAssignment = m_assignment;

            m_assignment = new TwitchCreatureAssignment(claim.userId, claim.userName, gameObject, DurationOf(claim));
            m_expiryRequested = false;
            ApplyShownName(claim);

            if (previousAssignment != null)
                m_chatting.ReplaceCreatureAssignment(previousAssignment, m_assignment);
            else
                m_chatting.AddCreatureAssignment(m_assignment);

            StartExpiry();
        }

        /// <summary>
        /// The same viewer's claim changed: their ID or name (a new display name, or a claim saved before claims had IDs
        /// getting its ID), the shown name, the streamer, or the permanence (e.g. another player renamed it with "claim:"
        /// to the same viewer). Keeps the assignment, so its place in the "[n]" numbering stays.
        /// </summary>
        public void UpdateClaim(ClaimData claim)
        {
            ApplyShownName(claim);

            if (m_assignment != null && (m_assignment.userId != claim.userId || m_assignment.userName != claim.userName))
            {
                m_assignment.userId = claim.userId;
                m_assignment.userName = claim.userName;

                // The numbered names carry the viewer's name: the streamer that numbers them sends them again.
                m_chatting.RefreshIndexDisplayForOwner(m_assignment);
            }

            int duration = DurationOf(claim);

            if (m_assignment == null || m_assignment.duration == duration)
                return;

            m_assignment.duration = duration;
            m_expiryRequested = false;
            StartExpiry();
        }

        /// <summary>
        /// The claim was released. previous is the claim this game showed: its colors come off only if it had some, and
        /// only then the release effect plays (live: not when the creature loaded that way). The caller destroys this component.
        /// </summary>
        public void TearDown(ClaimData previous, bool live)
        {
            if (m_chatting != null)
                m_chatting.onNewMessage.RemoveListener(CheckChatForMessage);

            CancelInvoke(nameof(CheckExpiry));
            CancelInvoke(nameof(MoveOldClaim));

            ViewerColors colors = ClaimHelper.ShownColors(previous);

            if (RecolorHelper.CanRecolorPetRock(colors, gameObject))
            {
                RecolorHelper.UnColorPetRock(gameObject);

                if (live)
                    PlayClaimEffect(gameObject);
            }
            else if (RecolorHelper.CanRecolorCreature(colors, gameObject.name))
            {
                RecolorHelper.UnColorCreature(gameObject);

                if (live)
                    PlayClaimEffect(gameObject);
            }

            if (m_character != null)
                m_character.m_name = m_originalName;

            TwitchCreatureAssignment assignment = m_assignment;
            m_assignment = null;

            if (assignment != null && m_chatting != null)
                m_chatting.RemoveCreatureAssignment(assignment);
        }

        // MIGRATION(1.0.3): 1.0.2 claims.
        /// <summary>A claim still in the 1.0.2 text: moved to its own keys by the owner (ClaimHelper.MoveOldClaim).</summary>
        public void StartOldClaimMove()
        {
            InvokeRepeating(nameof(MoveOldClaim), 0f, ClaimHelper.OldClaimRetryInterval);
        }

        // MIGRATION(1.0.3): 1.0.2 claims.
        private void MoveOldClaim()
        {
            try
            {
                if (ClaimHelper.MoveOldClaim(m_netView))
                    CancelInvoke(nameof(MoveOldClaim));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchCreatureClaim.MoveOldClaim failed: " + e);
            }
        }

        // The numbered name once the managing streamer's game wrote one, otherwise the viewer's. Null for a non-creature
        // claim (e.g. a Rocky), whose name lives only in the Tameable's saved name (the owner writes that).
        private void ApplyShownName(ClaimData claim)
        {
            if (m_character != null)
                m_character.m_name = string.IsNullOrEmpty(claim.displayName) ? claim.userName : claim.displayName;
        }

        private static int DurationOf(ClaimData claim)
        {
            return claim.permanent ? 0 : ProfileSettingsHelper.Current.chattingClaimDuration;
        }

        // This creature's claim in the ZDO; not claimed when the ZDO isn't there.
        private ClaimData ReadClaim()
        {
            return m_netView != null && m_netView.IsValid() ? ClaimData.Read(m_netView.GetZDO()) : new ClaimData();
        }

        /// <summary>See ClaimHelper.IsRedeemCreature.</summary>
        public static bool IsRedeemCreature(GameObject creature)
        {
            return ClaimHelper.IsRedeemCreature(creature);
        }

        // Played when a viewer with their own colour claims the creature, and again when that claim is released:
        // the creature's own spawn effect, or the small one for a Rocky. Every game plays it itself when it recolors, so
        // it is created local-only (ZNetView.m_forceDisableInit, which makes its ZNetView remove itself in Awake); these
        // prefabs start their TimedDestruction on Awake, which then removes the local copy. The flag is global: every
        // ZNetView that wakes while it is set stays local, so it is set only for this one Create call, and always cleared again.
        public static void PlayClaimEffect(GameObject target)
        {
            EffectList effects = RecolorHelper.IsPetRock(target)
                ? WizshBoneTwitchIntegration.Instance.effectLists.SpawnEffectSmall
                : CreatureHelper.GetValheimCreature(target.name)?.spawnEffects;

            if (effects == null)
                return;

            ZNetView.m_forceDisableInit = true;
            try
            {
                effects.Create(target.transform.position, target.transform.rotation);
            }
            finally
            {
                ZNetView.m_forceDisableInit = false;
            }
        }

        // Duration == 0 means permanent - only self-expire timed claims. Runs on its own schedule
        // instead of only re-checking when the claimed user happens to chat again, so a claim still
        // expires even if they never do. Started on every game that shows the claim, but CheckExpiry only
        // acts on the streamer the claim belongs to.
        private void StartExpiry()
        {
            m_lastMessageTime = DateTime.Now;

            // A new claimant or a change of permanence restarts it - cancel any previous timer first so they don't stack.
            CancelInvoke(nameof(CheckExpiry));

            if (m_assignment.duration > 0)
                InvokeRepeating(nameof(CheckExpiry), ProfileSettingsHelper.Current.chattingInterval, ProfileSettingsHelper.Current.chattingInterval);
        }

        // Whether this client's streamer is the one this claim is stamped with - the only client that
        // runs its expiry and numbers it. False on every client that isn't logged in to Twitch, and on
        // the other streamer's client when two share a world: they just show the ZDO.
        private bool IsManagedByThisClient()
        {
            string channel = m_chatting.ClaimChannel;

            return channel != "" && channel == ReadClaim().channelId;
        }

        // Whether the streamer on `channel` numbers this claim: it is this viewer's in the ZDO and stamped with that
        // channel, or an unstamped claim ("claim:" rename) the streamer may adopt. Used by TwitchChatting to pick the
        // claims it counts for the "[n]" suffix and "!unclaim <n>".
        public bool IsNumberedBy(string channel)
        {
            if (m_isSpawn || channel == "" || m_assignment == null)
                return false;

            ClaimData claim = ReadClaim();

            return IsAssignedViewer(claim) && (claim.channelId == "" || claim.channelId == channel);
        }

        // Whether the claim in the ZDO is this assignment's viewer (ViewerIdentity).
        private bool IsAssignedViewer(ClaimData claim)
        {
            return claim.IsClaimed && m_assignment != null
                && ViewerIdentity.Same(claim.userId, claim.userName, m_assignment.userId, m_assignment.userName);
        }

        // Character.m_name for creatures; the Piece name for a non-creature claim (e.g. a Rocky) so
        // "!unclaim <name>" can still match it by its species name.
        private string GetOriginalName()
        {
            return m_character != null ? m_character.m_name : gameObject.GetComponent<Piece>()?.m_name;
        }

        // Unload, death, or a release (ClaimHelper destroys this component after TearDown). Writes nothing to the ZDO, and
        // doesn't uncolor: a creature that goes away needs neither, and a release was handled by TearDown already.
        public void OnDestroy()
        {
            try
            {
                if (m_chatting != null)
                    m_chatting.onNewMessage.RemoveListener(CheckChatForMessage);

                if (m_creatureInteract != null)
                    Destroy(m_creatureInteract);

                CancelInvoke(nameof(CheckExpiry));

                TwitchCreatureAssignment assignment = m_assignment;
                m_assignment = null;

                if (assignment != null && m_chatting != null)
                    m_chatting.RemoveCreatureAssignment(assignment);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchCreatureClaim.OnDestroy failed: " + e);
            }
        }

        // A redeem creature's talk: random lines from its talk message, every talk interval, and on interact.
        // Shown straight through Chat.SetNpcText (ShowBubbleText), the same for every creature; no NpcTalk is added.
        private void SetupTalk(CreatureData creatureData)
        {
            if (creatureData == null || !creatureData.talks || creatureData.talkMessage == null)
                return;

            // Interact talk needs a Humanoid (TwitchCreatureInteract), which only MonsterAI creatures have.
            bool talksOnInteract = creatureData.talkInteract && gameObject.GetComponent<MonsterAI>() != null;

            if (talksOnInteract)
                m_creatureInteract = gameObject.AddComponent<TwitchCreatureInteract>();

            m_talkMessages = ParseTalkMessages(creatureData.talkMessage);

            if (creatureData.talkInterval >= 3f)
                InvokeRepeating(nameof(SayAMessage), 0f, creatureData.talkInterval);
            else if (!talksOnInteract)
                SayAMessage();
        }

        // Splits a talk message into its ';'-separated parts and replaces {{user}} (the same
        // placeholder every announcement message uses) with the redeemer's name in each.
        private List<string> ParseTalkMessages(string talkMessage)
        {
            List<string> messages = new List<string>(talkMessage.Split(';'));

            for (int i = 0; i < messages.Count; i++)
                messages[i] = MessageHelper.ParseVariables("{{user}}", m_assignment.userName, messages[i]);

            return messages;
        }

        // A random talk line, if this creature is among the nearest talkers. Also called by TwitchCreatureInteract.
        public void SayAMessage()
        {
            if (m_talkMessages == null || m_talkMessages.Count == 0 || Chat.instance == null)
                return;

            if (!m_chatting.CanCreatureTalk(gameObject))
                return;

            string text = m_talkMessages[UnityEngine.Random.Range(0, m_talkMessages.Count)];

            ShowBubbleText(text);
        }

        // The speech bubble, written straight to Chat (what NpcTalk.Say does internally): only needs a GameObject to
        // anchor to, so it works the same for creatures with or without a MonsterAI, and for a Rocky.
        private void ShowBubbleText(string text)
        {
            if (Chat.instance == null)
                return;

            Chat.instance.SetNpcText(gameObject, Vector3.up * GetBubbleHeight(), ProfileSettingsHelper.Current.chattingCullingRange, 10f, "", text, large: false);
        }

        // Creatures keep the fixed 2m anchor. A non-creature claim (e.g. a Rocky) can be far smaller, so
        // anchor just above the top of its meshes instead of floating a couple of meters over it.
        private float GetBubbleHeight()
        {
            if (m_character != null)
                return 2f;

            Bounds bounds = default;
            bool hasBounds = false;

            foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
            {
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer))
                    continue;

                if (!hasBounds)
                    bounds = renderer.bounds;
                else
                    bounds.Encapsulate(renderer.bounds);

                hasBounds = true;
            }

            return hasBounds ? Mathf.Max(0.5f, bounds.max.y - transform.position.y + 0.5f) : 2f;
        }

        private void CheckChatForMessage(TwitchChatMessage message)
        {
            if (message == null || m_assignment == null)
                return;

            if (!m_assignment.Matches(message))
                return;

            // Chatting again keeps a timed claim alive - CheckExpiry is what actually decides
            // whether too much time has passed since this was last refreshed.
            m_lastMessageTime = DateTime.Now;

            RequestViewerUpdate(message);

            // "!unclaim" itself is intercepted centrally in ChatCommandHelper (calls
            // TwitchChatting.UnclaimForChatter directly) before ever reaching this per-creature
            // broadcast - resolving it here independently per claim caused a releasing claim to
            // shift another still-pending claim's live index into matching within the same broadcast.

            if (message.message.Equals("!heal", StringComparison.OrdinalIgnoreCase) && (m_originalName?.Contains("shaman") ?? false))
            {
                if (m_character == null)
                {
                    Jotunn.Logger.LogError("[WBTI] Cannot finish command !heal, humanoid is null");
                    return;
                }

                if (m_character.InAttack())
                    return;

                MonsterAI monsterAI = gameObject.GetComponent<MonsterAI>();

                if (monsterAI == null)
                {
                    Jotunn.Logger.LogError("[WBTI] Could not find monster AI to start healing");
                    return;
                }

                BroadcastBubble("Alright... healing!");

                if (m_chatting.CanCreatureTalk(gameObject))
                    ShowBubbleText("Alright... healing!");

                // EquipBestWeapon is Humanoid-only - this easter egg is gated to shaman-type
                // creatures above (always Humanoid+MonsterAI), so the cast always succeeds in
                // practice; the null-conditional just keeps this compiling now that m_character
                // is typed as the shared Character base (for AnimalAI creature support).
                (m_character as Humanoid)?.EquipBestWeapon(m_character, null, m_character, null);
                monsterAI.DoAttack(m_character, true);
                return;
            }

            // Sent before the local talker check: that check ranks creatures by distance to THIS
            // client's player, and every receiver applies its own.
            BroadcastBubble(message.message);

            if (m_chatting.CanCreatureTalk(gameObject))
                ShowBubbleText(message.message);
        }

        // A manual claim this streamer numbers, whose viewer chats under another display name than the claim has, or that
        // has no ID yet (MIGRATION(1.0.3): a claim saved before claims had IDs, matched by name until now): asks the owner
        // to save the viewer's ID and current display name, with the numbered name for it. Only the streamer that numbers
        // the claim sends it (the numbered name is theirs), once per new name.
        private void RequestViewerUpdate(TwitchChatMessage message)
        {
            if (m_isSpawn || string.IsNullOrEmpty(message.userId) || m_netView == null || !m_netView.IsValid())
                return;

            string channel = m_chatting.ClaimChannel;

            if (!IsNumberedBy(channel))
                return;

            string displayName = message.displayName != "" ? message.displayName : message.userName;
            ClaimData claim = ReadClaim();

            if (claim.userId == message.userId && claim.userName == displayName)
                return;

            string requested = message.userId + "|" + displayName;

            if (m_viewerRequested == requested)
                return;

            m_viewerRequested = requested;

            ClaimRequestHelper.RequestViewer(m_netView.GetZDO(), claim.userId, claim.userName, message.userId, displayName, channel,
                m_chatting.NumberedNameFor(m_assignment, displayName));
        }

        // Chat-driven bubbles only exist on the client that receives viewer chat - tell the others so
        // they show it too (see ChatBubbleSyncHelper). Scripted talk is not broadcast, every client
        // runs that itself.
        private void BroadcastBubble(string text)
        {
            if (m_netView != null && m_netView.IsValid())
                ChatBubbleSyncHelper.Broadcast(m_netView.GetZDO().m_uid, text);
        }

        // Receiving end of ChatBubbleSyncHelper: the streamer's client showed this creature's bubble,
        // so show it here too, subject to this client's own talker limit and culling range.
        public void ShowRemoteBubble(string text)
        {
            if (m_chatting == null || !m_chatting.CanCreatureTalk(gameObject))
                return;

            ShowBubbleText(text);
        }

        // Called by TwitchChatting.UnclaimFor once it has already decided this claim should be
        // released - no matching happens here, the decision was made centrally against a stable
        // snapshot (see UnclaimFor for why that matters). Only asks: the claim goes once the ZDO shows the release.
        public void RequestRelease()
        {
            // A creature from a redeem stays its redeemer's claim until it dies or is removed.
            if (m_isSpawn || m_assignment == null)
                return;

            ClaimHelper.RequestRelease(gameObject, m_assignment.userId, m_assignment.userName);
        }

        // Name-matching half of "!unclaim <name>" targeting - the index half lives entirely in
        // TwitchChatting.UnclaimFor now (it needs every sibling's position at once, not just
        // this one claim's own state). Matches the localized species name rather than the raw
        // prefab id (avoids "FallenValkyrie"-style confusion); spawned creatures also accept their
        // current display name, since a redeem can rename them to something like "Fluffy" that
        // m_originalName no longer reflects.
        public bool MatchesNameTarget(string target)
        {
            string originalName = Localization.instance.Localize(m_originalName ?? "");

            if (originalName.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            if (m_isSpawn)
            {
                string currentName = Localization.instance.Localize(m_character?.m_name ?? "");
                return currentName.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            return false;
        }

        // The claimant's chat only ever reaches the client of the streamer whose channel they chat in,
        // so only that client can tell they went quiet. Everywhere else - including the other
        // streamer's client when two share a world - the claim just waits for the ZDO to be cleared.
        // Sends one release request; the claim goes once the ZDO shows it (ClaimHelper.Apply). Never sent again:
        // the server's queue doesn't lose it, and the owner turns it down if the creature has changed hands since.
        public void CheckExpiry()
        {
            if (m_assignment == null)
                return;

            if (!IsManagedByThisClient())
            {
                m_lastMessageTime = DateTime.Now;
                return;
            }

            if (m_expiryRequested || DateTime.Now.Subtract(m_lastMessageTime).TotalSeconds <= m_assignment.duration)
                return;

            m_expiryRequested = true;
            ClaimHelper.RequestRelease(gameObject, m_assignment.userId, m_assignment.userName);
        }

        // Asks for this claim's owner+index disambiguation suffix, e.g. "Alice [2]" - called by
        // TwitchChatting.RefreshIndexDisplayForOwner whenever the owner's number of simultaneously-loaded
        // manual claims changes. Never for redeem spawns (m_isSpawn). The owner writes the shown name and the
        // Tameable's saved name (Tameable.GetHoverName() prefers it over Character.m_name); every game, this one
        // too, shows it once the ZDO has it (ClaimHelper.Apply).
        public void SetDisplayIndex(int? index)
        {
            // Only the streamer this claim belongs to numbers it: the suffix depends on which of the
            // owner's claims that client has loaded, so any other client computing it would overwrite the
            // shared name with a different one.
            string channel = m_chatting.ClaimChannel;

            if (m_isSpawn || channel == "" || m_assignment == null || m_netView == null || !m_netView.IsValid())
                return;

            ClaimData claim = ReadClaim();

            // Not this viewer's any more in the ZDO (Apply follows within a second): nothing to number.
            if (!IsAssignedViewer(claim))
                return;

            // Claimed by another streamer: that client numbers it. An unstamped claim ("claim:" rename) is adopted
            // by the request below. If two streamers adopt at the same moment the first to reach the server wins.
            if (claim.channelId != "" && claim.channelId != channel)
                return;

            string displayName = TwitchChatting.NumberedName(m_assignment.userName, index);

            // Always sent, also when the ZDO shows this name already: a request for another number can still be on its
            // way, and would otherwise win. An unchanged name changes nothing in the ZDO (decided 2026-12-12).
            ClaimRequestHelper.RequestDisplay(m_netView.GetZDO(), m_assignment.userId, m_assignment.userName, channel, displayName);
        }
    }
}
