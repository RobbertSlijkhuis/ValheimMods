using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchApi.Models;

namespace WizshBoneTwitchIntegration.TwitchApi
{
    /// <summary>
    /// Receives the channel point redemptions and the chat of the logged-in channel through Twitch's EventSub WebSocket
    /// and hands them out as <see cref="CustomRewardEvent"/>s and <see cref="TwitchChatMessage"/>s. The socket work runs
    /// off the main thread (one <see cref="EventSubConnection"/> per socket); everything else - reading the messages,
    /// subscribing, the reconnect timer - happens on the main thread in <see cref="Update"/>, because the Helix client
    /// reads the token and client id there.
    /// <para>
    /// Redemptions and chat are two subscription groups that don't depend on each other: when Twitch refuses or ends
    /// one, only that one stops (<see cref="Stopped"/>, <see cref="ChatStopped"/>), and the socket stays open while the
    /// other is still wanted.
    /// </para>
    /// </summary>
    internal class TwitchEventSubClient
    {
        private const string RedemptionType = "channel.channel_points_custom_reward_redemption.add";

        // A redemption's status changed (completed or refunded), by us, on twitch.tv or anywhere else: keeps the redeem
        // history the same as Twitch's queue.
        private const string StatusChangeType = "channel.channel_points_custom_reward_redemption.update";
        private static readonly string[] RedemptionTypes = { RedemptionType, StatusChangeType };

        private const string ChatType = "channel.chat.message";

        // Twitch sends a keepalive at least this often when nothing else happens; a little longer than that of
        // silence means the connection is dead. The same value is asked for in the URL, and a reconnect_url that
        // Twitch supplies carries it along.
        private const float KeepaliveSeconds = 30f;
        private static readonly string Url = "wss://eventsub.wss.twitch.tv/ws?keepalive_timeout_seconds=" + (int)KeepaliveSeconds;
        private const float KeepaliveGraceSeconds = 5f;

        private const float ReconnectMinDelay = 5f;
        private const float ReconnectMaxDelay = 60f;
        private const int MaxMessagesPerFrame = 50;
        private const int SeenMessagesMax = 100;
        private const int SeenRedemptionsMax = 1000;

        // Chat has its own check by the chat message's id: with chat on this socket the EventSub message ids above go
        // round in seconds in a busy chat.
        private const int SeenChatMessagesMax = 1000;

        private readonly Queue<CustomRewardEvent> m_events = new Queue<CustomRewardEvent>();
        private readonly Queue<CustomRewardEvent> m_statusChanges = new Queue<CustomRewardEvent>();
        private readonly Queue<TwitchChatMessage> m_chatMessages = new Queue<TwitchChatMessage>();
        private readonly HashSet<string> m_seenRedemptions = new HashSet<string>();
        private readonly Queue<string> m_seenRedemptionOrder = new Queue<string>();
        private readonly HashSet<string> m_seenChatMessages = new HashSet<string>();
        private readonly Queue<string> m_seenChatMessageOrder = new Queue<string>();
        private readonly Queue<string> m_seenMessages = new Queue<string>();
        private readonly HashSet<string> m_seenMessageSet = new HashSet<string>();

        private string m_broadcasterId;
        private bool m_running;
        private EventSubConnection m_connection;

        // Opened after a session_reconnect; takes over from m_connection when its welcome arrives.
        private EventSubConnection m_pending;

        private float m_reconnectAt;
        private float m_reconnectDelay = ReconnectMinDelay;

        // Set once a connection has been subscribed this run, so a later subscribe is a comeback and not the first one.
        private bool m_wasSubscribed;

        // When redemptions started to go undelivered: the last message before a connection was lost, or - when it was
        // lost before the first subscription went through - the start of this run. Cleared by RaiseResubscribed.
        private DateTime? m_lostSinceUtc;
        private DateTime m_lastMessageUtc;
        private DateTime m_startedUtc;

        // A group Twitch refused or ended for this login. Not asked for again until the next login (Start).
        private bool m_redemptionsStopped;
        private bool m_chatStopped;

        // Chat is subscribed on the connection in use (moved along with it on a session_reconnect).
        private bool m_chatSubscribed;

