using System.Collections;
using Jotunn.Entities;
using UnityEngine;
using WizshBoneTwitchIntegration.Gui;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// Debug aid for the toasts and the Messages list: shows fake toasts of every type, with short and long texts. Needs
    /// the window open, the only place a toast is visible. Runs on <see cref="WizshBoneGUI"/>, so it ends with the world.
    /// </summary>
    internal class MessageSeedCommand : ConsoleCommand
    {
        private const int DefaultCount = 12;
        private const int MaxCount = 200;
        private const float DefaultInterval = 1f;

        private static readonly string[] Texts =
        {
            "Saved.",
            "Profile 'Seed' exported.",
            "3 redeems could not be refunded on Twitch. They stay in the history.",
            "This is a long message that wraps over several lines, to see how the toast and its row in the Messages list grow with the text and whether everything around it moves along.",
        };

        public override string Name => "WBTIMessageSeed";

        public override string Help =>
            $"Show fake toasts (success, warning and error in turn), which are also listed under Messages. Usage: WBTIMessageSeed [count, default {DefaultCount}, max {MaxCount}] [seconds between them, default {DefaultInterval}, 0 for all at once]. The window has to be open.";

        public override void Run(string[] args)
        {
            int count = DefaultCount;
            float interval = DefaultInterval;

            if ((args.Length > 0 && (!int.TryParse(args[0], out count) || count < 1 || count > MaxCount))
                || (args.Length > 1 && (!NumberHelper.TryParseFloat(args[1], out interval) || interval < 0f)))
            {
                Jotunn.Logger.LogWarning($"[WBTI] Usage: WBTIMessageSeed [1-{MaxCount}] [seconds between them]");
                return;
            }

            WizshBoneGUI gui = Game.instance != null ? Game.instance.gameObject.GetComponent<WizshBoneGUI>() : null;

            if (gui == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] Message seed: no world loaded.");
                return;
            }

            if (!gui.IsVisible)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Message seed: open the window first ({WindowKeyHelper.Describe()}), toasts are only visible there.");
                return;
            }

            gui.StartCoroutine(ShowToasts(count, interval));
            Jotunn.Logger.LogWarning($"[WBTI] Message seed: showing {count} fake toasts.");
        }

        private static IEnumerator ShowToasts(int count, float interval)
        {
            for (int i = 0; i < count; i++)
            {
                // Realtime: the toasts keep coming while the game is paused, like their own timer.
                if (i > 0 && interval > 0f)
                    yield return new WaitForSecondsRealtime(interval);

                // 3 types and 4 texts: every combination comes by in 12 toasts.
                ToastNotifications.Show($"[{i + 1}] {Texts[i % Texts.Length]}", (ToastType)(i % 3));
            }
        }
    }
}
