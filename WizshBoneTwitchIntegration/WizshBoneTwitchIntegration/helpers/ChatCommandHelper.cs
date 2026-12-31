using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// What a viewer's chat message does before it counts as chat: the bans, the blacklist and the chat commands ("!claim",
    /// "!unclaim", "!color", "!fireworks"). <see cref="TwitchChat"/> calls it for every message of the channel's own chat.
    /// </summary>
    internal static class ChatCommandHelper
    {
        /// <summary>
        /// True when the message is used up here (its chatter is banned or blacklisted, or it was a command): it then does
        /// not go into the chat history and is not shown by creatures. <paramref name="reply"/> sends a message to chat.
        /// </summary>
        public static bool Handle(TwitchChatMessage chatMessage, TwitchChatting chatting, Action<string> reply)
        {
            string userName = chatMessage.userName;
            string text = chatMessage.message;

            ViewerStore.See(chatMessage.userId, userName, chatMessage.displayName);

            if (ViewerStore.IsBanned(chatMessage.userId, userName, chatMessage.displayName))
                return true;

            if (chatting.GetUserBlacklist().Contains(userName))
                return true;

            // Not allowed (the streamer, not this viewer's offer, or no offer): counts as an ordinary chat message.
            if (text.Trim().Equals("!claim", StringComparison.OrdinalIgnoreCase))
            {
                bool freeForAll = ProfileSettingsHelper.Current.chattingClaimFreeForAll;
                bool allowed = !chatting.IsStreamer(chatMessage) && (freeForAll
                    ? chatting.HasOpenClaim()
                    : chatting.IsChosenViewer(chatMessage));

                if (allowed)
                {
                    chatting.AcceptClaim(chatMessage);
                    return true;
                }
            }

            // Resolved centrally here (once per message) rather than broadcast to every claimed
            // creature's own listener - releasing one claim shifts the live index of the others,
            // so letting each creature independently re-check itself mid-broadcast caused releasing
            // claim N to also sweep up whichever claim shifted into slot N right before its turn.
            if (text.StartsWith("!unclaim", StringComparison.OrdinalIgnoreCase))
            {
                string target = text.Length > "!unclaim".Length
                    ? text.Substring("!unclaim".Length).Trim()
                    : "";

                chatting.UnclaimForChatter(chatMessage, target);
                return true;
            }

            if (ViewerColorChatHelper.IsCommand(text))
            {
                // Null: the viewer is on cooldown, no reply.
                string answer = ViewerColorChatHelper.Apply(chatMessage.userId, userName, text, Time.realtimeSinceStartup);

                if (answer != null)
                    reply(answer);

                return true;
            }

            if (FireworksChatHelper.IsCommand(text))
            {
                FireworksChatHelper.Launch(chatMessage.userId, userName, Time.realtimeSinceStartup);
                return true;
            }

            return false;
        }
    }
}