        // The connection (its Origin) a chat subscription request is out for, or null when none is.
        private EventSubConnection m_chatRequestFor;

        // A chat subscription that failed without being refused is asked for again on the same connection: chat must
        // not cost the redemptions their connection. 0 when no retry is planned.
        private float m_chatRetryAt;
        private float m_chatRetryDelay = ReconnectMinDelay;

        // The first chat event of a login is logged as Twitch sent it, to check the fields ChatMessageEventParser reads.
        private bool m_loggedChatEvent;

        public bool IsRunning => m_running;

        /// <summary>
        /// Whether redemptions are still received this login. The client can keep running for chat after Twitch refused
        /// or ended the redemptions; redemption work checks this, not <see cref="IsRunning"/>.
        /// </summary>
        public bool RedemptionsActive => m_running && !m_redemptionsStopped;

        /// <summary>
        /// Counts the logins this client has been started for. Work that outlives a call (the catch-up) takes the
        /// value when it starts and drops its result when it has changed: it belongs to a login that is over, even if
        /// the client is running again by now.
        /// </summary>
        public int Session { get; private set; }

        /// <summary>
        /// Raised on the main thread when the redemption subscription is back after the connection was lost, with the
        /// time of the last message received before it was lost (or the start, when it was lost before the first
        /// subscription): redemptions made since then were not delivered.
        /// </summary>
        public event Action<DateTime> Resubscribed;

        /// <summary>
        /// Raised on the main thread when redemptions stopped by themselves and will not be asked for again - Twitch
        /// ended the subscription, or refused it for the login - with a message for the streamer. A lost connection is
        /// not this: that one is retried.
        /// </summary>
        public event Action<string> Stopped;

        /// <summary>The same as <see cref="Stopped"/>, for chat.</summary>
        public event Action<string> ChatStopped;

        /// <summary>Starts receiving the redemptions and the chat of the channel, for a new login.</summary>
        public void Start(string broadcasterId)
        {
            if (m_running)
                return;

            m_broadcasterId = broadcasterId;
            m_running = true;
            m_wasSubscribed = false;
            m_lostSinceUtc = null;
            m_startedUtc = DateTime.UtcNow;
            m_reconnectAt = 0f;
            m_reconnectDelay = ReconnectMinDelay;
            m_events.Clear();
            m_statusChanges.Clear();
            m_chatMessages.Clear();
            m_seenRedemptions.Clear();
            m_seenRedemptionOrder.Clear();
            m_seenChatMessages.Clear();
            m_seenChatMessageOrder.Clear();
            Session++;
            m_seenMessages.Clear();
            m_seenMessageSet.Clear();
            m_redemptionsStopped = false;
            m_chatStopped = false;
            m_chatSubscribed = false;
            m_chatRequestFor = null;
            m_chatRetryAt = 0f;
            m_chatRetryDelay = ReconnectMinDelay;
            m_loggedChatEvent = false;

            Jotunn.Logger.LogWarning("[WBTI] Connecting to Twitch EventSub.");
            m_connection = Open();
        }

        public void Stop()
        {
            if (!m_running)
                return;

            m_running = false;
            m_connection?.Close();
            m_pending?.Close();
            m_connection = null;
            m_pending = null;
            m_reconnectAt = 0f;
            m_chatRetryAt = 0f;
            m_chatSubscribed = false;
            m_events.Clear();
            m_statusChanges.Clear();
            m_chatMessages.Clear();
        }

        /// <summary>The next redemption that arrived, if any.</summary>
        public bool TryDequeue(out CustomRewardEvent redemption)
        {
            if (m_events.Count == 0)
            {
                redemption = null;
                return false;
            }

            redemption = m_events.Dequeue();
            return true;
        }

        /// <summary>
        /// The next status change that arrived, if any: the redemption as Twitch sent it, with its new status (fulfilled
        /// or canceled).
        /// </summary>
        public bool TryDequeueStatusChange(out CustomRewardEvent redemption)
        {
            if (m_statusChanges.Count == 0)
            {
                redemption = null;
                return false;
            }

            redemption = m_statusChanges.Dequeue();
            return true;
        }

