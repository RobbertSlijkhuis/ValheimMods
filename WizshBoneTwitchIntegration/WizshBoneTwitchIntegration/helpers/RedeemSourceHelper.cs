using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Passes a redeem's settings on to everything its objects cause. The game creates leftovers (a meteor's fire, cinder
    /// fires, the parts of a log) and hits without knowing about redeems, so the patches in RedeemSourcePatchesWBTI note
    /// which object is acting while the game's own method runs (<see cref="Current"/>):
    /// - an object created meanwhile gets the settings in its ZDO before any of our components on it wake up
    ///   (<see cref="HandDown"/>), so every game reads the same and nothing has to be searched for afterwards;
    /// - a hit dealt meanwhile carries the redeemer to the game that receives it (<see cref="WriteHitCredit"/>).
    ///
    /// The redeem's damage only goes to what the redeem's own objects create (Projectile.m_spawnOnHit, SpawnAbility, ...).
    /// What comes out of an object that was hit keeps its own damage and only gives the credit for a while
    /// (<see cref="BeginReceivedRpc"/>, <see cref="BeginBrokenByHit"/>).
    /// </summary>
    internal static class RedeemSourceHelper
    {
        /// <summary>How long something that came out of a hit object (a falling tree) still credits the redeemer.</summary>
        public const long BrokenObjectCreditMs = 10000L;

        private static readonly Stack<RedeemSource> s_acting = new Stack<RedeemSource>();

        private class HitCredit
        {
            public RedeemCredit Credit;
        }

        // The redeemer a received hit carried. Kept with the hit object, so it disappears with it.
        private static readonly ConditionalWeakTable<HitData, HitCredit> s_hitCredits = new ConditionalWeakTable<HitData, HitCredit>();

        /// <summary>The redeem object acting right now, null when none is (or something that isn't from a redeem acts).</summary>
        public static RedeemSource Current => s_acting.Count > 0 ? s_acting.Peek() : null;

        /// <summary>World time in ms, the same on every game. 0 without a session.</summary>
        public static long NowMs => ZNet.instance != null ? (long)(ZNet.instance.GetTimeSeconds() * 1000.0) : 0L;

        public static void Reset() => s_acting.Clear();

        // ── who is acting ────────────────────────────────────────────────────

        /// <summary>
        /// Every Begin has its own <see cref="End"/>. Null is pushed too: it hides the outer object, so a hit or an object
        /// that has nothing to do with a redeem doesn't get one's settings.
        /// </summary>
        public static void Begin(RedeemSource source) => s_acting.Push(source);

        public static void End()
        {
            if (s_acting.Count > 0)
                s_acting.Pop();
        }

        /// <summary>
        /// A tree or log is hit, and may fall or break into parts. A redeem's own log passes its settings on, without the
        /// redeem's damage; otherwise whoever dealt the hit is credited for a while.
        /// </summary>
        public static void BeginBrokenByHit(Component target, HitData hit)
        {
            RedeemSource own = FromObject(target);

            if (own != null)
            {
                Begin(own.WithoutDamage());
                return;
            }

            RedeemCredit? credit = CreditOf(hit);
            Begin(credit.HasValue ? new RedeemSource(credit, NowMs + BrokenObjectCreditMs) : null);
        }

        /// <summary>
        /// An object handles a message (e.g. the hit it just got). On the game that owns both objects this runs inside the
        /// redeem object's own method, and what the hit object creates now isn't made by the redeem.
        /// </summary>
        public static bool BeginReceivedRpc()
        {
            RedeemSource outer = Current;

            if (outer == null)
                return false;

            Begin(outer.CreditOnly(NowMs + BrokenObjectCreditMs));
            return true;
        }

        /// <summary>
        /// The same for a coroutine: it runs on after the method that started it, so the source is noted around each step.
        /// </summary>
        public static IEnumerator RunAs(RedeemSource source, IEnumerator routine)
        {
            return source == null ? routine : new ActingRoutine(source, routine);
        }

        private class ActingRoutine : IEnumerator
        {
            private readonly RedeemSource m_source;
            private readonly IEnumerator m_routine;

            public ActingRoutine(RedeemSource source, IEnumerator routine)
            {
                m_source = source;
                m_routine = routine;
            }

            public object Current => m_routine.Current;

            public bool MoveNext()
            {
                Begin(m_source);

                try
                {
                    return m_routine.MoveNext();
                }
                finally
                {
                    End();
                }
            }

            public void Reset() => m_routine.Reset();
        }

        // ── what an object hands down ────────────────────────────────────────

        /// <summary>
        /// What this object hands down, null when it isn't from a redeem. Read from the ZDO, not from our components: a
        /// CinderSpawner with m_spawnOnAwake already creates things before those have woken up.
        /// </summary>
        public static RedeemSource FromObject(Component source)
        {
            ZNetView view = source != null ? source.GetComponentInParent<ZNetView>() : null;

            if (view == null || !view.IsValid())
                return null;

            Character character = view.GetComponent<Character>();

            if (character != null)
                return FromCreature(character);

            ZDO zdo = view.GetZDO();
            RedeemCredit? credit = TwitchBasePersistentData.ReadCredit(zdo, out long creditUntilMs);
            RedeemProtection? protection = DamageHelper.GetProtection(view.gameObject);

            // Cinder fires keep the game's own damage, also those of a creature.
            float multiplier = source is Fire ? 1f : TwitchBasePersistentData.ReadHandedDownMultiplier(zdo);

            // Only these create something that is part of the redeem's own attack.
            bool passesDamage = source is Projectile || source is Aoe || source is SpawnAbility;
            string damageYaml = passesDamage ? TwitchPersistentDamage.ReadSaved(zdo) : "";
            string redeemId = damageYaml != "" ? TwitchBasePersistentData.ReadRedeemId(zdo) : "";

            RedeemSource result = new RedeemSource(credit, creditUntilMs, protection, multiplier, damageYaml, redeemId);
            return result.IsEmpty ? null : result;
        }

        /// <summary>What a redeem's creature hands down, null for a player, a wild creature or one claimed in chat.</summary>
        public static RedeemSource FromCreature(Character creature)
        {
            if (creature == null || creature is Player)
                return null;

            TwitchCreatureClaim claim = creature.GetComponent<TwitchCreatureClaim>();

            if (claim == null || !claim.m_isSpawn)
                return null;

            ZNetView view = creature.GetComponent<ZNetView>();
            RedeemCredit? credit = view != null && view.IsValid() ? TwitchBasePersistentData.ReadCredit(view.GetZDO(), out _) : null;

            TwitchCreaturePersistentData data = creature.GetComponent<TwitchCreaturePersistentData>();
            RedeemProtection? protection = null;

            // The creature setting covers ships too (DamagePatchesWBTI.WearNTearDamage_Prefix). It has none for bosses.
            if (data != null && !data.m_allowDamageStructures)
                protection = new RedeemProtection(damageStructures: false, damageShips: false, damageBosses: true);

            RedeemSource result = new RedeemSource(credit, 0L, protection, data != null ? data.DamageMultiplier : 1f);
            return result.IsEmpty ? null : result;
        }

        /// <summary>
        /// An object was just created: if a redeem object is acting, the new one gets its settings. Called right after
        /// ZNetView.Awake, where this game owns the new object and none of our components on it have read the ZDO yet.
        /// </summary>
        public static void HandDown(ZNetView created)
        {
            RedeemSource source = Current;

            if (source == null || source.IsEmpty || created == null || created.GetZDO() == null || !CanReceive(created.gameObject))
                return;

            ZDO zdo = created.GetZDO();
            TwitchBasePersistentData.WriteHandedDown(zdo, source);

            bool withDamage = source.DamageYaml != "" && CanHaveDamage(created.gameObject);

            if (withDamage)
                TwitchPersistentDamage.WriteHandedDown(zdo, source.DamageYaml, source.RedeemId);

            // It applies the damage when it wakes up; it is added to every prefab ZNetScene knows.
            if (withDamage && created.GetComponent<TwitchBasePersistentData>() == null)
                Jotunn.Logger.LogWarning($"[WBTI] '{created.name}' has no TwitchBasePersistentData, so it keeps its own damage instead of the redeem's.");

            Jotunn.Logger.LogWarning($"[WBTI] Death credit: '{created.name}' comes from {(source.Credit.HasValue ? source.Credit.Value.ToString() : "nobody")}"
                + $"{(source.CreditUntilMs != 0L ? " (for a while)" : "")}, redeem damage: {withDamage}.");
        }

        // Only what can hurt, or create something that can. Never a creature: TwitchCreatureClaim takes the redeemer as
        // the viewer whose chat it shows. Creatures and pieces of a redeem are set up by the code that spawns them.
        private static bool CanReceive(GameObject created)
        {
            if (created.GetComponent<Character>() != null || created.GetComponent<ItemDrop>() != null)
                return false;

            return Has<Fire>(created) || Has<Cinder>(created) || Has<CinderSpawner>(created) || CanHaveDamage(created);
        }

        // What TwitchPersistentDamage can set the damage of, or that creates such an object. Never a cinder fire: those
        // keep the game's own damage (decided).
        private static bool CanHaveDamage(GameObject created)
        {
            if (Has<Fire>(created) || Has<Cinder>(created))
                return false;

            return Has<Aoe>(created) || Has<Projectile>(created) || Has<ImpactEffect>(created) || Has<SpawnAbility>(created);
        }

        private static bool Has<T>(GameObject gameObject) where T : Component
        {
            return gameObject.GetComponentInChildren<T>(true) != null;
        }

        // ── the redeemer inside a hit ────────────────────────────────────────

        /// <summary>
        /// Whoever is to be credited for this hit: what it carried when it was received, otherwise the redeem creature
        /// that attacked. Null for nobody.
        /// </summary>
        public static RedeemCredit? CreditOf(HitData hit)
        {
            if (hit == null)
                return null;

            if (s_hitCredits.TryGetValue(hit, out HitCredit carried))
                return carried.Credit;

            return FromCreature(hit.GetAttacker())?.Credit;
        }

        /// <summary>
        /// After HitData.Serialize: every Damage call sends its hit to the game that owns the target, this one included,
        /// and runs inside the method of the object that hits. All games read what is added here (ReadHitCredit), so they
        /// all need the same build.
        /// </summary>
        public static void WriteHitCredit(HitData hit, ZPackage pkg)
        {
            RedeemCredit? credit = null;

            try
            {
                credit = CreditOf(hit) ?? Current?.Credit;
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Could not find out who to credit for a hit: " + e);
            }

            // Always written: the receiving game always reads it.
            pkg.Write(credit.HasValue);

            if (!credit.HasValue)
                return;

            pkg.Write(credit.Value.Id);
            pkg.Write(credit.Value.Title);
        }

        /// <summary>After HitData.Deserialize.</summary>
        public static void ReadHitCredit(HitData hit, ZPackage pkg)
        {
            if (!pkg.ReadBool())
                return;

            string id = pkg.ReadString();
            string title = pkg.ReadString();

            s_hitCredits.Remove(hit);
            s_hitCredits.Add(hit, new HitCredit { Credit = new RedeemCredit(id, title) });
        }
    }
}
