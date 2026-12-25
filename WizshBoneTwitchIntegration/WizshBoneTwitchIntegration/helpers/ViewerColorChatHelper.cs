using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// The "!color" chat command: a viewer sets their own colors in this game's viewers file.
    /// "!color &lt;hex&gt;" sets the color; "!color &lt;hex&gt; &lt;hex&gt;" sets the color and the emission color.
    /// A viewer who isn't in the viewers file yet is added. Only new spawns and claims use the new colors: creatures
    /// already spawned or claimed keep the colors saved on them (ViewerColors).
    /// </summary>
    internal static class ViewerColorChatHelper
    {
        public const string Command = "!color";

        private const string Usage = "use !color #RRGGBB, or !color #RRGGBB #RRGGBB for a separate glow color.";

        private static readonly Regex HexPattern = new Regex("^#?([0-9A-Fa-f]{6})$");

        // Every "!color" counts, a wrong one too, so one viewer can't flood the chat with replies or the game with saves.
        private static readonly ChatCooldown Cooldown = new ChatCooldown(10f);

        /// <summary>Whether the chat message is a "!color" command (the command word alone, or followed by a space).</summary>
        public static bool IsCommand(string chatMessage)
        {
            string trimmed = chatMessage.Trim();

            return trimmed.Equals(Command, StringComparison.OrdinalIgnoreCase)
                || (trimmed.StartsWith(Command, StringComparison.OrdinalIgnoreCase) && char.IsWhiteSpace(trimmed[Command.Length]));
        }

        /// <summary>
        /// Applies the command for <paramref name="userName"/> and returns the reply for chat. Null while the viewer is
        /// on cooldown: the command is ignored without a reply. <paramref name="now"/> is Time.realtimeSinceStartup.
        /// </summary>
        public static string Apply(string userName, string chatMessage, float now)
        {
            if (!Cooldown.TryUse(userName, now))
                return null;

            if (!TryParse(chatMessage, out string color, out string emissionColor, out bool badHex))
                return badHex ? $"@{userName} that is not a hex color, {Usage}" : $"@{userName} {Usage}";

            ViewerEntry entry;

            try
            {
                List<ViewerEntry> viewers = ViewerStore.GetCopies();
                entry = FindOrAdd(viewers, userName);
                SetColors(entry, color, emissionColor);

                if (!ViewerStore.Save(viewers))
                    return $"@{userName} your color could not be saved.";
            }
            catch (Exception e)
            {
                // E.g. a viewers file that can't be read (broken by a hand edit).
                Jotunn.Logger.LogWarning($"[WBTI] \"!color\" from {userName} failed: {e}");
                return $"@{userName} your color could not be saved.";
            }

            return string.IsNullOrEmpty(entry.emissionColor)
                ? $"@{userName} your color is now {entry.color}."
                : $"@{userName} your color is now {entry.color}, glow {entry.emissionColor}.";
        }

        /// <summary>
        /// Reads "!color &lt;hex&gt; [&lt;hex&gt;]" as "#RRGGBB" values. <paramref name="emissionColor"/> is null with one hex.
        /// False on a wrong number of values, or (<paramref name="badHex"/>) a value that isn't a 6-digit hex color.
        /// Pure, for TestViewerColorsCommand.
        /// </summary>
        public static bool TryParse(string chatMessage, out string color, out string emissionColor, out bool badHex)
        {
            color = null;
            emissionColor = null;
            badHex = false;

            string[] args = chatMessage.Trim().Substring(Command.Length)
                .Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

            if (args.Length < 1 || args.Length > 2)
                return false;

            color = NormalizeHex(args[0]);

            if (args.Length == 2)
                emissionColor = NormalizeHex(args[1]);

            badHex = color == null || (args.Length == 2 && emissionColor == null);
            return !badHex;
        }

        /// <summary>
        /// The viewer's entry, added (lowercase name, like the Viewers tab saves it) when they aren't in the list.
        /// Pure, for TestViewerColorsCommand.
        /// </summary>
        public static ViewerEntry FindOrAdd(List<ViewerEntry> viewers, string userName)
        {
            string name = userName.ToLowerInvariant();
            ViewerEntry entry = viewers.Find(v => string.Equals(v.name, name, StringComparison.OrdinalIgnoreCase));

            if (entry == null)
            {
                entry = new ViewerEntry { name = name };
                viewers.Add(entry);
            }

            return entry;
        }

        /// <summary>
        /// Sets the colors. With an emission color: an emission the same as the color is saved empty, so it follows the
        /// color as normal. Without one (null): an emission that followed the color (empty, or the same as the old color)
        /// keeps following it; an emission of its own is kept. Pure, for TestViewerColorsCommand.
        /// </summary>
        public static void SetColors(ViewerEntry entry, string color, string emissionColor)
        {
            if (emissionColor != null)
                entry.emissionColor = string.Equals(emissionColor, color, StringComparison.OrdinalIgnoreCase) ? "" : emissionColor;
            else if (string.Equals(entry.emissionColor, entry.color, StringComparison.OrdinalIgnoreCase))
                entry.emissionColor = "";

            entry.color = color;
        }

        // "#rrggbb" or "rrggbb" as "#RRGGBB"; null when it is not a 6-digit hex color.
        private static string NormalizeHex(string value)
        {
            Match match = HexPattern.Match(value);

            return match.Success ? "#" + match.Groups[1].Value.ToUpperInvariant() : null;
        }
    }

    /// <summary>
    /// How often each chatter may use a chat command: once per <c>seconds</c>, by name (case ignored). Times are
    /// Time.realtimeSinceStartup, passed in so TestViewerColorsCommand can test it on its own instance.
    /// </summary>
    internal class ChatCooldown
    {
        private readonly float m_seconds;
        private readonly Dictionary<string, float> m_lastUse = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        public ChatCooldown(float seconds)
        {
            m_seconds = seconds;
        }

        /// <summary>False while <paramref name="name"/> is on cooldown; otherwise records this use and returns true.</summary>
        public bool TryUse(string name, float now)
        {
            if (m_lastUse.TryGetValue(name, out float last) && now - last < m_seconds)
                return false;

            m_lastUse[name] = now;
            return true;
        }
    }
}