        /// <summary>
        /// The next chat message that arrived, if any. Every message of the channel's chat, the channel's own included
        /// (what the mod sent too, if Twitch sends that back); a message is only handed out once per login.
        /// </summary>
        public bool TryDequeueChat(out TwitchChatMessage message)
        {
            if (m_chatMessages.Count == 0)
            {
                message = null;
                return false;
            }

            message = m_chatMessages.Dequeue();
            return true;
        }

        /// <summary>
        /// Adds a redemption that did not come through the socket (the catch-up). Ignored when this redemption was
        /// already handed out or is waiting (a redemption is only ever delivered once per login), and while redemptions
        /// are not received (<see cref="RedemptionsActive"/>).
        /// </summary>
        public bool Enqueue(CustomRewardEvent redemption)
        {
            if (!RedemptionsActive)
                return false;

            if (!string.IsNullOrEmpty(redemption.RedemptionId))
            {
                if (!m_seenRedemptions.Add(redemption.RedemptionId))
                    return false;

                // Only the recent ones matter: a catch-up never reaches back further than the last outage.
                m_seenRedemptionOrder.Enqueue(redemption.RedemptionId);

                if (m_seenRedemptionOrder.Count > SeenRedemptionsMax)
                    m_seenRedemptions.Remove(m_seenRedemptionOrder.Dequeue());
            }

            m_events.Enqueue(redemption);
            return true;
        }

        public void Update()
        {
            if (!m_running)
                return;

            float now = Time.realtimeSinceStartup;

            if (m_connection == null && m_pending == null)
            {
                if (m_reconnectAt > 0f && now >= m_reconnectAt)
                {
                    m_reconnectAt = 0f;
                    m_connection = Open();
                }

                return;
            }

            if (m_pending != null)
                Pump(m_pending);

            if (m_connection != null)
                Pump(m_connection);

            // Silence from a connection (the welcome counts as a message, so this also catches one that never gets one).
            if (m_pending != null && now - m_pending.LastMessageAt > KeepaliveSeconds + KeepaliveGraceSeconds)
                Lost(m_pending, $"no message for {KeepaliveSeconds + KeepaliveGraceSeconds:0} s");

            if (m_connection != null && now - m_connection.LastMessageAt > KeepaliveSeconds + KeepaliveGraceSeconds)
                Lost(m_connection, $"no message for {KeepaliveSeconds + KeepaliveGraceSeconds:0} s");

            RetryChatIfDue(now);
        }

        private EventSubConnection Open(string url = null)
        {
            EventSubConnection connection = new EventSubConnection { LastMessageAt = Time.realtimeSinceStartup };
            connection.Start(url ?? Url);
            return connection;
        }

        private void Pump(EventSubConnection connection)
        {
            // Read before draining: the receive loop sets Ended only after its last message is queued.
            bool ended = connection.Ended;

            for (int i = 0; i < MaxMessagesPerFrame && connection.Messages.TryDequeue(out string message); i++)
            {
                try
                {
                    Handle(connection, message);
                }
                catch (Exception e)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Skipped an EventSub message that could not be handled: {e.Message}");
                }

                // The message ended this connection (a revocation or a switch to the other one).
                if (!m_running || (connection != m_connection && connection != m_pending))
                    return;
            }

            if (ended && connection.Messages.IsEmpty)
                Lost(connection, connection.EndReason ?? "closed by Twitch");
        }

