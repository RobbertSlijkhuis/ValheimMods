using Newtonsoft.Json.Linq;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.TwitchApi
{
    /// <summary>
    /// Turns the <c>event</c> of a channel.chat.message notification into a <see cref="TwitchChatMessage"/>. Every
    /// string is set (to "" when the JSON lacks it).
    /// </summary>
    internal static class ChatMessageEventParser
    {
        public static TwitchChatMessage FromJson(JToken chatEvent)
        {
            return new TwitchChatMessage(
                userId: (string)chatEvent["chatter_user_id"],
                // Login names are lowercase; lowered anyway, since every match by name compares lowercase.
                userName: ((string)chatEvent["chatter_user_login"] ?? "").ToLowerInvariant(),
                displayName: (string)chatEvent["chatter_user_name"],
                messageId: (string)chatEvent["message_id"],
                // Null when the message was sent in the channel itself, not in another channel of a Shared Chat session.
                sourceBroadcasterId: (string)chatEvent["source_broadcaster_user_id"],
                message: (string)chatEvent["message"]?["text"]);
        }
    }
}
