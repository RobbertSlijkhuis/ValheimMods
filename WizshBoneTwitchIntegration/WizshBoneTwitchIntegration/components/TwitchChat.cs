using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using WizshBoneTwitchIntegration.Gui;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchApi;

namespace WizshBoneTwitchIntegration.TwitchIntegration
{
    /// <summary>
    /// The chat of the logged-in channel. Reads the messages TwitchAuth's EventSub connection received
    /// (<see cref="TwitchEventSubClient.TryDequeueChat"/>), keeps the recent ones, and sends messages to chat through
    /// Helix ("Send Chat Message"), in order, one at a time.
    /// </summary>
    internal class TwitchChat : MonoBehaviour
    {
        // Starts every message the mod sends. Also how a message of the mod's own is told apart from one the streamer
        // typed, if Twitch sends it back over EventSub.
        private const string OwnMessagePrefix = "WBTI:";
        private const int MaxMessagesPerFrame = 100;

        private TwitchAuth m_auth;
        private TwitchChatting m_chatting;

        // TwitchAuth's EventSub connection, set in Start (TwitchAuth is added after this component).
        private TwitchEventSubClient m_eventSub;

        private readonly List<TwitchChatMessage> m_chatHistory = new List<TwitchChatMessage>();
        private int m_historyLength = 30;
        private int m_messageRelevanceTimer = 120;

        // The channel of the current login: who messages are sent to and as, and whose own messages are skipped.
        // "" while logged out.
        private string m_channelId = "";

        // Messages waiting to be sent. One request is out at a time, so they arrive in the order they were sent.
        private readonly Queue<string> m_outgoing = new Queue<string>();
        private bool m_sending;

        // Counts the logins: a send that comes back after its login ended is not followed by the next one.
        private int m_loginGeneration;

        public void Start()
        {
            try
            {
                m_auth = gameObject.GetComponent<TwitchAuth>();
                m_eventSub = m_auth.EventSub;
                m_eventSub.ChatStopped += OnChatStopped;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchChat.Start failed: " + e);
            }
        }

        public void OnDestroy()
        {
            if (m_eventSub != null)
                m_eventSub.ChatStopped -= OnChatStopped;

            OnLoginEnded();
        }

        public void Update()
        {
            try
            {
                if (m_eventSub == null)
                    return;

                for (int i = 0; i < MaxMessagesPerFrame && m_eventSub.TryDequeueChat(out TwitchChatMessage message); i++)
                {
                    // One odd message must not cost the ones queued behind it.
                    try
                    {
                        Receive(message);
                    }
                    catch (Exception e)
                    {
                        Jotunn.Logger.LogWarning($"[WBTI] Skipped a chat message that could not be handled: {e.Message}");
                    }
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchChat.Update failed: " + e);
            }
        }

        /// <summary>Called by TwitchAuth when a login completes, after it started the EventSub connection.</summary>
        public void OnLoginStarted()
        {
            OnLoginEnded();

            if (m_auth == null)
                m_auth = gameObject.GetComponent<TwitchAuth>();

            m_channelId = m_auth?.m_userInfo?.channelId ?? "";
        }

        /// <summary>
        /// Called by TwitchAuth when the login's chat stops (logout, expiry). What was built for this login - the chat
        /// history and the messages still waiting to be sent - is dropped, so a next login (maybe another channel) starts
        /// without the chatters of this one.
        /// </summary>
        public void OnLoginEnded()
        {
            m_loginGeneration++;
            m_channelId = "";
            m_outgoing.Clear();
            m_sending = false;
            m_chatHistory.Clear();
        }

        // Twitch refused or ended the chat subscription: redemptions may still come in, but chat doesn't.
        private void OnChatStopped(string reason)
        {
            string message = $"{reason} Chat is not received until you log in to Twitch again.";

            ToastNotifications.Show(message, ToastType.Error);

            if (Player.m_localPlayer != null)
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, message);
        }