        private void Handle(EventSubConnection connection, string message)
        {
            JObject json = CustomRewardEventParser.ParseObject(message);
            JToken metadata = json["metadata"];
            string messageId = (string)metadata?["message_id"];
            string type = (string)metadata?["message_type"];

            connection.LastMessageAt = Time.realtimeSinceStartup;
            m_lastMessageUtc = DateTime.UtcNow;

            // Twitch may send a message again, notably around a reconnect.
            if (!string.IsNullOrEmpty(messageId) && !RememberMessage(messageId))
                return;

            switch (type)
            {
                case "session_welcome":
                    OnWelcome(connection, (string)json["payload"]?["session"]?["id"]);
                    break;

                case "session_reconnect":
                    OnReconnectRequested(connection, (string)json["payload"]?["session"]?["reconnect_url"]);
                    break;

                case "notification":
                    string subscriptionType = (string)json["payload"]?["subscription"]?["type"];

                    if (!(json["payload"]?["event"] is JToken notificationEvent))
                        break;

                    if (subscriptionType == RedemptionType)
                    {
                        if (!m_redemptionsStopped)
                            Enqueue(CustomRewardEventParser.FromJson(notificationEvent));
                    }
                    else if (subscriptionType == StatusChangeType)
                    {
                        if (!m_redemptionsStopped)
                            m_statusChanges.Enqueue(CustomRewardEventParser.FromJson(notificationEvent));
                    }
                    else if (subscriptionType == ChatType)
                    {
                        if (!m_chatStopped)
                            ReceiveChat(notificationEvent);
                    }

                    break;

                case "revocation":
                    string revokedType = (string)json["payload"]?["subscription"]?["type"];
                    string status = (string)json["payload"]?["subscription"]?["status"];

                    if (revokedType == ChatType)
                        StopChat($"Twitch ended the chat subscription ({status}).");
                    else
                        StopRedemptions($"Twitch ended the redemption subscription ({status}).");

                    break;

                // session_keepalive only has to reset the silence timer, which every message does.
            }
        }

        private void ReceiveChat(JToken chatEvent)
        {
            if (!m_loggedChatEvent)
            {
                m_loggedChatEvent = true;
                Jotunn.Logger.LogWarning($"[WBTI] First chat event of this login, as Twitch sent it: {chatEvent.ToString(Formatting.None)}");
            }

            TwitchChatMessage message = ChatMessageEventParser.FromJson(chatEvent);

            if (!string.IsNullOrEmpty(message.messageId) && !RememberChatMessage(message.messageId))
                return;

            m_chatMessages.Enqueue(message);
        }

        private bool RememberMessage(string messageId)
        {
            if (!m_seenMessageSet.Add(messageId))
                return false;

            m_seenMessages.Enqueue(messageId);

            if (m_seenMessages.Count > SeenMessagesMax)
                m_seenMessageSet.Remove(m_seenMessages.Dequeue());

            return true;
        }

        private bool RememberChatMessage(string chatMessageId)
        {
            if (!m_seenChatMessages.Add(chatMessageId))
                return false;

            m_seenChatMessageOrder.Enqueue(chatMessageId);

            if (m_seenChatMessageOrder.Count > SeenChatMessagesMax)
                m_seenChatMessages.Remove(m_seenChatMessageOrder.Dequeue());

            return true;
        }

        private void OnWelcome(EventSubConnection connection, string sessionId)
        {
            // Kept for a chat subscription that is asked for again later on this connection.
            if (!string.IsNullOrEmpty(sessionId))
                connection.SessionId = sessionId;

            if (connection == m_pending)
            {
                // Twitch moved the subscriptions to this session along with the connection. What the old connection
                // still has queued was sent before that, so it is read before the old one is closed.
                EventSubConnection old = m_connection;
                DrainBeforeClose(old);

                // A revocation among those messages stopped the client.
                if (!m_running)
                    return;

                m_connection = connection;
                m_pending = null;
                old?.Close();
                Jotunn.Logger.LogWarning("[WBTI] Twitch EventSub moved to a new connection.");

                // The old connection was lost before this one took over: what was made in between was not delivered.
                RaiseResubscribed();
                return;
            }

            if (string.IsNullOrEmpty(sessionId))
            {
                Lost(connection, "the welcome has no session id");
                return;
            }

            _ = SubscribeAsync(connection, sessionId);
        }

