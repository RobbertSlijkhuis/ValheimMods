using System;
using System.Collections.Generic;
using Jotunn.Entities;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// Automated self-test of the "!color" chat command's logic (ViewerColorChatHelper): which messages are the command,
    /// reading the hex values, finding or adding the viewer (by Twitch ID or name, renames, the same viewer twice), and how the emission color follows the color. Works on
    /// lists made by the test only: never reads or writes the viewers file. Safe to run repeatedly.
    /// </summary>
    internal class TestViewerColorsCommand : ConsoleCommand
    {
        public override string Name => "WBTITestViewerColors";
        public override string Help => "Runs an automated self-test of the \"!color\" chat command: recognising it, reading the hex colors, finding a viewer by Twitch ID or name, when the emission color follows the color, and the per-viewer cooldown. Touches nothing real.";

        private SelfTestReport m_report;

        public override void Run(string[] args)
        {
            m_report = new SelfTestReport("WBTI");
            m_report.LogHeader("ViewerColors");

            try
            {
                TestIsCommand();
                TestParse();
                TestFindOrAdd();
                TestLink();
                TestClean();
                TestSetColors();
                TestCooldown();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] ViewerColors self-test threw before finishing: {e}");
            }

            m_report.LogSummary("ViewerColors");
        }

        private void TestIsCommand()
        {
            m_report.Check(ViewerColorChatHelper.IsCommand("!color"), "Command: the word alone");
            m_report.Check(ViewerColorChatHelper.IsCommand("!color #FF0000"), "Command: with a value");
            m_report.Check(ViewerColorChatHelper.IsCommand("  !COLOR ff0000  "), "Command: any case, spaces around");
            m_report.Check(!ViewerColorChatHelper.IsCommand("!colors"), "Command: \"!colors\" is not it");
            m_report.Check(!ViewerColorChatHelper.IsCommand("my !color is red"), "Command: not at the start");
            m_report.Check(!ViewerColorChatHelper.IsCommand("!claim"), "Command: another command");
        }

        private void TestParse()
        {
            bool ok = ViewerColorChatHelper.TryParse("!color #ff0000", out string color, out string emission, out bool badHex);
            m_report.Check(ok && color == "#FF0000" && emission == null && !badHex, "Parse: one hex, uppercase, no emission");

            ok = ViewerColorChatHelper.TryParse("!color ff0000", out color, out emission, out badHex);
            m_report.Check(ok && color == "#FF0000", "Parse: hex without '#'");

            ok = ViewerColorChatHelper.TryParse("!color #00ff00   #0000FF", out color, out emission, out badHex);
            m_report.Check(ok && color == "#00FF00" && emission == "#0000FF", "Parse: two hexes, extra spaces between");

            ok = ViewerColorChatHelper.TryParse("!color", out color, out emission, out badHex);
            m_report.Check(!ok && !badHex, "Parse: no value gives the usage");

            ok = ViewerColorChatHelper.TryParse("!color #111111 #222222 #333333", out color, out emission, out badHex);
            m_report.Check(!ok && !badHex, "Parse: three values give the usage");

            ok = ViewerColorChatHelper.TryParse("!color red", out color, out emission, out badHex);
            m_report.Check(!ok && badHex, "Parse: a color name is not a hex");

            ok = ViewerColorChatHelper.TryParse("!color #12345", out color, out emission, out badHex);
            m_report.Check(!ok && badHex, "Parse: 5 digits");

            ok = ViewerColorChatHelper.TryParse("!color #1234567", out color, out emission, out badHex);
            m_report.Check(!ok && badHex, "Parse: 7 digits");

            ok = ViewerColorChatHelper.TryParse("!color #FF0000 nope", out color, out emission, out badHex);
            m_report.Check(!ok && badHex, "Parse: a bad second value");
        }

        private void TestFindOrAdd()
        {
            List<ViewerEntry> viewers = new List<ViewerEntry> { new ViewerEntry { name = "Alice", color = "#111111" } };

            ViewerEntry alice = ViewerStore.FindOrAdd(viewers, "", "alice");
            m_report.Check(viewers.Count == 1 && alice.color == "#111111", "Viewer: found by name, any case");

            ViewerEntry bob = ViewerStore.FindOrAdd(viewers, "", "Bob");
            m_report.Check(viewers.Count == 2 && bob.name == "bob" && viewers.Contains(bob), "Viewer: added with a lowercase name");

            ViewerEntry withId = ViewerStore.FindOrAdd(viewers, "1", "alice");
            m_report.Check(viewers.Count == 2 && withId == alice && alice.id == "1", "Viewer: found by name, gets the ID");

            m_report.Check(ViewerStore.FindOrAdd(viewers, "1", "renamed") == alice && viewers.Count == 2, "Viewer: found by ID under another name");

            ViewerEntry other = ViewerStore.FindOrAdd(viewers, "2", "alice");
            m_report.Check(other != alice && other.id == "2" && viewers.Count == 3, "Viewer: another ID with the same name is another viewer");
        }

        private void TestLink()
        {
            List<ViewerEntry> viewers = new List<ViewerEntry> { new ViewerEntry { name = "alice", color = "#111111" } };

            m_report.Check(!ViewerStore.Link(viewers, "9", "nobody", "Nobody") && viewers.Count == 1, "Link: a viewer who isn't in the list is not added");
            m_report.Check(ViewerStore.Link(viewers, "1", "alice", "Alice") && viewers[0].id == "1", "Link: a viewer without an ID gets it");
            m_report.Check(!ViewerStore.Link(viewers, "1", "alice", "Alice"), "Link: nothing to change the second time");
            m_report.Check(ViewerStore.Link(viewers, "1", "Alice2", "Alice2") && viewers[0].name == "alice2" && viewers[0].color == "#111111", "Link: a rename keeps the colors");
            m_report.Check(!ViewerStore.Link(viewers, "2", "alice2", "Alice2") && viewers[0].id == "1", "Link: a known ID is never replaced through the name");

            viewers.Add(new ViewerEntry { name = "alice3", color = "#222222", banned = true });
            m_report.Check(ViewerStore.Link(viewers, "1", "alice3", "Alice3") && viewers.Count == 1 && viewers[0].name == "alice3"
                && viewers[0].banned && viewers[0].color == "#111111", "Link: old and new name become one viewer, the ban and the known viewer's colors stay");
        }

        private void TestClean()
        {
            List<ViewerEntry> viewers = ViewerStore.Clean(new List<ViewerEntry>
            {
                null,
                new ViewerEntry { name = " " },
                new ViewerEntry { name = " Alice " },
                new ViewerEntry { name = "alice", color = "#111111", banned = true },
                new ViewerEntry { id = "1", name = "bob" },
                new ViewerEntry { id = "1", name = "bob2" },
                new ViewerEntry { id = "2", name = "bob" }
            });

            m_report.Check(viewers.Count == 3, "Clean: empty and double viewers are gone");
            m_report.Check(viewers[0].name == "alice" && viewers[0].color == "#111111" && viewers[0].banned, "Clean: lowercase name, the double's color and ban are kept");
            m_report.Check(viewers[1].id == "1" && viewers[2].id == "2", "Clean: two IDs with the same name stay two viewers");
        }

        private void TestSetColors()
        {
            ViewerEntry entry = new ViewerEntry();
            ViewerColorChatHelper.SetColors(entry, "#FF0000", null);
            m_report.Check(entry.color == "#FF0000" && entry.emissionColor == "", "Colors: one hex on a new viewer, emission follows");

            entry = new ViewerEntry { color = "#111111", emissionColor = "#222222" };
            ViewerColorChatHelper.SetColors(entry, "#FF0000", null);
            m_report.Check(entry.color == "#FF0000" && entry.emissionColor == "#222222", "Colors: one hex keeps an emission of its own");

            entry = new ViewerEntry { color = "#111111", emissionColor = "#111111" };
            ViewerColorChatHelper.SetColors(entry, "#FF0000", null);
            m_report.Check(entry.emissionColor == "", "Colors: one hex, emission the same as the old color follows");

            entry = new ViewerEntry { color = "#111111", emissionColor = "" };
            ViewerColorChatHelper.SetColors(entry, "#FF0000", null);
            m_report.Check(entry.emissionColor == "", "Colors: one hex, empty emission stays empty");

            entry = new ViewerEntry { color = "#111111", emissionColor = "#222222" };
            ViewerColorChatHelper.SetColors(entry, "#FF0000", "#0000FF");
            m_report.Check(entry.color == "#FF0000" && entry.emissionColor == "#0000FF", "Colors: two hexes set both");

            entry = new ViewerEntry { color = "#111111", emissionColor = "#222222" };
            ViewerColorChatHelper.SetColors(entry, "#FF0000", "#FF0000");
            m_report.Check(entry.emissionColor == "", "Colors: two same hexes, emission follows");
        }

        // Its own instance: the real "!color" cooldown is not touched.
        private void TestCooldown()
        {
            ChatCooldown cooldown = new ChatCooldown(10f);

            m_report.Check(cooldown.TryUse("alice", 100f), "Cooldown: first use passes");
            m_report.Check(!cooldown.TryUse("alice", 105f), "Cooldown: same viewer within 10 s is refused");
            m_report.Check(!cooldown.TryUse("ALICE", 106f), "Cooldown: name case ignored");
            m_report.Check(cooldown.TryUse("bob", 106f), "Cooldown: another viewer is not affected");
            m_report.Check(cooldown.TryUse("alice", 110f), "Cooldown: passes again after 10 s");
            m_report.Check(!cooldown.TryUse("alice", 115f), "Cooldown: a refused use doesn't move the wait, a passed one does");
        }
    }
}
