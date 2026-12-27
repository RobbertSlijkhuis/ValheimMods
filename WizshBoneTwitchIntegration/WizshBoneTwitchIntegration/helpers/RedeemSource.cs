using System;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>Who to credit: the redeemer's Twitch ID and the redeem's raw title (what the leaderboard keys on).</summary>
    internal readonly struct RedeemCredit
    {
        public readonly string Id;
        public readonly string Title;

        public RedeemCredit(string id, string title)
        {
            Id = id;
            Title = title ?? "";
        }

        public override string ToString() => $"{Id} / '{Title}'";
    }

    /// <summary>What a redeem's object may damage: its "Damage structures" / "Damage ships" / "Damage bosses" settings.</summary>
    internal readonly struct RedeemProtection
    {
        public readonly bool DamageStructures;
        public readonly bool DamageShips;
        public readonly bool DamageBosses;

        public RedeemProtection(bool damageStructures, bool damageShips, bool damageBosses)
        {
            DamageStructures = damageStructures;
            DamageShips = damageShips;
            DamageBosses = damageBosses;
        }

        private const int IsSet = 1;
        private const int StructuresBit = 2;
        private const int ShipsBit = 4;
        private const int BossesBit = 8;

        /// <summary>As saved in a ZDO; never 0, which stands for "no settings".</summary>
        public int ToInt()
        {
            return IsSet | (DamageStructures ? StructuresBit : 0) | (DamageShips ? ShipsBit : 0) | (DamageBosses ? BossesBit : 0);
        }

        public static RedeemProtection? FromInt(int saved)
        {
            if ((saved & IsSet) == 0)
                return null;

            return new RedeemProtection((saved & StructuresBit) != 0, (saved & ShipsBit) != 0, (saved & BossesBit) != 0);
        }
    }

    /// <summary>
    /// What an object of a redeem hands down to the objects it creates and the hits it deals
    /// (see <see cref="RedeemSourceHelper"/>). Never changed after it is made.
    /// </summary>
    internal class RedeemSource
    {
        /// <summary>Who redeemed it, null when nobody is to be credited.</summary>
        public readonly RedeemCredit? Credit;

        /// <summary>World time in ms until which the credit counts, 0 for as long as the object exists.</summary>
        public readonly long CreditUntilMs;

        /// <summary>Null when the redeem protects nothing.</summary>
        public readonly RedeemProtection? Protection;

        /// <summary>The damage multiplier of the redeem creature it comes from, 1 otherwise.</summary>
        public readonly float DamageMultiplier;

        /// <summary>The redeem's damage as saved by TwitchPersistentDamage, "" when it isn't handed down.</summary>
        public readonly string DamageYaml;

        /// <summary>The id of the redeem the damage belongs to (RedeemData.id), "" without damage.</summary>
        public readonly string RedeemId;

        public RedeemSource(RedeemCredit? credit, long creditUntilMs = 0L, RedeemProtection? protection = null, float damageMultiplier = 1f, string damageYaml = "", string redeemId = "")
        {
            Credit = credit;
            CreditUntilMs = credit.HasValue ? creditUntilMs : 0L;
            Protection = protection;
            DamageMultiplier = damageMultiplier;
            DamageYaml = damageYaml ?? "";
            RedeemId = redeemId ?? "";
        }

        public bool IsEmpty => !Credit.HasValue && !Protection.HasValue && DamageMultiplier == 1f && DamageYaml == "";

        /// <summary>The same without the redeem's damage: for the parts a redeem's log breaks into.</summary>
        public RedeemSource WithoutDamage()
        {
            return new RedeemSource(Credit, CreditUntilMs, Protection, DamageMultiplier);
        }

        /// <summary>
        /// Only the credit, until the given time at the latest: for what comes out of an object that was hit (a falling
        /// tree). It isn't made by the redeem itself, so it keeps its own damage. Null without a credit.
        /// </summary>
        public RedeemSource CreditOnly(long untilMs)
        {
            if (!Credit.HasValue)
                return null;

            return new RedeemSource(Credit, CreditUntilMs == 0L ? untilMs : Math.Min(CreditUntilMs, untilMs));
        }
    }
}