        private void DrainBeforeClose(EventSubConnection connection)
        {
            if (connection == null)
                return;

            while (m_running && connection.Messages.TryDequeue(out string message))
            {
                try
                {
                    Handle(connection, message);
                }
                catch (Exception e)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Skipped an EventSub message that could not be handled: {e.Message}");
                }
            }
        }

        private void OnReconnectRequested(EventSubConnection connection, string reconnectUrl)
        {
            // The URL is used exactly as sent. Only the connection in use can be asked to move.
            if (connection != m_connection || m_pending != null || string.IsNullOrEmpty(reconnectUrl))
                return;

            Jotunn.Logger.LogWarning("[WBTI] Twitch asked EventSub to reconnect.");
            m_pending = Open(reconnectUrl);
            m_pending.Origin = connection.Origin;
        }

        // Asks for every group that isn't stopped on a new session: redemptions first, then chat. Runs on the main
        // thread: it is started from Update and resumes there after the await. Never throws.
        private async Task SubscribeAsync(EventSubConnection connection, string sessionId)
        {
            if (!m_redemptionsStopped)
            {
                try
                {
                    // A redemption subscription that failed without being refused cost the connection (SubscribeFailed);
                    // the new one asks for chat too.
                    if (!await SubscribeRedemptionsAsync(connection, sessionId))
                        return;
                }
                catch (Exception e)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Could not subscribe to Twitch redemptions: {e.Message}");

                    if (m_running)
                        SubscribeFailed(connection, e.Message);

                    return;
                }
            }

            if (m_running && !m_chatStopped && DependsOn(connection))
                await SubscribeChatAsync(connection, sessionId);
        }

        // False when the connection was given up because of it (and chat should not be asked for on it); true when the
        // redemptions are subscribed, or refused for this login.
        private async Task<bool> SubscribeRedemptionsAsync(EventSubConnection connection, string sessionId)
        {
            // Both are needed: without the status changes the redeem history would drift from Twitch's queue, so a
            // connection that only got one of them is treated like one that got none.
            foreach (string type in RedemptionTypes)
            {
                TwitchHelixClient.Response response = await RequestSubscriptionAsync(type, sessionId);

                // Stopped while the request was out.
                if (!m_running)
                    return false;

                if (!response.IsSuccess)
                {
                    // A login Twitch refuses stays refused: retrying every minute would only hide that nothing arrives.
                    if (DependsOn(connection) && (response.Status == 401 || response.Status == 403))
                    {
                        StopRedemptions($"Twitch refused the redemption subscription for this login ({response.Status}).");
                        return m_running;
                    }

                    SubscribeFailed(connection, $"Twitch refused the subscription to {type}: {response}");
                    return false;
                }
            }

            // Handed over to a new connection while the request was out: Twitch moved the subscription along with
            // it, so what matters is only that this one went through.
            if (connection == m_connection)
            {
                m_reconnectDelay = ReconnectMinDelay;
                Jotunn.Logger.LogWarning("[WBTI] Subscribed to Twitch redemptions.");

                // Does nothing for a login that went straight through; after a loss (also one before the first
                // subscription) it hands the owner the time to catch up from.
                RaiseResubscribed();
            }

            m_wasSubscribed = true;
            return true;
        }

        // Never throws. A failure that isn't a refusal is asked for again on the same connection (RetryChatIfDue).
        private async Task SubscribeChatAsync(EventSubConnection connection, string sessionId)
        {
            m_chatRequestFor = connection;
            TwitchHelixClient.Response response;

            try
            {
                response = await RequestSubscriptionAsync(ChatType, sessionId);
            }
            catch (Exception e)
            {
                response = new TwitchHelixClient.Response { Status = 0, Body = e.Message };
            }

            if (m_chatRequestFor == connection)
                m_chatRequestFor = null;

            // Stopped, or lost and replaced by a connection that subscribes by itself.
            if (!m_running || m_chatStopped || !DependsOn(connection))
                return;

            // 409: the subscription exists already - an earlier request went through without its answer arriving.
            if (response.IsSuccess || response.Status == 409)
            {
                m_chatSubscribed = true;
                m_chatRetryDelay = ReconnectMinDelay;
                m_reconnectDelay = ReconnectMinDelay;
                Jotunn.Logger.LogWarning("[WBTI] Subscribed to Twitch chat.");
                return;
            }

            // Same as for redemptions: a refusal for this login stays.
            if (response.Status == 401 || response.Status == 403)
            {
                StopChat($"Twitch refused the chat subscription for this login ({response.Status}).");
                return;
            }

            Jotunn.Logger.LogWarning($"[WBTI] Twitch refused the subscription to {ChatType}: {response}. Trying again in {m_chatRetryDelay:0} s.");
            m_chatRetryAt = Time.realtimeSinceStartup + m_chatRetryDelay;
            m_chatRetryDelay = Mathf.Min(m_chatRetryDelay * 2f, ReconnectMaxDelay);
        }

        // Asks for chat again on the connection in use, unless it is subscribed, a request is out, or the connection is
        // gone (its replacement asks by itself when its welcome arrives).
        private void RetryChatIfDue(float now)
        {
            if (m_chatRetryAt <= 0f || now < m_chatRetryAt)
                return;

            m_chatRetryAt = 0f;

            if (m_chatStopped || m_chatSubscribed || m_chatRequestFor != null || m_connection == null || string.IsNullOrEmpty(m_connection.SessionId))
                return;

            _ = SubscribeChatAsync(m_connection.Origin, m_connection.SessionId);
        }

        private Task<TwitchHelixClient.Response> RequestSubscriptionAsync(string type, string sessionId)
        {
            JObject condition = new JObject { ["broadcaster_user_id"] = m_broadcasterId };

            // Chat is read as a user: the channel itself, whose token this is.
            if (type == ChatType)
                condition["user_id"] = m_broadcasterId;

            JObject body = new JObject
            {
                ["type"] = type,
                ["version"] = "1",
                ["condition"] = condition,
                ["transport"] = new JObject { ["method"] = "websocket", ["session_id"] = sessionId }
            };

            return TwitchHelixClient.SendAsync(HttpMethod.Post, "eventsub/subscriptions", null, body.ToString(Formatting.None));
        }

        // Whether the connection in use, or the one about to take over, relies on the subscription asked for on this one.
        private bool DependsOn(EventSubConnection connection)
        {
            return m_connection?.Origin == connection || m_pending?.Origin == connection;
        }

        // A connection that took over from this one (or is about to) only has the subscription that was asked for here,
        // so it would stay open without ever getting a redemption: it is dropped too, and a new one subscribes again.
        private void SubscribeFailed(EventSubConnection connection, string reason)
        {
            // Lost in the meantime and replaced by a connection that subscribes by itself.
            if (!DependsOn(connection))
                return;

            if (m_pending != null)
            {
                m_pending.Close();
                m_pending = null;
            }

            if (m_connection != null)
                Lost(m_connection, reason);
            else
                ScheduleReconnect();
        }

        private void StopRedemptions(string reason)
        {
            if (m_redemptionsStopped)
                return;

            m_redemptionsStopped = true;
            m_lostSinceUtc = null;
            m_events.Clear();
            m_statusChanges.Clear();
            Jotunn.Logger.LogWarning($"[WBTI] {reason} Redemptions are not received until you log in to Twitch again.");
            Stopped?.Invoke(reason);
            StopIfNothingLeft();
        }

        private void StopChat(string reason)
        {
            if (m_chatStopped)
                return;

            m_chatStopped = true;
            m_chatSubscribed = false;
            m_chatRetryAt = 0f;
            m_chatMessages.Clear();
            Jotunn.Logger.LogWarning($"[WBTI] {reason} Chat is not received until you log in to Twitch again.");
            ChatStopped?.Invoke(reason);
            StopIfNothingLeft();
        }

        // The socket stays open while one of the groups is still wanted.
        private void StopIfNothingLeft()
        {
            if (m_redemptionsStopped && m_chatStopped)
                Stop();
        }

        // Tells the owner that redemptions made since the connection was lost were not delivered, once.
        private void RaiseResubscribed()
        {
            if (!m_lostSinceUtc.HasValue || m_redemptionsStopped)
                return;

            DateTime since = m_lostSinceUtc.Value;
            m_lostSinceUtc = null;
            Resubscribed?.Invoke(since);
        }

        private void Lost(EventSubConnection connection, string reason)
        {
            if (connection == m_pending)
            {
                // The move failed; the connection in use stays until Twitch closes it - unless that is gone already.
                m_pending.Close();
                m_pending = null;
                Jotunn.Logger.LogWarning($"[WBTI] Twitch EventSub could not move to a new connection: {reason}");

                if (m_connection == null)
                    ScheduleReconnect();

                return;
            }

            if (connection != m_connection)
                return;

            if (!m_lostSinceUtc.HasValue && !m_redemptionsStopped)
                m_lostSinceUtc = m_wasSubscribed ? m_lastMessageUtc : m_startedUtc;

            // The chat subscription goes with the connection; the next connection asks for it again.
            m_chatSubscribed = false;
            m_chatRetryAt = 0f;

            m_connection.Close();
            m_connection = null;
            Jotunn.Logger.LogWarning($"[WBTI] Twitch EventSub connection lost: {reason}.");

            // A connection that is still opening takes over by itself.
            if (m_pending == null)
                ScheduleReconnect();
        }

        private void ScheduleReconnect()
        {
            Jotunn.Logger.LogWarning($"[WBTI] Twitch EventSub: trying again in {m_reconnectDelay:0} s.");
            m_reconnectAt = Time.realtimeSinceStartup + m_reconnectDelay;
            m_reconnectDelay = Mathf.Min(m_reconnectDelay * 2f, ReconnectMaxDelay);
        }

        /// <summary>
        /// One WebSocket. <see cref="RunAsync"/> executes off the main thread and queues the messages it receives;
        /// the main thread drains <see cref="Messages"/>. Used once: a reconnect gets a new instance.
        /// </summary>
        private sealed class EventSubConnection
        {
            public readonly ConcurrentQueue<string> Messages = new ConcurrentQueue<string>();

            /// <summary>Set after the last message is queued, when the socket failed or Twitch closed it.</summary>
            public volatile bool Ended;

            /// <summary>Why it ended, or null when Twitch simply closed it.</summary>
            public volatile string EndReason;

            // Main thread only.
            public float LastMessageAt;

            /// <summary>The session id from this connection's welcome. Main thread only.</summary>
            public string SessionId;

            /// <summary>The connection the subscription was asked for on: this one, or the one it was moved from.</summary>
            public EventSubConnection Origin;

            public EventSubConnection()
            {
                Origin = this;
            }

            private readonly CancellationTokenSource m_cancel = new CancellationTokenSource();
            private readonly object m_lock = new object();
            private ClientWebSocket m_socket;

            public void Start(string url)
            {
                Task.Run(() => RunAsync(url));
            }

            public void Close()
            {
                ClientWebSocket socket;

                lock (m_lock)
                    socket = m_socket;

                try { m_cancel.Cancel(); } catch (Exception) { }
                try { socket?.Abort(); } catch (Exception) { }
            }

            private async Task RunAsync(string url)
            {
                ClientWebSocket socket = new ClientWebSocket();

                // Twitch closes a connection whose client sends anything but pongs, and the default sends pings.
                socket.Options.KeepAliveInterval = TimeSpan.Zero;

                try
                {
                    lock (m_lock)
                        m_socket = socket;

                    await socket.ConnectAsync(new Uri(url), m_cancel.Token).ConfigureAwait(false);

                    byte[] buffer = new byte[16 * 1024];

                    while (!m_cancel.IsCancellationRequested)
                    {
                        // A message can arrive in several frames.
                        using (MemoryStream message = new MemoryStream())
                        {
                            WebSocketReceiveResult result;

                            do
                            {
                                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), m_cancel.Token).ConfigureAwait(false);

                                if (result.MessageType == WebSocketMessageType.Close)
                                {
                                    EndReason = $"closed by Twitch (code {(int?)result.CloseStatus})";
                                    return;
                                }

                                message.Write(buffer, 0, result.Count);
                            }
                            while (!result.EndOfMessage);

                            if (result.MessageType == WebSocketMessageType.Text)
                                Messages.Enqueue(Encoding.UTF8.GetString(message.ToArray()));
                        }
                    }
                }
                catch (Exception e)
                {
                    // Closing on purpose (logout, a switch to a new connection) makes the pending call throw.
                    if (!m_cancel.IsCancellationRequested)
                        EndReason = e.Message;
                }
                finally
                {
                    Ended = true;

                    try { socket.Dispose(); } catch (Exception) { }
                }
            }
        }
    }
}
