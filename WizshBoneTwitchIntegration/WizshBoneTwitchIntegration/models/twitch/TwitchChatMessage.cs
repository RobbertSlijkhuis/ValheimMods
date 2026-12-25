using System;

namespace WizshBoneTwitchIntegration.Models
{
    internal class TwitchChatMessage
    {
        /// <summary>The chatter's Twitch ID. Stays the same when the chatter changes their name.</summary>
        public string userId;

        /// <summary>The chatter's login name (lowercase). What everything that matches chatters by name compares.</summary>
        public string userName;

        /// <summary>The chatter's display name, for showing only.</summary>
        public string displayName;

        /// <summary>Twitch's ID of this chat message, used to handle a message Twitch sends twice only once.</summary>
        public string messageId;

        /// <summary>
        /// The channel the message was sent in, when it came from another channel of a Shared Chat session; "" when it
        /// was sent in this channel.
        /// </summary>
        public string sourceBroadcasterId;

        public string message;
        public DateTime timestamp;

        public TwitchChatMessage(string userId, string userName, string displayName, string messageId, string sourceBroadcasterId, string message)
        {
            this.userId = userId ?? "";
            this.userName = userName ?? "";
            this.displayName = displayName ?? "";
            this.messageId = messageId ?? "";
            this.sourceBroadcasterId = sourceBroadcasterId ?? "";
            this.message = message ?? "";
            this.timestamp = DateTime.Now;
        }
    }
}