        /// <summary>
        /// The viewers (not the streamer) who chatted lately and aren't banned, one per Twitch ID: each one's latest message, which carries
        /// their ID, login and current display name.
        /// </summary>
        public List<TwitchChatMessage> GetViewersInChatHistory()
        {
            List<TwitchChatMessage> viewers = new List<TwitchChatMessage>();

            for (int i = m_chatHistory.Count - 1; i >= 0; i--)
            {
                TwitchChatMessage message = m_chatHistory[i];

                if (DateTime.Now.Subtract(message.timestamp).TotalSeconds > m_messageRelevanceTimer)
                    continue;

                if (message.userId == "" || viewers.Any(viewer => viewer.userId == message.userId))
                    continue;

                // The streamer is never offered a creature in their own chat.
                if (message.userId == m_channelId)
                    continue;

                // Banned after they chatted: they can't claim, so they aren't offered a creature either.
                if (ViewerStore.IsBanned(message.userId, message.userName, message.displayName))
                    continue;

                viewers.Add(message);
            }

            return viewers;
        }

        /// <summary>
        /// The viewer's last message in the history: by their Twitch ID when <paramref name="userId"/> is set, otherwise
        /// by <paramref name="userName"/> (login or display name, any capitals) - a test redeem while the streamer is
        /// logged out comes without an ID.
        /// </summary>
        public TwitchChatMessage GetLastMessageOfUser(string userId, string userName)
        {
            if (!string.IsNullOrEmpty(userId))
                return m_chatHistory.FindLast(item => item.userId == userId);

            if (string.IsNullOrEmpty(userName))
                return null;

            return m_chatHistory.FindLast(item =>
                string.Equals(item.userName, userName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.displayName, userName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Sends a message to the channel's chat, after the ones still waiting. Never throws and never blocks: the
        /// redeem handlers call this. Dropped while logged out.
        /// </summary>
        public void Send(string message)
        {
            if (string.IsNullOrEmpty(m_channelId))
                return;

            m_outgoing.Enqueue($"{OwnMessagePrefix} {message}");

            if (!m_sending)
                _ = SendQueuedAsync();
        }

        private void Receive(TwitchChatMessage message)
        {
            // From another channel of a Shared Chat session: only this channel's viewers count.
            if (!string.IsNullOrEmpty(message.sourceBroadcasterId) && message.sourceBroadcasterId != m_channelId)
                return;

            // What this mod sent, if Twitch sends it back. Only with the prefix: what the streamer types by hand is
            // chat like any other, and a viewer's message is never skipped for containing the prefix.
            if (message.userId == m_channelId && message.message.StartsWith(OwnMessagePrefix, StringComparison.Ordinal))
                return;

            if (m_chatting == null)
                m_chatting = gameObject.GetComponent<TwitchChatting>();

            if (ChatCommandHelper.Handle(message, m_chatting, Send))
                return;

            m_chatHistory.Add(message);

            if (m_chatHistory.Count > m_historyLength)
                m_chatHistory.RemoveAt(0);

            m_chatting.onNewMessage.Invoke(message);
        }

        // Runs on the main thread: started from Send, it resumes there after every await. Never throws.
        private async Task SendQueuedAsync()
        {
            int generation = m_loginGeneration;
            m_sending = true;

            try
            {
                while (generation == m_loginGeneration && m_outgoing.Count > 0)
                {
                    string text = m_outgoing.Dequeue();

                    JObject body = new JObject
                    {
                        ["broadcaster_id"] = m_channelId,
                        ["sender_id"] = m_channelId,
                        ["message"] = text
                    };

                    TwitchHelixClient.Response response = await TwitchHelixClient.SendAsync(HttpMethod.Post, "chat/messages", null, body.ToString(Formatting.None));

                    // The login ended while the request was out: what is left belongs to it.
                    if (generation != m_loginGeneration)
                        return;

                    WarnIfNotSent(text, response);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not send to Twitch chat: {e.Message}");
            }
            finally
            {
                if (generation == m_loginGeneration)
                    m_sending = false;
            }
        }

        // Twitch answers with is_sent false (and why) when it drops a message it accepted, e.g. one AutoMod holds back.
        private static void WarnIfNotSent(string text, TwitchHelixClient.Response response)
        {
            if (!response.IsSuccess)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Chat message not sent ({response}): {text}");
                return;
            }

            JToken sent;

            try
            {
                sent = JObject.Parse(response.Body)["data"]?.First;
            }
            catch (Exception)
            {
                return;
            }

            if (sent == null || (bool?)sent["is_sent"] != false)
                return;

            JToken reason = sent["drop_reason"];
            Jotunn.Logger.LogWarning($"[WBTI] Twitch dropped a chat message ({(string)reason?["code"]}: {(string)reason?["message"]}): {text}");
        }
    }
}
