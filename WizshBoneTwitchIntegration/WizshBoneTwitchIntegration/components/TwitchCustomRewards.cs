using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Exceptions;
using WizshBoneTwitchIntegration.Gui;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchApi;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.TwitchIntegration
{
    internal class TwitchCustomRewards : MonoBehaviour
    {
        private TwitchAuth m_auth;
        private TwitchChat m_chat;
        // TwitchAuth's EventSub connection, set in Start (TwitchAuth is added after this component).
        private TwitchEventSubClient m_eventSub;
        public bool m_enabled = false;

        // Twitch's queue for our rewards, plus what was completed or refunded this login. Cleared when the login ends.
        public readonly RedeemHistory m_redeemHistory = new RedeemHistory();

        // The rewards whose waiting redemptions have been read into the history this login.
        private readonly HashSet<string> m_queueReadRewardIds = new HashSet<string>();

        // Rewards Twitch confirmed are ours, or not ours, when a redemption came in on a reward the last sync didn't
        // know. Only ours go into the history: Twitch lets only the app that created a reward complete or refund it.
        private readonly HashSet<string> m_ownRewardIds = new HashSet<string>();
        private readonly HashSet<string> m_foreignRewardIds = new HashSet<string>();

        public readonly BulkRedeemResolveHelper m_bulkResolveHelper = new BulkRedeemResolveHelper();

        // Queues for redeems whose effect takes a while, by name (GetQueue). Not static: they run on this component, so
        // every world load starts with fresh ones.
        private readonly Dictionary<string, RedeemQueue> m_queues = new Dictionary<string, RedeemQueue>();

        // Twitch's reward cap is shared with rewards we didn't create (the streamer's own, other tools').
        // How many of those the channel had at the last Helix lookup; null when unknown (logged out, or
        // the lookup failed). Our own rewards are managed by the sync, so they aren't counted here.
        public int? OtherChannelRewards { get; private set; }

        /// <summary>
        /// Raised on the main thread whenever <see cref="OtherChannelRewards"/> changes (a lookup finished,
        /// or logout cleared it), so an open Redeems tab can update itself. Static because the UI outlives
        /// this component (it lives on <c>Game.instance</c>, which is replaced per world).
        /// </summary>
        public static event Action ChannelRewardCountsChanged;

        // How far before the last message from before a connection loss the catch-up still counts a redemption as missed.
        private const float CatchUpMarginSeconds = 60f;

        private const int ResolveRetryDelayMilliseconds = 3000;

        private const float ChannelLookupTimeoutSeconds = 10f;
        private const float SyncDelaySeconds = 1.5f;
        private Coroutine m_delayedSync;

        // Everything that changes the rewards on Twitch goes through one worker (RunWorkerAsync) that does one thing
        // at a time. Callers only note what they want - a sync to the current state, or a clear - and the worker picks
        // it up as soon as the step that is running is done, so two actions never overlap however fast they follow
        // each other. Only the worker touches Twitch; it runs on the main thread between its awaits.
        private bool m_workerRunning;
        private bool m_syncRequested;
        private ClearRequest m_clearRequest;

        // Lets a running sync stop after its current request when something newer is waiting; the worker then
        // starts over from the rewards as they are on Twitch by then.
        private CancellationTokenSource m_passCancel;

        // True from switching redeems on until a sync pass has put them on Twitch. A pass that fails in that time switches
        // them off again (FailUnconfirmedEnable); once one has succeeded, a later failed pass leaves them on.
        private bool m_enableUnconfirmed;

        // How a sync pass ended. NotDone: it didn't get to Twitch (cancelled, skipped, redeems switched off meanwhile),
        // so the pass after it decides. A pass where Twitch only rejected some of the rewards is Done.
        private enum PassOutcome { Done, Failed, NotDone }

        // Past this many, the rest of a pass's rejected and skipped redeems only go to Messages (ShowRewardProblems).
        private const int MaxProblemToasts = 5;

        private class ClearRequest
        {
            public string ChannelId;
            public string Token;
            public readonly TaskCompletionSource<bool> Done = new TaskCompletionSource<bool>();

            /// <summary>Ids of the rewards the clear has confirmed deleted, also when it did not get through all of them.</summary>
            public readonly HashSet<string> DeletedRewardIds = new HashSet<string>();
        }

        // Redeem id -> id of its reward on Twitch, as far as the last sync knows. This is the link between a redeem
        // and its reward that survives a rename: the sync finds the reward by it (and edits it instead of replacing
        // it), a redemption is matched to its redeem by it, and the history lookup uses it. Only lives for the session:
        // the rewards are removed at logout, so there is nothing to remember across one.
        private readonly Dictionary<string, string> m_rewardIds = new Dictionary<string, string>();

        // Redeem id -> when it was disabled (UTC), for disabled redeems whose reward stays on Twitch, disabled, so the
        // redemptions waiting on it can still be completed or refunded (KeptDisabledRewardHelper). Only lives for the
        // session, like m_rewardIds. An entry whose redeem is enabled again, gone from the profile, or without a reward
        // is dropped by BuildWanted.
        private readonly Dictionary<string, DateTime> m_keptDisabled = new Dictionary<string, DateTime>();

        public void Awake()
        {
            try
            {
                m_chat = gameObject.GetComponent<TwitchChat>();
                ViewerStore.Sync();
                RedeemHelper.ReadRedeems();
                ProgressionHelper.Changed += OnProgressionChanged;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchCustomRewards.Awake failed: " + e);
            }
        }

        // Start, not Awake: LoginPatchesWBTI adds TwitchAuth after this component.
        public void Start()
        {
            try
            {
                m_auth = gameObject.GetComponent<TwitchAuth>();
                m_eventSub = m_auth.EventSub;
                m_eventSub.Resubscribed += OnEventSubResubscribed;
                m_eventSub.Stopped += OnEventSubStopped;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchCustomRewards.Start failed: " + e);
            }
        }

        public void OnDestroy()
        {
            ProgressionHelper.Changed -= OnProgressionChanged;

            // No more syncs for a component that is gone; a clear that was asked for still runs.
            m_syncRequested = false;
            m_passCancel?.Cancel();

            // TwitchAuth stops the connection itself when it is destroyed.
            if (m_eventSub != null)
            {
                m_eventSub.Resubscribed -= OnEventSubResubscribed;
                m_eventSub.Stopped -= OnEventSubStopped;
            }

            OnLoginEnded();
        }

        // A kill, a new material, a world key, the spawn or the setting may have changed which redeems are offered.
        private void OnProgressionChanged()
        {
            if (IsLoggedIn && m_enabled)
                SetRewards();
        }

        /// <summary>Called by TwitchAuth when a login completes, after it started the EventSub connection.</summary>
        public void OnLoginStarted()
        {
            m_auth = gameObject.GetComponent<TwitchAuth>();

            // Rewards that stayed on Twitch from before (the login was ended by Twitch, not by a logout, so they were not
            // removed) may have redemptions waiting. A first login has no rewards linked yet: the sync reads them.
            _ = ReadQueueAsync(new List<string>(m_rewardIds.Values));
        }

        /// <summary>
        /// Called by TwitchAuth when redemptions stop for the login (after it stopped the EventSub connection). The login
        /// is over, so the history it built is dropped too, and a running Complete All / Refund All of it stops.
        /// </summary>
        public void OnLoginEnded()
        {
            m_bulkResolveHelper.Stop();
            m_redeemHistory.Clear();
            m_queueReadRewardIds.Clear();
            m_ownRewardIds.Clear();
            m_foreignRewardIds.Clear();
        }

        public List<RedeemData> GetRedeemList()
        {
            return RedeemHelper.redeems;
        }

        public void SetEnableRedeems(bool value)
        {
            if (value)
            {
                // Nothing can be pushed to Twitch while logged out, so don't claim redeems are on.
                // The user info is needed too: without its channel id the reward-limit lookup is
                // skipped and the push goes out unchecked.
                if (m_auth == null)
                    m_auth = gameObject.GetComponent<TwitchAuth>();

                if (!IsLoggedIn)
                {
                    Jotunn.Logger.LogWarning("[WBTI] Redeems were not enabled: not logged in to Twitch.");
                    return;
                }

                if (m_auth.m_userInfo == null)
                {
                    Jotunn.Logger.LogWarning("[WBTI] Redeems were not enabled: the Twitch user info is not loaded yet.");
                    return;
                }
            }

            // Switched on from off: shown as on at once, but switched off again if the push fails. Already on stays on.
            if (value && !m_enabled)
                m_enableUnconfirmed = true;

            m_enabled = value;

            if (value)
                SetRewards();
            else
                StartCoroutine(WarnIfNotCleared(ClearRewards()));
        }

        public bool HasUnresolvedRedeems()
        {
            return m_enabled
                && m_redeemHistory.Exists(item => IsWaiting(item) && !item.IsUnknown);
        }

        // Whether the redemption still needs the streamer: unfulfilled and not taken care of by auto-resolve. With
        // auto-resolve on that is only a redemption whose complete or refund Twitch did not accept.
        private bool IsWaiting(CustomRewardEvent item)
        {
            return item.Status == CustomRewardRedemptionState.Unfulfilled
                && (!ProfileSettingsHelper.Current.autoResolveRedeems || item.ResolveFailed);
        }

        // Adds a redemption of one of our rewards to the history (or finds the entry it already has) and returns the
        // history's own instance, which is the one to work with from then on.
        private CustomRewardEvent AddToHistory(CustomRewardEvent redemption)
        {
            CustomRewardEvent entry = m_redeemHistory.AddOrGet(redemption, out bool added);

            // Fires each time the number of still-unfulfilled redeems climbs to the threshold. An add raises that number
            // by at most 1, so every upward crossing lands exactly on it.
            if (added && entry.Status == CustomRewardRedemptionState.Unfulfilled && m_redeemHistory.CountUnfulfilled() == RedeemHistory.WarnSize)
            {
                string warning = $"Redeem history is getting full ({RedeemHistory.WarnSize}/{RedeemHistory.MaxSize})";
                Jotunn.Logger.LogWarning($"[WBTI] {warning}");

                // Both: the open window covers the center message, and a toast only shows in the open window.
                ToastNotifications.Show(warning, ToastType.Warning);

                if (Player.m_localPlayer != null)
                    Player.m_localPlayer.Message(MessageHud.MessageType.Center, warning);
            }

            return entry;
        }

        /// <summary>
        /// Adds up to <paramref name="count"/> fake waiting redemptions to the history, the same way real ones get in
        /// (WBTIHistorySeed). Returns how many were added.
        /// </summary>
        public int SeedHistory(int count)
        {
            List<CustomRewardEvent> seeds = TestRedeemEventHelper.CreateSeeds(count, m_redeemHistory.Count);

            foreach (CustomRewardEvent seed in seeds)
                AddToHistory(seed);

            return seeds.Count;
        }

        // A reward of ours: linked to a redeem by the last sync, or confirmed by Twitch.
        private bool IsOurReward(string rewardId)
        {
            return !string.IsNullOrEmpty(rewardId) && (m_rewardIds.ContainsValue(rewardId) || m_ownRewardIds.Contains(rewardId));
        }

        public bool IsLoggedIn => m_auth != null && m_auth.m_loggedIn;

        /// <summary>
        /// Whether redemptions of <paramref name="redeem"/> are still waiting to be completed or refunded. Found by the
        /// redeem's reward, so redemptions made under an earlier title (before a rename) count too. A redeem without
        /// a known reward has none.
        /// </summary>
        public bool HasUnresolvedRedeemsFor(RedeemData redeem)
        {
            if (!m_enabled || !m_rewardIds.TryGetValue(redeem.id ?? "", out string rewardId))
                return false;

            return m_redeemHistory.Exists(item => IsWaiting(item) && item.CustomRewardId == rewardId);
        }

        /// <summary>
        /// The redeem a redemption belongs to: by the id of the reward it was made on, which still works while Twitch
        /// shows an old title (a rename that is not synced yet). Null when the reward is not one the last sync knows.
        /// </summary>
        private RedeemData FindRedeemFor(CustomRewardEvent customRewardEvent)
        {
            if (!string.IsNullOrEmpty(customRewardEvent.CustomRewardId))
            {
                foreach (KeyValuePair<string, string> link in m_rewardIds)
                {
                    if (link.Value != customRewardEvent.CustomRewardId)
                        continue;

                    RedeemData byId = RedeemHelper.GetRedeemById(link.Key);

                    if (byId != null)
                        return byId;
                }
            }

            return null;
        }

        public void Update()
        {
            try
            {
                // TwitchAuth pumps the connection; this only reads what it received.
                if (m_eventSub == null || !m_eventSub.RedemptionsActive || !m_auth.m_loggedIn)
                    return;

                // Status changes are only bookkeeping, so they are all taken at once.
                while (m_eventSub.TryDequeueStatusChange(out CustomRewardEvent statusChange))
                    ApplyStatusChange(statusChange);

                // One redemption per frame, so the effects of a burst keep some spacing.
                if (m_eventSub.TryDequeue(out CustomRewardEvent customRewardEvent))
                    ReceiveRedemption(customRewardEvent);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in custom rewards update: " + e);
            }
        }

        // A redemption from Twitch. The subscription sends the redemptions of every custom reward on the channel; only
        // those of our rewards are handled (and shown in the history), since only those can be completed or refunded by us.
        private void ReceiveRedemption(CustomRewardEvent redemption)
        {
            if (IsOurReward(redemption.CustomRewardId))
            {
                HandleRedeem(redemption);
                return;
            }

            if (m_foreignRewardIds.Contains(redemption.CustomRewardId))
            {
                LogNotOurReward(redemption);
                return;
            }

            _ = CheckRewardThenHandleAsync(redemption);
        }

        // A redemption on a reward the last sync doesn't know (one it is still creating, or one that isn't ours): asks
        // Twitch whose it is. Never throws.
        private async Task CheckRewardThenHandleAsync(CustomRewardEvent redemption)
        {
            try
            {
                int generation = m_redeemHistory.Generation;
                bool? ours = await TwitchRewardSync.IsOwnRewardAsync(m_auth?.m_userInfo?.channelId, redemption.CustomRewardId);

                // The login ended, or Twitch stopped the redemptions, while Twitch was asked.
                if (generation != m_redeemHistory.Generation || !m_eventSub.RedemptionsActive)
                    return;

                if (ours == false)
                {
                    m_foreignRewardIds.Add(redemption.CustomRewardId);
                    LogNotOurReward(redemption);
                    return;
                }

                // Unknown: left out, like another app's. Not remembered, so the next redemption on it is checked again. If
                // it was ours after all (redeemed before the sync that created it had linked it), its effect doesn't run,
                // but it is still waiting on Twitch: the queue read after that sync puts it in the history, to complete or
                // refund.
                if (ours == null)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Could not check whether '{redemption.CustomRewardTitle}' is one of our rewards; it is left out.");
                    return;
                }

                m_ownRewardIds.Add(redemption.CustomRewardId);
                HandleRedeem(redemption);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not handle the redemption of '{redemption.CustomRewardTitle}': {e}");
            }
        }

        private static void LogNotOurReward(CustomRewardEvent redemption)
        {
            Jotunn.Logger.LogWarning($"[WBTI] Redeem '{redemption.CustomRewardTitle}' is not one of our rewards, leaving it to Twitch's own queue.");
        }

        // Twitch reports a redemption of the channel as completed or refunded (by us, on twitch.tv or by another tool).
        private void ApplyStatusChange(CustomRewardEvent change)
        {
            CustomRewardEvent entry = m_redeemHistory.Find(change.RedemptionId);

            if (entry != null)
            {
                m_redeemHistory.ApplyStatus(entry, change.Status);
                return;
            }

            // Not in the history yet (resolved before it was read or delivered): shown as resolved, if it is ours.
            if (IsOurReward(change.CustomRewardId) && RedeemHistory.IsResolved(change.Status))
                AddToHistory(change);
        }

        /// <summary>
        /// The queue with this name, made on first use. Effects in one queue wait for each other, separate queues run at the
        /// same time: a redeem type uses its own name, or another type's to wait for that one too. HandleRedeem must not
        /// finish a queued redeem itself, the queue does (finishesLater).
        /// </summary>
        public RedeemQueue GetQueue(string name)
        {
            if (!m_queues.TryGetValue(name, out RedeemQueue queue))
            {
                queue = new RedeemQueue(this, name, FinishRedeem, FailQueuedRedeem);
                m_queues.Add(name, queue);
            }

            return queue;
        }

        private void FailQueuedRedeem(Exception e, CustomRewardEvent customRewardEvent)
        {
            if (e is RedeemException redeemException)
                HandleRedeemException(redeemException, customRewardEvent);
            else
                HandleUnexpectedRedeemError(e, customRewardEvent);
        }

        public void HandleRedeem(CustomRewardEvent customRewardEvent)
        {
            try
            {
                if (customRewardEvent == null)
                    return;

                // From here on the history's own instance is used, so the state set below is what the history shows. A test
                // redeem exists only in the game and is not in the history.
                if (!customRewardEvent.IsTest)
                    customRewardEvent = AddToHistory(customRewardEvent);

                // Resolved already, on Twitch or here: nothing left to run.
                if (customRewardEvent.Status == CustomRewardRedemptionState.Fulfilled || customRewardEvent.Status == CustomRewardRedemptionState.Canceled)
                    return;

                // A test redeem already carries the id of its redeem; a redemption from Twitch is matched through its reward.
                RedeemData redeem = RedeemHelper.GetRedeemById(customRewardEvent.RedeemId) ?? FindRedeemFor(customRewardEvent);
                if (redeem == null)
                {
                    // Not refunded or resolved on purpose. One of our rewards whose redeem is no longer in the profile (or
                    // whose reward the last sync hasn't linked yet): it is left unresolved in the history for the streamer
                    // to decide, and doesn't count as unresolved.
                    customRewardEvent.IsUnknown = true;
                    Jotunn.Logger.LogWarning($"[WBTI] Redeem '{customRewardEvent.CustomRewardTitle}' is not in the active profile, leaving it unresolved in the history.");
                    return;
                }

                customRewardEvent.RedeemId = redeem.id;
                PerformanceRecorder.OnRedeemReceived(redeem.title);

                // Also before the spawn, which looks up the redeemer's colors. Not for a test redeem: WBTIFakeRedeemer makes up
                // an ID.
                if (!customRewardEvent.IsTest)
                    ViewerStore.See(customRewardEvent.RedeemerId, customRewardEvent.RedeemerLogin, customRewardEvent.RedeemerName);

                if (ViewerStore.IsBanned(customRewardEvent.RedeemerId, customRewardEvent.RedeemerLogin, customRewardEvent.RedeemerName))
                    throw new RedeemException($"{customRewardEvent.RedeemerName} is banned", ExceptionType.Warning);

                // Every check and helper below dereferences Player.m_localPlayer, which is null
                // while dead/respawning/loading - refund instead of letting that NRE get swallowed
                // by Update() and leave the redeem neither fulfilled nor refunded.
                if (Player.m_localPlayer == null)
                {
                    customRewardEvent.RejectReason = "the streamer isn't in the world right now!";
                    throw new RedeemException("No local player", ExceptionType.Warning);
                }

                // The same check as the game's disconnect icon: the server hasn't answered for 5 seconds. It can still
                // come back, so the rewards stay on Twitch until the game drops the connection (TwitchAuth.OnDestroy).
                // Clients only: a host has no server to lose.
                if (ZNet.instance != null && !ZNet.instance.IsServer() && ZNet.instance.HasBadConnection())
                {
                    customRewardEvent.RejectReason = "the streamer has lost connection to the game server!";
                    throw new RedeemException("No answer from the game server", ExceptionType.Warning);
                }

                if (!redeem.ignoreWard && TwitchSafeZone.IsLocalPlayerInSafeZone())
                {
                    customRewardEvent.RejectReason = "the streamer is inside a Twitch safe zone!";
                    throw new RedeemException("Player is in safe zone", ExceptionType.Warning);
                }

                if (ProfileSettingsHelper.Current.rejectWhenPaused && MenuStateHelper.IsInMenu())
                {
                    customRewardEvent.RejectReason = "either the game is currently paused or the streamer is busy in the menu!";
                    throw new RedeemException("Game is paused or menu is visible", ExceptionType.Warning);
                }

                if (ProfileSettingsHelper.Current.rejectWhenSleeping && Player.m_localPlayer.IsSleeping())
                {
                    customRewardEvent.RejectReason = "the streamer is currently sleeping and can't react!";
                    throw new RedeemException("Player is sleeping", ExceptionType.Warning);
                }

                if (ProfileSettingsHelper.Current.rejectWhenTeleporting && Player.m_localPlayer.IsTeleporting())
                {
                    customRewardEvent.RejectReason = "the streamer is currently teleporting and can't react!";
                    throw new RedeemException("Player is teleporting", ExceptionType.Warning);
                }

                if (Player.m_localPlayer.InInterior())
                {
                    if (redeem.type == RedeemType.TerrainEdit || RedeemType.SpawnAbilityFamily.Contains(redeem.type))
                    {
                        customRewardEvent.RejectReason = "the streamer is inside a dungeon and this redeem is not allowed in dungeons!";
                        throw new RedeemException("Player is in dungeon and redeem is not allowed", ExceptionType.Warning);
                    }
                }

                // Set by a redeem that isn't done yet at the end of this method: it can still be refunded, and finishes
                // itself. Finishing it here would mark it Fulfilled on Twitch before that refund could happen.
                bool finishesLater = false;

                if (redeem.type == RedeemType.SpawnCreature)
                    CreatureHelper.HandleSpawnCreatureRedeem(redeem, customRewardEvent, m_chat);

                if (RedeemType.SpawnAbilityFamily.Contains(redeem.type))
                {
                    if (redeem.spawnAbilityData == null)
                        throw new RedeemException("Could not find data for SpawnAbility", ExceptionType.Error);

                    SpawnAbilityHelper.SpawnAbility(redeem.type, redeem.spawnAbilityData, customRewardEvent, this, redeem.ignoreWard);
                }

                if (redeem.type == RedeemType.Detonate)
                {
                    if (redeem.detonateData == null)
                    {
                        throw new RedeemException("Could not find data for detonate", ExceptionType.Error);
                    }

                    // Finished or refunded by its queue (GetQueue).
                    finishesLater = true;
                    DetonateHelper.Enqueue(this, redeem, customRewardEvent);
                }

                if (redeem.type == RedeemType.Flashbang)
                {
                    if (redeem.flashbangData == null)
                    {
                        throw new RedeemException("Could not find data for flashbang", ExceptionType.Error);
                    }

                    // Finished or refunded by its queue (GetQueue).
                    finishesLater = true;
                    FlashBangHelper.Enqueue(this, redeem, customRewardEvent);
                }

                if (redeem.type == RedeemType.Mist)
                {
                    if (redeem.mistData == null)
                        throw new RedeemException("could not find data for Mist", ExceptionType.Error);

                    MistHelper.SpawnMist(redeem.mistData, customRewardEvent);
                }

                if (redeem.type == RedeemType.StatusEffect)
                {
                    if (redeem.statusEffectData == null)
                        throw new RedeemException("Could not find data for StatusEffect", ExceptionType.Error);

                    StatusEffectHelper.Apply(redeem.statusEffectData, customRewardEvent);
                }

                if (redeem.type == RedeemType.SurpriseChest)
                {
                    if (redeem.chestData == null)
                    {
                        throw new RedeemException("Could not find chest data for SurpriseChest", ExceptionType.Error);
                    }

                    // Before the announcement, so a chest that can't come isn't announced. SpawnSurpriseChestWithDelay
                    // checks again when the chest is about to spawn.
                    CheckChestCanSpawn(redeem, customRewardEvent);

                    GameObject chestPrefab = WizshBoneTwitchIntegration.Instance.prefabs.ChestIron;

                    if (redeem.chestData.type == ChestType.Gold)
                        chestPrefab = WizshBoneTwitchIntegration.Instance.prefabs.ChestGold;

                    if (redeem.chestData.announceMessage != null)
                        Player.m_localPlayer.Message(MessageHud.MessageType.Center, MessageHelper.ParseVariables("{{user}}", customRewardEvent.RedeemerName, redeem.chestData.announceMessage));

                    // Checks the safe zone and the loot again after a delay, and finishes or refunds itself then.
                    finishesLater = true;
                    StartCoroutine(SpawnSurpriseChestWithDelay(chestPrefab, redeem, customRewardEvent));
                }

                if (redeem.type == RedeemType.TerrainEdit)
                {
                    if (redeem.terrainEditData == null)
                    {
                        throw new RedeemException("Could not find terrain edit data for TerrainEdit", ExceptionType.Error);
                    }

                    TerrainEditHelper.ApplyTerrainEdit(redeem.terrainEditData, customRewardEvent, redeem.ignoreWard);
                }

                if (redeem.type == RedeemType.TimeStop)
                {
                    if (redeem.timeStopData == null)
                        throw new RedeemException("Could not find data for TimeStop", ExceptionType.Error);

                    TimeStopHelper.Apply(redeem.timeStopData, customRewardEvent);
                }

                if (redeem.type == RedeemType.Weather)
                {
                    if (redeem.weatherData == null)
                        throw new RedeemException("could not find data for Weather", ExceptionType.Error);

                    WeatherHelper.SpawnWeather(redeem.weatherData, customRewardEvent);
                }

                if (!finishesLater)
                    FinishRedeem(customRewardEvent, redeem);
            }
            catch (RedeemException e)
            {
                HandleRedeemException(e, customRewardEvent);
            }
            catch (Exception e)
            {
                HandleUnexpectedRedeemError(e, customRewardEvent);
            }
        }

        // An error the redeem's own checks didn't expect (a bug, a missing game object): refunded like a redeem that
        // couldn't be carried out, instead of being left unresolved in the history.
        private void HandleUnexpectedRedeemError(Exception e, CustomRewardEvent customRewardEvent)
        {
            if (string.IsNullOrEmpty(customRewardEvent.RejectReason))
                customRewardEvent.RejectReason = "something went wrong!";

            HandleRedeemException(new RedeemException(e.ToString(), ExceptionType.Error), customRewardEvent);
        }

        /// <summary>
        /// The point where a redeem counts as carried out: counts it on the leaderboard, then
        /// auto-resolves it if that's enabled. Reached once every check has passed - a manual
        /// refund afterwards doesn't undo the leaderboard entry.
        /// </summary>
        private void FinishRedeem(CustomRewardEvent customRewardEvent, RedeemData redeem)
        {
            LeaderboardHelper.RecordRedeem(customRewardEvent, redeem);

            if (ProfileSettingsHelper.Current.autoResolveRedeems)
            {
                if (Player.m_localPlayer != null)
                    Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft, $"{customRewardEvent.CustomRewardTitle} fullfilled");

                // The status follows once Twitch has accepted it; a test redeem has nothing on Twitch and is set at once.
                _ = ResolveWithRetryAsync(customRewardEvent, CustomRewardRedemptionState.Fulfilled);
            }
        }

        private void HandleRedeemException(RedeemException e, CustomRewardEvent customRewardEvent)
        {
            PerformanceRecorder.OnRedeemRejected(customRewardEvent.CustomRewardTitle, e.Message);

            if (e.type == ExceptionType.Error)
                Jotunn.Logger.LogError("Something went wrong while handling the redeem: " + e);
            else
                Jotunn.Logger.LogWarning("Could not complete redeem: " + e.Message);

            if (Player.m_localPlayer != null)
                Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft, $"{customRewardEvent.CustomRewardTitle} canceled");

            // The refund; the status follows once Twitch has accepted it (see FinishRedeem).
            _ = RefundAsync(customRewardEvent);
        }

        // Refunds the redemption, and only then tells the viewer, in one message: chat must not say "refunded" before
        // Twitch has done it. The viewer is only told when the redeem set a RejectReason; a rejection without one (a
        // banned viewer) stays silent in chat as before. Never throws.
        private async Task RefundAsync(CustomRewardEvent entry)
        {
            try
            {
                await ResolveWithRetryAsync(entry, CustomRewardRedemptionState.Canceled);

                // The status is the one Twitch has: when the redemption was completed elsewhere instead, it says so.
                if (string.IsNullOrEmpty(entry.RejectReason))
                    return;

                string redeem = $"Your redeem {entry.CustomRewardTitle} of {entry.CustomRewardCost} points";

                if (entry.Status == CustomRewardRedemptionState.Canceled)
                    m_chat.Send($"Sorry @{entry.RedeemerName}, {entry.RejectReason} {redeem} has been refunded!");
                else if (entry.Status == CustomRewardRedemptionState.Unfulfilled)
                    m_chat.Send($"Sorry @{entry.RedeemerName}, {entry.RejectReason} {redeem} could not be refunded automatically. The streamer will refund it by hand.");

                // Fulfilled: completed in the history, on twitch.tv, or by Twitch when the reward was removed, while the
                // refund was underway. Nothing to tell.
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not tell the viewer about the refund of '{entry.CustomRewardTitle}': {e.Message}");
            }
        }

        // For the resolves the game starts by itself (auto-resolve, the refund of a redeem it rejected): when Twitch does
        // not accept the first try, one more follows a few seconds later, which covers a short hiccup. The streamer's own
        // button presses are not retried. Never throws.
        private async Task ResolveWithRetryAsync(CustomRewardEvent entry, CustomRewardRedemptionState state)
        {
            if (await ResolveAsync(entry, state, toastOnFailure: false, willRetry: true))
                return;

            await Task.Delay(ResolveRetryDelayMilliseconds);

            // Resolved another way in the meantime (a button in the history).
            if (entry.Status == CustomRewardRedemptionState.Unfulfilled)
                await ResolveAsync(entry, state);
        }

        /// <summary>
        /// Completes (Fulfilled) or refunds (Canceled) a redemption on Twitch, and sets its status in the history
        /// once Twitch has accepted that. When Twitch does not, the redemption stays unfulfilled in the history so
        /// it can be completed or refunded again; the viewer keeps waiting, which beats showing a refund that never
        /// happened. When it was not waiting on Twitch anymore, the history gets the status Twitch has. Returns whether
        /// the redemption is no longer waiting: with the state asked for, or the one it got elsewhere. A test redeem
        /// exists only here: it is set at once, without a request. With <paramref name="willRetry"/> a failure is only
        /// logged: the caller tries again, so the redemption is not marked as failed and no message is shown for this
        /// attempt.
        /// </summary>
        public async Task<bool> ResolveAsync(CustomRewardEvent entry, CustomRewardRedemptionState state, bool toastOnFailure = true, bool willRetry = false)
        {
            if (entry.IsTest)
            {
                m_redeemHistory.ApplyStatus(entry, state);
                return true;
            }

            // Already being resolved by another button or the bulk queue.
            if (entry.IsResolving)
                return false;

            entry.IsResolving = true;

            string verb = state == CustomRewardRedemptionState.Fulfilled ? "complete" : "refund";

            try
            {
                string broadcasterId = string.IsNullOrEmpty(entry.BroadcasterId) ? m_auth?.m_userInfo?.channelId : entry.BroadcasterId;

                if (string.IsNullOrEmpty(entry.RedemptionId) || string.IsNullOrEmpty(entry.CustomRewardId))
                    return ResolveFailed(entry, verb, "it has no redemption or reward id", toastOnFailure, willRetry);

                if (!IsLoggedIn || string.IsNullOrEmpty(broadcasterId))
                    return ResolveFailed(entry, verb, "not logged in to Twitch", toastOnFailure, willRetry);

                TwitchHelixClient.Response response = await TwitchRedemptionClient.ResolveAsync(broadcasterId, entry, state);

                if (response.IsSuccess)
                {
                    ResolveDone(entry, state);
                    return true;
                }

                // Twitch answers 404 when the redemption is not waiting anymore (already handled on twitch.tv) or its
                // reward is gone: it is looked up to find out which. Any other answer (a 400 is a request Twitch cannot
                // read) is a failure.
                if (response.Status == 404)
                    return await ResolveFromTwitchAsync(entry, broadcasterId, verb, response, toastOnFailure, willRetry);

                return ResolveFailed(entry, verb, response.ToString(), toastOnFailure, willRetry);
            }
            catch (Exception e)
            {
                return ResolveFailed(entry, verb, e.Message, toastOnFailure, willRetry);
            }
            finally
            {
                entry.IsResolving = false;
            }
        }

        // A complete or refund got 404: the redemption is not waiting on Twitch anymore. Takes the status Twitch has.
        private async Task<bool> ResolveFromTwitchAsync(CustomRewardEvent entry, string broadcasterId, string verb,
            TwitchHelixClient.Response notFound, bool toastOnFailure, bool willRetry)
        {
            CustomRewardRedemptionState onTwitch = CustomRewardRedemptionState.Unknown;
            TwitchRedemptionClient.LookupResult lookup = await TwitchRedemptionClient.GetAsync(
                broadcasterId, entry.CustomRewardId, entry.RedemptionId, status => onTwitch = status);

            if (lookup == TwitchRedemptionClient.LookupResult.RewardGone)
            {
                Jotunn.Logger.LogWarning($"[WBTI] The reward of '{entry.CustomRewardTitle}' is gone; Twitch has marked its waiting redemptions completed.");
                ResolveDone(entry, CustomRewardRedemptionState.Fulfilled);
                return true;
            }

            if (lookup == TwitchRedemptionClient.LookupResult.Found && RedeemHistory.IsResolved(onTwitch))
            {
                Jotunn.Logger.LogWarning($"[WBTI] '{entry.CustomRewardTitle}' was already {(onTwitch == CustomRewardRedemptionState.Fulfilled ? "completed" : "refunded")} on Twitch, so the {verb} was not needed.");
                ResolveDone(entry, onTwitch);
                return true;
            }

            return ResolveFailed(entry, verb, $"{notFound}, and its state on Twitch could not be read", toastOnFailure, willRetry);
        }

        private void ResolveDone(CustomRewardEvent entry, CustomRewardRedemptionState state)
        {
            m_redeemHistory.ApplyStatus(entry, state);
        }

        private bool ResolveFailed(CustomRewardEvent entry, string verb, string reason, bool toastOnFailure, bool willRetry)
        {
            Jotunn.Logger.LogWarning($"[WBTI] Twitch did not {verb} '{entry.CustomRewardTitle}': {reason}");

            if (willRetry)
                return false;

            entry.ResolveFailed = true;

            if (toastOnFailure)
                ToastNotifications.Show($"Could not {verb} '{entry.CustomRewardTitle}'. It stays in the history; try again.", ToastType.Warning);

            return false;
        }

        private void OnEventSubResubscribed(DateTime lostSinceUtc)
        {
            _ = CatchUpAsync(lostSinceUtc);
        }

        // Twitch ended the redemption subscription or refused it for this login, and it is not retried: the rewards are
        // live on Twitch but nothing arrives, which the streamer has to hear about.
        private void OnEventSubStopped(string reason)
        {
            string message = $"{reason} Redeems are not received until you log in to Twitch again.";

            ToastNotifications.Show(message, ToastType.Error);

            if (Player.m_localPlayer != null)
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, message);
        }

        // Reads the redemptions waiting on these rewards into the history, for the rewards not read yet this login. They are
        // only shown, never run: a redemption from before this login (left on a reward that survived a crash) is for
        // the streamer to complete or refund. Never throws.
        private async Task ReadQueueAsync(List<string> rewardIds)
        {
            try
            {
                string broadcasterId = m_auth?.m_userInfo?.channelId;

                if (string.IsNullOrEmpty(broadcasterId))
                    return;

                int generation = m_redeemHistory.Generation;
                int failedLookups = 0;

                foreach (string rewardId in rewardIds)
                {
                    // Taken before the read, so a second read that starts meanwhile doesn't read it again.
                    if (!m_queueReadRewardIds.Add(rewardId))
                        continue;

                    List<CustomRewardEvent> waiting = await TwitchRedemptionClient.ListUnfulfilledAsync(broadcasterId, rewardId);

                    // The login ended while the read was out: this belongs to a login that is over.
                    if (generation != m_redeemHistory.Generation)
                        return;

                    if (waiting == null)
                    {
                        // Read again with the next one.
                        m_queueReadRewardIds.Remove(rewardId);
                        failedLookups++;
                        continue;
                    }

                    foreach (CustomRewardEvent redemption in waiting)
                        AddToHistory(redemption);
                }

                if (failedLookups > 0)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] The waiting redeems of {failedLookups} rewards could not be read from Twitch; they are read again after the next update of the redeems.");
                    ToastNotifications.Show("Some redeems waiting on Twitch could not be read into the history - check the log.", ToastType.Warning);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not read the waiting redeems from Twitch: {e.Message}");
            }
        }

        // The connection for redemptions was lost and is back: redemptions made in between were not delivered. Reads
        // every redemption still waiting on our rewards into the history, and hands the ones made since the loss to the
        // normal flow, to be run. Only runs after a loss (also one before the first subscription), never for a login that
        // went straight through, and never runs anything from before this login, so redemptions from before this
        // session are not replayed (they are only shown).
        private async Task CatchUpAsync(DateTime lostSinceUtc)
        {
            try
            {
                string broadcasterId = m_auth?.m_userInfo?.channelId;

                if (string.IsNullOrEmpty(broadcasterId))
                    return;

                DateTime from = lostSinceUtc.AddSeconds(-CatchUpMarginSeconds);
                List<KeyValuePair<DateTime, CustomRewardEvent>> missed = new List<KeyValuePair<DateTime, CustomRewardEvent>>();
                int failedLookups = 0;
                int session = m_eventSub.Session;
                int generation = m_redeemHistory.Generation;

                foreach (string rewardId in new HashSet<string>(m_rewardIds.Values))
                {
                    List<CustomRewardEvent> waiting = await TwitchRedemptionClient.ListUnfulfilledAsync(broadcasterId, rewardId);

                    // Logged out (and maybe in again) while the lookups were out: this belongs to a login that is over. Or
                    // Twitch stopped the redemptions meanwhile: they are not received any more this login.
                    if (!m_eventSub.RedemptionsActive || m_eventSub.Session != session || m_redeemHistory.Generation != generation)
                        return;

                    if (waiting == null)
                    {
                        failedLookups++;
                        continue;
                    }

                    m_queueReadRewardIds.Add(rewardId);

                    foreach (CustomRewardEvent redemption in waiting)
                    {
                        if (CustomRewardEventParser.TryParseRedeemedAt(redemption.RedeemedAt, out DateTime madeAt))
                        {
                            // From before the loss: delivered then, or from before this login. Shown, not run.
                            if (madeAt < from)
                            {
                                AddToHistory(redemption);
                                continue;
                            }
                        }
                        else
                        {
                            // Cannot be dated: counted as missed, since a viewer who lost points costs more than a replay.
                            madeAt = DateTime.UtcNow;
                        }

                        missed.Add(new KeyValuePair<DateTime, CustomRewardEvent>(madeAt, redemption));
                    }
                }

                missed.Sort((a, b) => a.Key.CompareTo(b.Key));

                int added = 0;

                // An accepted one goes into the history when it is handled; one that was already delivered is in it already,
                // and only gets its status brought up to date.
                foreach (KeyValuePair<DateTime, CustomRewardEvent> redemption in missed)
                {
                    if (m_eventSub.Enqueue(redemption.Value))
                        added++;
                    else
                        AddToHistory(redemption.Value);
                }

                Jotunn.Logger.LogWarning($"[WBTI] Redemptions made while the connection was down: {added}"
                    + (failedLookups > 0 ? $" ({failedLookups} rewards could not be looked up)." : "."));

                if (failedLookups > 0)
                    ToastNotifications.Show("Some redeems made while the connection was down could not be looked up and may have been missed.", ToastType.Warning);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not look up the redemptions missed while the connection was down: {e.Message}");
            }
        }

        public bool IsPlayerInSafeZone(CustomRewardEvent customRewardEvent, bool ignoreWard = false)
        {
            if (!ignoreWard && TwitchSafeZone.IsLocalPlayerInSafeZone())
            {
                customRewardEvent.RejectReason = "the streamer is inside a Twitch safe zone!";
                HandleRedeemException(new RedeemException("Player is in safe zone", ExceptionType.Warning), customRewardEvent);
                return true;
            }

            return false;
        }

        // Throws (and so refunds) when a surprise chest can't come right now. Checked before the announcement, so a
        // chest that won't come isn't announced, and again when the chest is about to spawn.
        private static void CheckChestCanSpawn(RedeemData redeem, CustomRewardEvent customRewardEvent)
        {
            // Null from the moment the game removes the dead player (10 seconds after the death) until the respawn.
            // Before that the chest still spawns, like every other redeem.
            if (Player.m_localPlayer == null)
            {
                customRewardEvent.RejectReason = "the streamer is not alive at the moment!";
                throw new RedeemException("Player is not alive", ExceptionType.Warning);
            }

            // The conditions, the dungeon and safe zone filters and the Max spawned limits can leave nothing for the chest to spawn.
            if (!SurpriseChestHelper.HasEligibleLoot(redeem.chestData, redeem.ignoreWard))
            {
                customRewardEvent.RejectReason = "the surprise chest has nothing it can spawn right now!";
                throw new RedeemException("Surprise chest has no eligible loot", ExceptionType.Warning);
            }
        }

        public IEnumerator SpawnSurpriseChestWithDelay(GameObject prefab, RedeemData redeem, CustomRewardEvent customRewardEvent)
        {
            yield return new WaitForSeconds(3f);

            if (IsPlayerInSafeZone(customRewardEvent, redeem.ignoreWard))
                yield break;

            // Same last-chance cancel/refund as the safe-zone check above, while the redeem isn't fulfilled yet.
            try
            {
                CheckChestCanSpawn(redeem, customRewardEvent);
                SurpriseChestHelper.SpawnSupriseChest(prefab, redeem.chestData, customRewardEvent, redeem.ignoreWard);
                FinishRedeem(customRewardEvent, redeem);
            }
            catch (RedeemException e)
            {
                HandleRedeemException(e, customRewardEvent);
            }
            catch (Exception e)
            {
                HandleUnexpectedRedeemError(e, customRewardEvent);
            }
        }

        /// <summary>
        /// Whether a redeem is sent to Twitch, enabled. Ones their conditions don't allow right now are left off
        /// entirely (and removed if they were there), since even a hidden reward takes one of the channel's
        /// <see cref="TwitchRewardLimitHelper.MaxRewards"/> slots. So are disabled redeems, except that their reward can
        /// be kept on Twitch, disabled, while there is room (<see cref="CanKeepDisabled"/>).
        /// </summary>
        private static bool IsPushedToTwitch(RedeemData redeem, string assumeCondition = null)
        {
            return SlotForecastHelper.CountsForSlots(redeem,
                id => (assumeCondition != null && string.Equals(id, assumeCondition, StringComparison.OrdinalIgnoreCase)) || ProgressionHelper.IsMet(id));
        }

        // Whether this redeem's reward is kept on Twitch, disabled: recorded by KeepDisabled, still disabled in the
        // profile, and its reward is known to be on Twitch.
        private bool IsKeptDisabled(RedeemData redeem)
        {
            return redeem.type != RedeemType.Undefined
                && !redeem.enabled
                && m_keptDisabled.ContainsKey(redeem.id ?? "")
                && m_rewardIds.ContainsKey(redeem.id ?? "");
        }

        /// <summary>
        /// How many disabled redeems have their reward kept on Twitch, hidden. They take a slot now, but give it up as
        /// soon as a sync needs it, so they are not in <see cref="CountPushedRedeems"/>.
        /// </summary>
        public int CountKeptDisabled()
        {
            return GetRedeemList().Count(IsKeptDisabled);
        }

        /// <summary>
        /// How many Twitch slots the active profile needs right now: its enabled redeems. Rewards kept disabled are left
        /// out (<see cref="CountKeptDisabled"/>): they make room when it is needed.
        /// </summary>
        public int CountPushedRedeems()
        {
            return GetRedeemList().Count(r => IsPushedToTwitch(r));
        }

        /// <summary>
        /// The Twitch slots the active profile would need at each condition this player hasn't reached yet
        /// (<see cref="SlotForecastHelper.Forecast"/>). Rewards kept disabled are left out, as in
        /// <see cref="CountPushedRedeems"/>. Empty while the conditions can't be checked (no world, no local player).
        /// </summary>
        public List<SlotForecastRow> GetSlotForecast()
        {
            if (ZoneSystem.instance == null || !ProgressionHelper.IsReady)
                return new List<SlotForecastRow>();

            return SlotForecastHelper.Forecast(GetRedeemList(), ProgressionHelper.GetMetConditions().Contains);
        }

        /// <summary>
        /// Whether disabling <paramref name="redeem"/> can keep its reward on Twitch, disabled, instead of deleting it:
        /// it has a reward there, and the enabled redeems, the rewards kept disabled, this one and the channel's other
        /// rewards still fit under <see cref="TwitchRewardLimitHelper.MaxRewards"/> after the worst of the conditions
        /// this player hasn't reached yet. False when that can't be told (logged out, redeems off, the channel's other
        /// rewards unknown, no world, the conditions can't be checked): the reward is then deleted as before, after the
        /// pending warning.
        /// </summary>
        public bool CanKeepDisabled(RedeemData redeem)
        {
            if (!IsLoggedIn || !m_enabled || !redeem.enabled || ZoneSystem.instance == null || !ProgressionHelper.IsReady)
                return false;

            if (!m_rewardIds.ContainsKey(redeem.id ?? "") || !OtherChannelRewards.HasValue)
                return false;

            // This redeem no longer counts as enabled once it is disabled; it takes a slot as a kept one instead (the +1).
            int worstEnabled = GetRedeemList().Count(r => r != redeem && IsPushedToTwitch(r));

            foreach (ProgressionCondition condition in ProgressionConditions.All)
            {
                if (ProgressionHelper.IsMet(condition.Id))
                    continue;

                worstEnabled = Math.Max(worstEnabled, GetRedeemList().Count(r => r != redeem && IsPushedToTwitch(r, condition.Id)));
            }

            return worstEnabled + CountKeptDisabled() + 1 + OtherChannelRewards.Value <= TwitchRewardLimitHelper.MaxRewards;
        }

        /// <summary>
        /// Keeps <paramref name="redeem"/>'s reward on Twitch, disabled, once it is disabled in the profile. Call it right
        /// before disabling it, after <see cref="CanKeepDisabled"/> said yes; the next sync makes the change on Twitch.
        /// </summary>
        public void KeepDisabled(RedeemData redeem)
        {
            if (!string.IsNullOrEmpty(redeem.id))
                m_keptDisabled[redeem.id] = DateTime.UtcNow;
        }

        /// <summary>
        /// Stops keeping <paramref name="redeem"/>'s reward on Twitch: call it when the redeem is enabled again, or
        /// disabled without <see cref="KeepDisabled"/>, so a mark from an earlier disable can't outlive the change until
        /// the next sync gets to it.
        /// </summary>
        public void ForgetKeptDisabled(RedeemData redeem)
        {
            if (!string.IsNullOrEmpty(redeem.id))
                m_keptDisabled.Remove(redeem.id);
        }

        /// <summary>
        /// True while the last push was skipped because the redeems plus the channel's other rewards don't fit
        /// under Twitch's limit. Nothing was changed on Twitch then. <see cref="RetryPush"/> tries again.
        /// </summary>
        public bool PushBlockedByLimit { get; private set; }

        /// <summary>Pushes again, e.g. after freeing up slots on twitch.tv. Does nothing unless redeems are on.</summary>
        public void RetryPush()
        {
            if (!IsLoggedIn || !m_enabled)
                return;

            SetRewards();
        }

        private void SetPushBlocked(bool blocked)
        {
            if (PushBlockedByLimit == blocked)
                return;

            PushBlockedByLimit = blocked;

            // Stays on screen until the redeems fit again (a successful Retry, or redeems switched off).
            StatusMessages.SetRedeemsOverLimit(blocked);
            ChannelRewardCountsChanged?.Invoke();
        }

        /// <summary>
        /// Asks for the rewards on Twitch to be made to match the profile as it is by the time the worker gets to
        /// it. Returns at once; asking again while a sync is running makes it stop early and start over.
        /// </summary>
        public void SetRewards()
        {
            m_syncRequested = true;
            m_passCancel?.Cancel();
            EnsureWorker();
        }

        /// <summary>
        /// <see cref="SetRewards"/> once no further call has come in for <see cref="SyncDelaySeconds"/> - for a value that
        /// is typed letter by letter. Does nothing when redeems are off or the login is gone by then.
        /// </summary>
        public void SetRewardsSoon()
        {
            if (m_delayedSync != null)
                StopCoroutine(m_delayedSync);

            m_delayedSync = StartCoroutine(SetRewardsAfterDelay());
        }

        private IEnumerator SetRewardsAfterDelay()
        {
            yield return new WaitForSecondsRealtime(SyncDelaySeconds);

            m_delayedSync = null;

            if (IsLoggedIn && m_enabled)
                SetRewards();
        }

        private void EnsureWorker()
        {
            if (m_workerRunning)
                return;

            m_workerRunning = true;
            _ = RunWorkerAsync();
        }

        // Runs until nothing is left to do. A clear always goes before a sync that was asked for after it.
        private async Task RunWorkerAsync()
        {
            bool stopped = false;

            try
            {
                while (m_clearRequest != null || m_syncRequested)
                {
                    if (m_clearRequest != null)
                    {
                        ClearRequest request = m_clearRequest;
                        m_clearRequest = null;
                        bool removed = await ClearOnTwitchAsync(request);

                        // The removed rewards no longer have a redeem to be linked to. Only the worker changes this map,
                        // in its own turn: a sync that was still finishing when the clear was asked for wrote its rewards
                        // into it, and they were still on Twitch until now. A reward that could not be removed keeps its
                        // link, so a redemption on it is still matched to its redeem, also after a rename.
                        if (removed)
                        {
                            m_rewardIds.Clear();
                            m_keptDisabled.Clear();
                        }
                        else
                            RemoveRewardLinks(request.DeletedRewardIds);

                        foreach (string rewardId in request.DeletedRewardIds)
                            m_redeemHistory.MarkRewardRemoved(rewardId);

                        request.Done.TrySetResult(removed);
                        continue;
                    }

                    m_syncRequested = false;

                    // Redeems may have been switched off, or the login lost, since the sync was asked for.
                    if (!m_enabled || !IsLoggedIn)
                        continue;

                    // Without a local player (dead, loading) the conditions can't be checked: a sync now would take off
                    // every redeem a material allows. The spawn asks for the sync again (ProgressionHelper.Changed).
                    if (!ProgressionHelper.IsReady)
                        continue;

                    PassOutcome outcome = await SyncPassAsync();

                    if (outcome == PassOutcome.Done)
                        m_enableUnconfirmed = false;
                    else if (outcome == PassOutcome.Failed)
                        FailUnconfirmedEnable();   // its clear is picked up by this loop
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] The Twitch reward worker stopped: {e}");
                stopped = true;
            }
            finally
            {
                m_workerRunning = false;
            }

            if (stopped)
            {
                ToastNotifications.Show("Updating the redeems on Twitch stopped - check the log.", ToastType.Error);

                // After m_workerRunning is reset, so the clear this starts gets a worker of its own.
                FailUnconfirmedEnable();
            }
        }

        // Switches redeems off again after a failed pass, when they were switched on and no pass has put them on Twitch
        // yet. Goes through the normal switch-off, so whatever the pass did create is removed from Twitch again.
        private void FailUnconfirmedEnable()
        {
            if (!m_enableUnconfirmed || !m_enabled)
                return;

            SetEnableRedeems(false);
            ToastNotifications.Show("Redeems were not enabled: putting them on Twitch failed. Enable them again to retry.", ToastType.Error);
        }

        // One toast per redeem Twitch rejected (error) or the sync skipped (warning). Past MaxProblemToasts the rest only
        // go to Messages, with one toast pointing there, so a pass where every request fails doesn't stack one per redeem.
        private static void ShowRewardProblems(TwitchRewardSync.Result result)
        {
            List<KeyValuePair<string, ToastType>> messages = new List<KeyValuePair<string, ToastType>>();

            foreach (TwitchRewardSync.Problem problem in result.Failures)
                messages.Add(new KeyValuePair<string, ToastType>(
                    $"Twitch rejected the {problem.Action} of '{problem.Title}': {problem.Reason}", ToastType.Error));

            foreach (TwitchRewardSync.Problem problem in result.SkippedRedeems)
                messages.Add(new KeyValuePair<string, ToastType>(
                    problem.Title.Length == 0
                        ? $"A redeem was not sent to Twitch: {problem.Reason}."
                        : $"'{problem.Title}' was not sent to Twitch: {problem.Reason}.",
                    ToastType.Warning));

            for (int i = 0; i < messages.Count; i++)
            {
                if (i < MaxProblemToasts)
                    ToastNotifications.Show(messages[i].Key, messages[i].Value);
                else
                    MessageLog.AddToast(messages[i].Key, messages[i].Value);
            }

            int hidden = messages.Count - MaxProblemToasts;

            if (hidden > 0)
                ToastNotifications.Show($"...and {hidden} more problem(s) with your redeems - see Messages.", ToastType.Error);
        }

        // The rewards the profile wants on Twitch right now.
        private List<TwitchRewardSync.Desired> BuildWanted()
        {
            List<RedeemData> redeems = GetRedeemList();

            redeems.RemoveAll(item => item.type == RedeemType.Undefined);

            List<TwitchRewardSync.Desired> wanted = new List<TwitchRewardSync.Desired>();

            foreach (RedeemData redeem in redeems)
            {
                if (IsPushedToTwitch(redeem))
                    wanted.Add(BuildDesired(redeem, enabled: true));
            }

            // Kept disabled ones after the enabled ones: when two titles clash, the sync keeps the first. An entry that
            // no longer applies (enabled again, gone from the profile, its reward no longer known) is dropped here.
            List<string> keptIds = new List<string>(m_keptDisabled.Keys);

            foreach (string redeemId in keptIds)
            {
                RedeemData redeem = redeems.Find(r => r.id == redeemId);

                if (redeem == null || !IsKeptDisabled(redeem))
                {
                    m_keptDisabled.Remove(redeemId);
                    continue;
                }

                wanted.Add(BuildDesired(redeem, enabled: false));
            }

            return wanted;
        }

        private static TwitchRewardSync.Desired BuildDesired(RedeemData redeem, bool enabled)
        {
            return new TwitchRewardSync.Desired
            {
                RedeemId = redeem.id,

                // The Twitch-facing (prefixed) title - RedeemData.title itself is stored
                // prefix-free, see RedeemManager.GetFullTitle.
                Title = RedeemManager.GetFullTitle(redeem),
                Prompt = redeem.description,
                Cost = ApplyDiscount(redeem.points),
                BackgroundColor = redeem.backgroundColor,
                UserInput = redeem.userInput,
                MaxPerStream = redeem.maxPerStream,
                MaxPerUserPerStream = redeem.maxPerUserPerStream,
                // Capped here too (not just in the wizard) so a hand-edited profile.yaml can't
                // send Twitch a cooldown it rejects.
                CooldownSeconds = CooldownHelper.ClampSeconds(redeem.cooldown),
                Enabled = enabled,
            };
        }

        // Takes kept disabled rewards out of wanted (so the sync deletes them) until everything fits under Twitch's limit:
        // the ones with nothing waiting first, then the ones disabled longest ago. With the channel's other rewards
        // unknown (others null) every kept one goes, the same rule as CanKeepDisabled: whether their slots are needed
        // can't be told then. Their m_keptDisabled entries stay: a sync that stops before the delete (cancelled, or
        // our rewards could not be read) leaves the reward on Twitch, and the next pass decides again. Once a finished
        // sync has deleted it, its link is gone from m_rewardIds and BuildWanted drops the entry.
        private void DropKeptDisabledOverLimit(List<TwitchRewardSync.Desired> wanted, int? others)
        {
            List<TwitchRewardSync.Desired> kept = wanted.FindAll(d => !d.Enabled);
            int over = others.HasValue
                ? wanted.Count + others.Value - TwitchRewardLimitHelper.MaxRewards
                : kept.Count;

            if (over <= 0 || kept.Count == 0)
                return;

            List<KeptDisabledRewardHelper.KeptReward> candidates = new List<KeptDisabledRewardHelper.KeptReward>();

            foreach (TwitchRewardSync.Desired d in kept)
            {
                m_rewardIds.TryGetValue(d.RedeemId ?? "", out string rewardId);
                m_keptDisabled.TryGetValue(d.RedeemId ?? "", out DateTime disabledAt);

                candidates.Add(new KeptDisabledRewardHelper.KeptReward
                {
                    RedeemId = d.RedeemId,
                    DisabledAt = disabledAt,
                    HasPending = rewardId != null && m_redeemHistory.Exists(e => e.CustomRewardId == rewardId && e.Status == CustomRewardRedemptionState.Unfulfilled),
                });
            }

            foreach (string redeemId in KeptDisabledRewardHelper.PickToDrop(candidates, over))
            {
                wanted.RemoveAll(d => !d.Enabled && d.RedeemId == redeemId);
                Jotunn.Logger.LogWarning(others.HasValue
                    ? $"[WBTI] A disabled redeem's reward is to be removed from Twitch to make room: {redeemId}."
                    : $"[WBTI] A disabled redeem's reward is to be removed from Twitch, the channel's other rewards could not be read: {redeemId}.");
            }
        }

        /// <summary>
        /// One sync: makes the rewards on Twitch match the profile, after checking they fit next to the
        /// channel's other rewards. It is skipped (with an error toast) when it would go over Twitch's
        /// limit; if the lookup itself fails it goes ahead, and a rejection from Twitch is reported
        /// instead of silently lost.
        /// </summary>
        private async Task<PassOutcome> SyncPassAsync()
        {
            CancellationTokenSource cancelSource = new CancellationTokenSource();
            m_passCancel = cancelSource;
            CancellationToken cancel = cancelSource.Token;

            try
            {
                List<TwitchRewardSync.Desired> wanted = BuildWanted();

                // Our rewards as the lookup read them, handed to the sync so it doesn't read them a second time.
                TwitchRewardLimitHelper.ChannelRewardCounts counts = await LookupChannelRewardsAsync();

                // Redeems were switched off or something newer was asked for while the lookup ran.
                if (!m_enabled || cancel.IsCancellationRequested)
                    return PassOutcome.NotDone;

                return await PushAsync(wanted, counts, cancel);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Updating the Twitch rewards failed: {e}");
                ToastNotifications.Show("Updating the redeems on Twitch failed - check the log.", ToastType.Error);

                // A pass that was told to stop is decided by the one after it.
                return cancel.IsCancellationRequested ? PassOutcome.NotDone : PassOutcome.Failed;
            }
            finally
            {
                m_passCancel = null;
                cancelSource.Dispose();
            }
        }

        // counts is this pass's own lookup (null when it failed): not OtherChannelRewards, which other lookups can overwrite.
        private async Task<PassOutcome> PushAsync(List<TwitchRewardSync.Desired> wanted, TwitchRewardLimitHelper.ChannelRewardCounts counts, CancellationToken cancel)
        {
            int others = counts?.Others ?? 0;

            // Only the enabled redeems count here: rewards kept disabled give up their slot when it is needed (below).
            int enabledCount = wanted.Count(d => d.Enabled);
            int over = enabledCount + others - TwitchRewardLimitHelper.MaxRewards;

            if (over > 0)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Redeems not pushed: {enabledCount} redeems + {others} other Twitch rewards is over the limit of {TwitchRewardLimitHelper.MaxRewards}.");
                // While redeems are being switched on, the failed pass switches them off again (FailUnconfirmedEnable),
                // and Retry only works while they are on.
                string next = m_enableUnconfirmed ? "then enable redeems again" : "then press Retry in the Redeems tab";
                string message = $"Redeems were not updated on Twitch: {enabledCount} redeems plus {others} of your other rewards is over Twitch's limit of {TwitchRewardLimitHelper.MaxRewards}. " +
                                 $"Free up {over} slot(s) on Twitch or disable {over} redeem(s), {next}.";

                // The mod window is usually closed when this happens (e.g. a boss kill): SetPushBlocked puts the
                // "Redeems need fixing" message on screen, which stays until it is fixed.
                ToastNotifications.Show(message, ToastType.Error);
                SetPushBlocked(true);
                return PassOutcome.Failed;
            }

            SetPushBlocked(false);
            DropKeptDisabledOverLimit(wanted, counts?.Others);

            TwitchRewardSync.Result result = await TwitchRewardSync.SyncAsync(
                m_auth?.m_userInfo?.channelId, wanted, new Dictionary<string, string>(m_rewardIds), cancel, counts?.OwnRewards, LinkReward,
                m_redeemHistory.MarkRewardRemoved);

            if (result.LookupFailed)
            {
                ToastNotifications.Show("Redeems not sent to Twitch: your channel's rewards could not be read - check the log.", ToastType.Error);
                return PassOutcome.Failed;
            }

            // LinkReward has already added what a cancelled sync found.
            if (result.Cancelled)
                return PassOutcome.NotDone;

            // A finished sync knows the reward of every redeem that is on Twitch, so it replaces what was known (the
            // rewards it removed drop out).
            m_rewardIds.Clear();

            foreach (KeyValuePair<string, string> link in result.RewardIds)
                m_rewardIds[link.Key] = link.Value;

            Jotunn.Logger.LogWarning($"[WBTI] Twitch rewards updated: {result}.");

            // Rewards the history hasn't read yet: the first sync of a login, rewards it took over from before (a crash),
            // and new ones. Runs next to the worker: reading changes nothing on Twitch.
            _ = ReadQueueAsync(new List<string>(m_rewardIds.Values));

            // Some rewards are on Twitch even when others were rejected or skipped, so the pass still counts as done.
            ShowRewardProblems(result);
            return PassOutcome.Done;
        }

        /// <summary>
        /// Re-reads how many other rewards (not ours) the channel has; <see cref="ChannelRewardCountsChanged"/>
        /// fires when the answer is in. Does nothing when logged out.
        /// </summary>
        public void RefreshChannelRewardCounts()
        {
            if (!IsLoggedIn)
                return;

            _ = LookupChannelRewardsAsync();
        }

        /// <summary>Forgets the last lookup (logout): the number belongs to the channel that was logged in.</summary>
        public void ClearChannelRewardCounts()
        {
            OtherChannelRewards = null;
            ChannelRewardCountsChanged?.Invoke();
        }

        // Null when the lookup failed or timed out.
        private async Task<TwitchRewardLimitHelper.ChannelRewardCounts> LookupChannelRewardsAsync()
        {
            TwitchRewardLimitHelper.ChannelRewardCounts counts = null;

            try
            {
                Task<TwitchRewardLimitHelper.ChannelRewardCounts> lookup =
                    TwitchRewardLimitHelper.FetchAsync(m_auth?.m_userInfo?.channelId);

                if (await Task.WhenAny(lookup, Task.Delay(TimeSpan.FromSeconds(ChannelLookupTimeoutSeconds))) == lookup)
                    counts = lookup.Result;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not read the channel's Twitch rewards: {e.Message}");
            }

            // Unknown (null) when the lookup failed or timed out, rather than a stale number.
            OtherChannelRewards = counts?.Others;
            ChannelRewardCountsChanged?.Invoke();
            return counts;
        }

        /// <summary>
        /// Applies <see cref="ProfileSettingsData.redeemsDiscountPercent"/> to a redeem's configured
        /// point cost before it's sent to Twitch. A 0-cost redeem isn't discounted (<c>TwitchRewardSync</c>
        /// raises it to Twitch's minimum of 1 when it sends it), and any nonzero cost is never rounded
        /// down to 0 by the discount - that would silently turn a paid redeem into a free one.
        /// </summary>
        private static int ApplyDiscount(int points)
        {
            if (points <= 0)
                return points;

            int discountPercent = Mathf.Clamp(ProfileSettingsHelper.Current.redeemsDiscountPercent, 0, 100);
            return Mathf.Max(1, Mathf.RoundToInt(points * (100 - discountPercent) / 100f));
        }

        /// <summary>
        /// Removes every reward this app made from the channel. The task resolves to whether all of them
        /// are gone, and never faults, so a caller can wait for it (see <c>TwitchAuth.WaitForClear</c>) and
        /// carry on whatever Twitch answers; failures are logged.
        /// </summary>
        public Task<bool> ClearRewards()
        {
            // Off before the delete starts: a sync asked for meanwhile (boss kill, redeem save) would
            // recreate what is being removed. Every caller leaves redeems off afterwards anyway.
            m_enabled = false;
            m_enableUnconfirmed = false;

            // A sync that was asked for but hasn't started is dropped, and a running one stops early.
            m_syncRequested = false;
            m_passCancel?.Cancel();
            SetPushBlocked(false);

            // A clear that is still waiting for its turn covers this one too. The channel and token are taken now:
            // the logout that follows wipes the stored token before the deletes are done.
            if (m_clearRequest == null)
            {
                m_clearRequest = new ClearRequest
                {
                    ChannelId = m_auth?.m_userInfo?.channelId,
                    Token = TwitchSession.AccessToken,
                };
            }

            Task<bool> done = m_clearRequest.Done.Task;
            EnsureWorker();
            return done;
        }

        // For the clear that switching redeems off starts: nobody waits for it, so a failure is shown here.
        private IEnumerator WarnIfNotCleared(Task<bool> clear)
        {
            while (!clear.IsCompleted)
                yield return null;

            if (!clear.Result)
                ToastNotifications.Show("Not all redeems could be removed from Twitch. Any left are cleaned up the next time you enable redeems.", ToastType.Warning);
        }

        // Never throws: the answer is whether every reward is gone.
        private async Task<bool> ClearOnTwitchAsync(ClearRequest request)
        {
            try
            {
                return await TwitchRewardSync.ClearAsync(request.ChannelId, request.Token, request.DeletedRewardIds);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not remove the redeems from Twitch: {e.Message}");
                return false;
            }
        }

        // Called by a running sync for each reward it matches or creates, so it is recognised before the sync is done.
        // A reward belongs to one redeem: a link another redeem still had to it is dropped.
        private void LinkReward(string redeemId, string rewardId)
        {
            RemoveRewardLinks(new[] { rewardId });
            m_rewardIds[redeemId] = rewardId;
        }

        private void RemoveRewardLinks(ICollection<string> rewardIds)
        {
            List<string> redeemIds = new List<string>();

            foreach (KeyValuePair<string, string> link in m_rewardIds)
            {
                if (rewardIds.Contains(link.Value))
                    redeemIds.Add(link.Key);
            }

            foreach (string redeemId in redeemIds)
                m_rewardIds.Remove(redeemId);
        }

        public bool ReloadRewards()
        {
            bool result = RedeemHelper.Reload();

            if (m_auth && m_auth.m_loggedIn && m_enabled)
                SetRewards();

            return result;
        }

        public string ToRFC3339String(DateTime dateTime)
        {
            return dateTime.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffK", DateTimeFormatInfo.InvariantInfo);
        }
    }
}
