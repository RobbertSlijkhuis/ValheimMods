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
        public override string Help => "Runs an automated self-test of the claim logic that needs no creature: reading 1.0.2 claims, the saved name on a claim and a release, and which \"!claim\" the owner turns down. Touches nothing real.";

        private SelfTestReport m_report;

        public override void Run(string[] args)
        {
            m_report = new SelfTestReport("WBTI");
            m_report.LogHeader("Claims");

            try
            {
                TestOldClaimText();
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
            ClaimData timedByAlice = new ClaimData { userName = "alice", channelId = "123", permanent = false };
            ClaimData permanentByAlice = new ClaimData { userName = "alice", permanent = true };

            m_report.Check(!ClaimHelper.TurnsDownChatClaim(permanent: true, "bob", timedByAlice, tamed: true), "Turn down: \"claim:\" is never turned down");
            m_report.Check(!ClaimHelper.TurnsDownChatClaim(permanent: false, "bob", unclaimed, tamed: false), "Turn down: \"!claim\" on an unclaimed wild creature is applied");
            m_report.Check(ClaimHelper.TurnsDownChatClaim(permanent: false, "bob", unclaimed, tamed: true), "Turn down: \"!claim\" on a tame");
            m_report.Check(ClaimHelper.TurnsDownChatClaim(permanent: false, "bob", timedByAlice, tamed: false), "Turn down: \"!claim\" on another viewer's claim");
            m_report.Check(ClaimHelper.TurnsDownChatClaim(permanent: false, "alice", permanentByAlice, tamed: false), "Turn down: \"!claim\" on a permanent claim");
            m_report.Check(!ClaimHelper.TurnsDownChatClaim(permanent: false, "alice", timedByAlice, tamed: false), "Turn down: \"!claim\" by the same viewer on their timed claim is applied");
        }
    }
}
