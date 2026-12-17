using System;
using Jotunn.Entities;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// Automated self-test of the claim logic that needs no creature or network: reading a 1.0.2 claim from its old text,
    /// and the name the owner saves on a claimed or released creature. Touches no creature or ZDO. Safe to run repeatedly.
    /// </summary>
    internal class TestClaimsCommand : ConsoleCommand
    {
        public override string Name => "WBTITestClaims";
        public override string Help => "Runs an automated self-test of the claim logic that needs no creature: reading 1.0.2 claims, which viewer a claim or chat message is, the saved name on a claim and a release, and which \"!claim\" the owner turns down. Touches nothing real.";

        private SelfTestReport m_report;

        public override void Run(string[] args)
        {
            m_report = new SelfTestReport("WBTI");
            m_report.LogHeader("Claims");

            try
            {
                TestOldClaimText();
                TestViewerIdentity();
                TestClaimedTamedName();
                TestReleasedTamedName();
                TestTurnsDownChatClaim();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] Claims self-test threw before finishing: {e}");
            }

            m_report.LogSummary("Claims");
        }

        // MIGRATION(1.0.3): 1.0.2 claims. The shape 1.0.2 saved: "<name>|||False|<permanent>|".
        private void TestOldClaimText()
        {
            m_report.Check(ClaimData.ParseOldClaimText("alice|||False|True|") == "alice", "Old claim: plain name");
            m_report.Check(ClaimData.ParseOldClaimText("alice|||False|False|") == "alice", "Old claim: timed");
            m_report.Check(ClaimData.ParseOldClaimText("a|b|||False|True|") == "a|b", "Old claim: name with a '|'");
            m_report.Check(ClaimData.ParseOldClaimText("") == null, "Old claim: empty text");
            m_report.Check(ClaimData.ParseOldClaimText(null) == null, "Old claim: no text");
            m_report.Check(ClaimData.ParseOldClaimText("|||False|True|") == null, "Old claim: empty name");
            m_report.Check(ClaimData.ParseOldClaimText("alice|||True|True|") == null, "Old claim: True where False belongs");
            m_report.Check(ClaimData.ParseOldClaimText("alice|||False|maybe|") == null, "Old claim: permanence not a bool");
            m_report.Check(ClaimData.ParseOldClaimText("alice|||False|True|x") == null, "Old claim: text after the last '|'");

            // A 1.0.2 creature: "viewer|title|prefab|ignoreWard|following|summonedPrefab".
            m_report.Check(ClaimData.ParseOldClaimText("bob|My redeem|Boar|False|True|") == null, "Old claim: a 1.0.2 creature is not a claim");
        }

        // Which viewer a claim, a redeem creature or a chat message is: by Twitch ID, by name only where an ID is missing.
        private void TestViewerIdentity()
        {
            m_report.Check(ViewerIdentity.Same("1", "Alice", "1", "Alicia"), "Identity: same ID, other name = same viewer");
            m_report.Check(!ViewerIdentity.Same("1", "Alice", "2", "Alice"), "Identity: other ID, same name = another viewer");
            m_report.Check(ViewerIdentity.Same("", "alice", "1", "Alice"), "Identity: one without ID, name ignoring capitals");
            m_report.Check(!ViewerIdentity.Same("", "alice", "1", "Bob"), "Identity: one without ID, other name");
            m_report.Check(ViewerIdentity.Same("", "alice", "", "ALICE"), "Identity: both without ID, name ignoring capitals");
            m_report.Check(!ViewerIdentity.Same("", "", "", ""), "Identity: no ID and no name is nobody");

            TwitchChatMessage chat = new TwitchChatMessage("1", "alice", "Alicia", "m1", "", "hi");

            m_report.Check(ViewerIdentity.Matches("1", "Bob", chat), "Chat: matched by ID, whatever the name");
            m_report.Check(!ViewerIdentity.Matches("2", "Alicia", chat), "Chat: another ID, same name");
            m_report.Check(ViewerIdentity.Matches("", "ALICE", chat), "Chat: without ID, by login");
            m_report.Check(ViewerIdentity.Matches("", "alicia", chat), "Chat: without ID, by display name");
            m_report.Check(!ViewerIdentity.Matches("", "bob", chat), "Chat: without ID, another name");
        }

        private void TestClaimedTamedName()
        {
            m_report.Check(ClaimHelper.ClaimedTamedName(new ClaimData { userName = "alice" }) == "alice", "Claimed name: viewer's name without a shown name");
            m_report.Check(ClaimHelper.ClaimedTamedName(new ClaimData { userName = "alice", displayName = "" }) == "alice", "Claimed name: empty shown name");
            m_report.Check(ClaimHelper.ClaimedTamedName(new ClaimData { userName = "alice", displayName = "alice [2]" }) == "alice [2]", "Claimed name: numbered name");
        }

        private void TestReleasedTamedName()
        {
            m_report.Check(ClaimHelper.ReleasedTamedName("Bob", isCreature: true, pieceName: "") == "Bob", "Released name: a tame gets its earlier name back");
            m_report.Check(ClaimHelper.ReleasedTamedName("", isCreature: true, pieceName: "") == "", "Released name: a creature without one shows its species name");
            m_report.Check(ClaimHelper.ReleasedTamedName(null, isCreature: true, pieceName: "") == "", "Released name: no saved name");
            m_report.Check(ClaimHelper.ReleasedTamedName("", isCreature: false, pieceName: "$piece_rocky") == "$piece_rocky", "Released name: a Rocky without one gets its piece name");
            m_report.Check(ClaimHelper.ReleasedTamedName("Pebble", isCreature: false, pieceName: "$piece_rocky") == "Pebble", "Released name: a Rocky gets its earlier name back");
        }

        // What the owner does with a claim request: true = turned down.
        private void TestTurnsDownChatClaim()
        {
            ClaimData unclaimed = new ClaimData();
            ClaimData timedByAlice = new ClaimData { userId = "1", userName = "Alice", channelId = "123", permanent = false };
            ClaimData permanentByAlice = new ClaimData { userId = "1", userName = "Alice", permanent = true };

            // MIGRATION(1.0.3): a claim saved before claims had IDs.
            ClaimData oldTimedByAlice = new ClaimData { userName = "alice", channelId = "123", permanent = false };

            m_report.Check(!ClaimHelper.TurnsDownChatClaim(permanent: true, "2", "Bob", timedByAlice, tamed: true), "Turn down: \"claim:\" is never turned down");
            m_report.Check(!ClaimHelper.TurnsDownChatClaim(permanent: false, "2", "Bob", unclaimed, tamed: false), "Turn down: \"!claim\" on an unclaimed wild creature is applied");
            m_report.Check(ClaimHelper.TurnsDownChatClaim(permanent: false, "2", "Bob", unclaimed, tamed: true), "Turn down: \"!claim\" on a tame");
            m_report.Check(ClaimHelper.TurnsDownChatClaim(permanent: false, "2", "Bob", timedByAlice, tamed: false), "Turn down: \"!claim\" on another viewer's claim");
            m_report.Check(ClaimHelper.TurnsDownChatClaim(permanent: false, "1", "Alice", permanentByAlice, tamed: false), "Turn down: \"!claim\" on a permanent claim");
            m_report.Check(!ClaimHelper.TurnsDownChatClaim(permanent: false, "1", "Alice", timedByAlice, tamed: false), "Turn down: \"!claim\" by the same viewer on their timed claim is applied");
            m_report.Check(!ClaimHelper.TurnsDownChatClaim(permanent: false, "1", "Alicia", timedByAlice, tamed: false), "Turn down: same ID under a new name is the same viewer");
            m_report.Check(ClaimHelper.TurnsDownChatClaim(permanent: false, "2", "Alice", timedByAlice, tamed: false), "Turn down: another ID with the same name is another viewer");
            m_report.Check(!ClaimHelper.TurnsDownChatClaim(permanent: false, "1", "Alice", oldTimedByAlice, tamed: false), "Turn down: a claim without ID matches the same viewer by name");
        }
    }
}
