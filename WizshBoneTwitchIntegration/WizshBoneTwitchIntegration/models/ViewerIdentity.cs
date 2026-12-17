using System;

namespace WizshBoneTwitchIntegration.Models
{
    /// <summary>
    /// Whether two references to a viewer are the same viewer: by Twitch ID when both have one, otherwise by name. A name
    /// is only compared where an ID is missing: a claim saved before claims had IDs (MIGRATION(1.0.3), until the viewer
    /// chats and their ID is stamped on it, see TwitchCreatureClaim.CheckChatForMessage), a test redeem while the streamer
    /// is logged out, or a name typed in the console. Names compare ignoring case: a login is the display name in lowercase
    /// (except a localized display name). Pure, for TestClaimsCommand.
    /// </summary>
    internal static class ViewerIdentity
    {
        public static bool Same(string idA, string nameA, string idB, string nameB)
        {
            if (!string.IsNullOrEmpty(idA) && !string.IsNullOrEmpty(idB))
                return idA == idB;

            return !string.IsNullOrEmpty(nameA) && string.Equals(nameA, nameB, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Whether a chat message is from this viewer. Without an ID the name may be the login or the display name.</summary>
        public static bool Matches(string id, string name, TwitchChatMessage message)
        {
            if (message == null)
                return false;

            if (!string.IsNullOrEmpty(id))
                return id == message.userId;

            return !string.IsNullOrEmpty(name)
                && (string.Equals(name, message.userName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, message.displayName, StringComparison.OrdinalIgnoreCase));
        }
    }
}
