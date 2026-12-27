using System;
using Jotunn.Entities;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    /// <summary>
    /// Automated self-test of the death credit logic that needs no hit or death: the redeemer inside a hit, what is handed
    /// down, the time windows, and which poison counts. Touches no object, player or leaderboard. Safe to run repeatedly.
    /// </summary>
    internal class TestDeathCreditCommand : ConsoleCommand
    {
        public override string Name => "WBTITestDeathCredit";
        public override string Help => "Runs an automated self-test of the death credit logic: the redeemer inside a hit, what a redeem's objects hand down, the time windows and which poison counts. Touches nothing real.";

        private SelfTestReport m_report;

        public override void Run(string[] args)
        {
            m_report = new SelfTestReport("WBTI");
            m_report.LogHeader("Death credit");

            try
            {
                TestHitCredit();
                TestHandedDown();
                TestExpiry();
                TestCauseWindows();
                TestSpell();
                TestPoison();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] Death credit self-test threw before finishing: {e}");
            }

            m_report.LogSummary("Death credit");
        }

        private void TestHitCredit()
        {
            RedeemCredit? credit = SendHit(new RedeemSource(new RedeemCredit("123", "My | redeem")), out HitData hit, out bool aligned);

            m_report.Check(credit.HasValue && credit.Value.Id == "123" && credit.Value.Title == "My | redeem", "Hit: carries the redeemer and title");
            m_report.Check(hit.m_damage.m_fire == 12f && hit.m_pushForce == 3f && hit.m_hitType == HitData.HitType.EnemyHit, "Hit: the hit itself is unchanged");
            m_report.Check(aligned, "Hit: what follows it in the message is still readable (with a redeemer)");

            credit = SendHit(null, out _, out aligned);
            m_report.Check(!credit.HasValue, "Hit: nobody when no redeem object is acting");
            m_report.Check(aligned, "Hit: what follows it in the message is still readable (without a redeemer)");

            credit = SendHit(new RedeemSource(null, damageMultiplier: 2f), out _, out _);
            m_report.Check(!credit.HasValue, "Hit: nobody when the acting object has no redeemer");
        }

        // A hit dealt while this object acts, as the receiving game reads it.
        private static RedeemCredit? SendHit(RedeemSource acting, out HitData received, out bool aligned)
        {
            HitData sent = new HitData();
            sent.m_damage.m_fire = 12f;
            sent.m_pushForce = 3f;
            sent.m_hitType = HitData.HitType.EnemyHit;

            ZPackage pkg = new ZPackage();
            RedeemSourceHelper.Begin(acting);

            try
            {
                sent.Serialize(ref pkg);
            }
            finally
            {
                RedeemSourceHelper.End();
            }

            pkg.Write("end");
            pkg.SetPos(0);

            received = new HitData();
            received.Deserialize(ref pkg);
            aligned = pkg.ReadString() == "end";

            return RedeemSourceHelper.CreditOf(received);
        }

        private void TestHandedDown()
        {
            RedeemProtection protection = new RedeemProtection(damageStructures: false, damageShips: true, damageBosses: false);
            RedeemProtection? read = RedeemProtection.FromInt(protection.ToInt());

            m_report.Check(read.HasValue && !read.Value.DamageStructures && read.Value.DamageShips && !read.Value.DamageBosses, "Handed down: protection settings survive saving");
            m_report.Check(new RedeemProtection(false, false, false).ToInt() != 0, "Handed down: \"damages nothing\" isn't saved as \"no settings\"");
            m_report.Check(!RedeemProtection.FromInt(0).HasValue, "Handed down: nothing saved = no settings");

            RedeemSource source = new RedeemSource(new RedeemCredit("123", "Meteor"), 0L, protection, 2f, "fire: 10", "id");
            RedeemSource part = source.WithoutDamage();

            m_report.Check(part.DamageYaml == "" && part.Credit.HasValue && part.Protection.HasValue && part.DamageMultiplier == 2f, "Handed down: a part of a log gets everything but the damage");

            RedeemSource broken = source.CreditOnly(5000L);

            m_report.Check(broken.Credit.HasValue && broken.CreditUntilMs == 5000L, "Handed down: what comes out of a hit object credits for a while");
            m_report.Check(broken.DamageYaml == "" && !broken.Protection.HasValue && broken.DamageMultiplier == 1f, "Handed down: what comes out of a hit object keeps its own damage");
            m_report.Check(broken.CreditOnly(9000L).CreditUntilMs == 5000L, "Handed down: that time is never extended");
            m_report.Check(new RedeemSource(null, 0L, protection).CreditOnly(5000L) == null, "Handed down: nothing without a redeemer");
        }

        private void TestExpiry()
        {
            long until = 1000L + RedeemSourceHelper.BrokenObjectCreditMs;

            m_report.Check(RedeemSourceHelper.BrokenObjectCreditMs == 10000L, "Falling tree: credits for 10 s");
            m_report.Check(!TwitchBasePersistentData.IsExpired(until, until), "Falling tree: still counts at the end time");
            m_report.Check(TwitchBasePersistentData.IsExpired(until, until + 1L), "Falling tree: no longer counts after it");
            m_report.Check(!TwitchBasePersistentData.IsExpired(0L, long.MaxValue), "A redeem's own object: counts for as long as it exists");
        }

        private void TestCauseWindows()
        {
            DeathCreditHelper.TimedCredit older = Cause("1", 100f);
            DeathCreditHelper.TimedCredit newer = Cause("2", 102f);
            float window = DeathCreditHelper.FallCauseWindow;

            m_report.Check(DeathCreditHelper.LatestWithin(103f, window, older, null, newer) == newer, "Fall: the latest cause counts");
            m_report.Check(DeathCreditHelper.LatestWithin(105f, window, older) == older, "Fall: a cause 5 s ago still counts");
            m_report.Check(DeathCreditHelper.LatestWithin(105.1f, window, older) == null, "Fall: a cause longer ago doesn't");
            m_report.Check(DeathCreditHelper.LatestWithin(100f, window, null, null, null) == null, "Fall: no cause, nobody");
        }

        private void TestSpell()
        {
            DeathCreditHelper.TimedCredit cause = Cause("1", 100f);

            DeathCreditHelper.CauseSpell swim = new DeathCreditHelper.CauseSpell();
            m_report.Check(swim.Tick(102f, null, cause, null, out DeathCreditHelper.TimedCredit taken) && taken == cause, "Swim: takes a cause from just before it");

            for (float now = 102.5f; now <= 120f; now += 0.5f)
                swim.Tick(now, null, cause, null, out taken);

            m_report.Check(swim.ActiveCause(120f) == cause, "Swim: keeps it for the whole swim");
            m_report.Check(swim.ActiveCause(125f) == null, "Swim: over once out of the water");
            m_report.Check(swim.Tick(125f, null, cause, null, out taken) && taken == null, "Swim: the next swim doesn't take an old cause");

            DeathCreditHelper.CauseSpell late = new DeathCreditHelper.CauseSpell();
            late.Tick(103.5f, cause, null, null, out taken);
            m_report.Check(taken == null, "Swim: a cause more than 3 s before it doesn't count");
        }

        private void TestPoison()
        {
            m_report.Check(DeathCreditHelper.ReplacesPoison(10f, 0f), "Poison: the first one counts");
            m_report.Check(DeathCreditHelper.ReplacesPoison(10f, 10f), "Poison: an equally strong one takes over");
            m_report.Check(!DeathCreditHelper.ReplacesPoison(9f, 10f), "Poison: a weaker one changes nothing");
        }

        private static DeathCreditHelper.TimedCredit Cause(string id, float time)
        {
            return new DeathCreditHelper.TimedCredit { Credit = new RedeemCredit(id, "Test"), Time = time };
        }
    }
}
