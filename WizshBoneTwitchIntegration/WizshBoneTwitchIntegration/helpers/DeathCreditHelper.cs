using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Credits a death of the streamer to the viewer and redeem that caused it (counted by
    /// <see cref="LeaderboardHelper.RecordDeath"/>). Only the killing blow counts, and only what
    /// can be matched exactly is credited - everything else (vanilla kills, other players,
    /// drowning with no redeem cause) stays uncredited.
    ///
    /// Every damage that reaches the local player gets its credit resolved in
    /// <c>Character.ApplyDamage</c>'s prefix (<see cref="OnApplyDamagePrefix"/>) and committed in
    /// its postfix only if that hit became <c>m_lastHit</c> (<see cref="OnApplyDamagePostfix"/>) -
    /// so the committed credit always belongs to the last damage that landed, and
    /// <see cref="OnLocalPlayerDeath"/> just reads it.
    ///
    /// Where the credit comes from (see <see cref="Resolve"/>):
    /// - a status effect's own damage: the credit stored on that one effect;
    /// - any other hit: the redeemer it carries, put in by the game that dealt it, whichever game that is
    ///   (<see cref="RedeemSourceHelper.WriteHitCredit"/>);
    /// - damage nobody deals (a fall, drowning, lava): the redeem that got the player into it shortly before - a terrain
    ///   edit or its reset, a knockback, or a boat or floor destroyed under them.
    ///
    /// The causes are noted on the streamer's own game. A destroyed boat or floor is the only one another game has to tell
    /// it about (<see cref="AnnounceDestroyed"/>).
    /// </summary>
    internal static class DeathCreditHelper
    {
        internal class TimedCredit
        {
            public RedeemCredit Credit;
            public float Time;
        }

        // A fall within this long of its cause (terrain edit/reset, knockback, destroyed floor) is credited to it. Edits
        // are capped at 8 m, so any fall they cause happens within a couple of seconds.
        internal const float FallCauseWindow = 5f;

        // Getting into water or lava only takes a redeem cause from this long before it - running
        // 8 s first and then jumping in is not a cause.
        internal const float SpellCauseWindow = 3f;

        // Swimming (or lava) counts as one continuous spell while ticks keep coming within this long.
        private const float SpellGap = 1f;
        private const float SpellActiveWindow = 1.5f;

        // A destroyed boat or piece is only announced with a player this close to its middle, who could be on it. Keeps a
        // redeem that breaks a whole base from sending a message for every piece.
        private const float AnnounceRadiusShip = 20f;
        private const float AnnounceRadiusPiece = 10f;
        private const string DestroyedRpcName = "WBTI_DeathCredit_Destroyed";

        // How long the "You died / Killed by" message stays fully visible, then its fade-out.
        private const float DeathMessageHold = 6f;
        private const float DeathMessageFade = 4f;

        private static readonly AccessTools.FieldRef<Character, HitData> s_lastHitRef =
            AccessTools.FieldRefAccess<Character, HitData>("m_lastHit");

        private static readonly FieldInfo s_envZoneTriggeredField = AccessTools.Field(typeof(EnvZone), "s_triggered");

        private static HitData s_candidateHit;
        private static RedeemCredit? s_candidate;
        private static string s_candidateSource;

        private static HitData s_committedHit;
        private static RedeemCredit? s_committed;
        private static string s_committedSource;

        // Set when the death was recorded on a viewer, consumed by the "You died" message.
        private static string s_killerName;

        /// <summary>Whose a status effect on the streamer is. See <see cref="s_effectCredits"/>.</summary>
        internal class EffectCredit
        {
            public RedeemCredit Credit;
        }

        // Stored on the effect instance itself, so it lives and dies with the effect: a later effect of the same kind
        // that has nothing to do with the redeem is another instance. Absent = nobody.
        private static readonly ConditionalWeakTable<StatusEffect, EffectCredit> s_effectCredits =
            new ConditionalWeakTable<StatusEffect, EffectCredit>();

        // The status effect of the local player that is being updated now: any damage meanwhile is its own.
        private static StatusEffect s_tickingEffect;

        // The hit currently inside RPC_Damage that can start a status effect - vanilla zeroes its fire/spirit/poison
        // damage before ApplyDamage and turns that into status effects afterwards.
        private static HitData s_incomingHit;
        private static bool s_incomingBurns;

        // The latest redeem cause of each kind.
        private static TimedCredit s_terrain;
        private static bool s_terrainFallEligible;
        private static TimedCredit s_knockback;
        private static TimedCredit s_destroyed;

        /// <summary>
        /// One stay in the water or in lava. It takes the redeem that got the player in when it starts, and keeps it until
        /// they have been out for <see cref="SpellGap"/>.
        /// </summary>
        internal class CauseSpell
        {
            private float m_lastTick = -100f;
            private TimedCredit m_cause;

            /// <summary>Every tick inside. True when a new stay starts, with the cause it took.</summary>
            public bool Tick(float now, TimedCredit terrain, TimedCredit knockback, TimedCredit destroyed, out TimedCredit cause)
            {
                bool started = now - m_lastTick > SpellGap;

                if (started)
                    m_cause = LatestWithin(now, SpellCauseWindow, terrain, knockback, destroyed);

                m_lastTick = now;
                cause = m_cause;
                return started;
            }

            /// <summary>The cause of the stay that is still going on, null for none.</summary>
            public TimedCredit ActiveCause(float now) => now - m_lastTick <= SpellActiveWindow ? m_cause : null;
        }

        private static CauseSpell s_swim = new CauseSpell();
        private static CauseSpell s_lava = new CauseSpell();

        /// <summary>Called on every Game.Awake so a fresh world/relog starts clean.</summary>
        public static void Reset()
        {
            RedeemSourceHelper.Reset();
            s_candidateHit = null;
            s_candidate = null;
            s_committedHit = null;
            s_committed = null;
            s_killerName = null;
            s_tickingEffect = null;
            s_incomingHit = null;
            s_terrain = null;
            s_knockback = null;
            s_destroyed = null;
            s_swim = new CauseSpell();
            s_lava = new CauseSpell();
        }

        // ── resolving each hit ───────────────────────────────────────────────

        public static void OnApplyDamagePrefix(Character target, HitData hit)
        {
            if (hit == null || target != Player.m_localPlayer)
                return;

            s_candidate = Resolve(hit, out s_candidateSource);
            s_candidateHit = hit;
        }

        public static void OnApplyDamagePostfix(Character target, HitData hit)
        {
            if (hit == null || target != Player.m_localPlayer || !ReferenceEquals(hit, s_candidateHit))
                return;

            // The game gives a drowning hit a push too, but straight down, which moves nobody (Character.ApplyPushback).
            bool pushes = hit.m_pushForce > 0f && hit.m_hitType != HitData.HitType.Drowning;

            // The push of a hit doesn't need its damage: one with only fire or poison deals none here.
            if (pushes && s_candidate.HasValue)
                s_knockback = NewCause(s_candidate.Value);

            // Only damage that actually landed (became m_lastHit) counts; zero-damage or post-death
            // hits never do.
            if (!ReferenceEquals(s_lastHitRef(target), hit))
                return;

            s_committedHit = hit;
            s_committed = s_candidate;
            s_committedSource = s_candidateSource;

            // A knockback is only a cause for a following fall or swim if a redeem delivered it; a later
            // vanilla knockback replaces it as the latest.
            if (pushes && !s_candidate.HasValue)
                s_knockback = null;
        }

        private static TimedCredit NewCause(RedeemCredit credit)
        {
            return new TimedCredit { Credit = credit, Time = Time.time };
        }

        private static RedeemCredit? Resolve(HitData hit, out string source)
        {
            source = null;

            // A status effect's own damage: whoever is on that effect, and nobody else.
            if (s_tickingEffect != null)
            {
                if (s_effectCredits.TryGetValue(s_tickingEffect, out EffectCredit effect))
                {
                    source = $"status effect {s_tickingEffect.name}";
                    return effect.Credit;
                }

                // The game's own Freezing effect, from a redeem's weather.
                RedeemCredit? weather = hit.m_hitType == HitData.HitType.Freezing ? WeatherCredit() : null;
                source = weather.HasValue ? "weather" : null;
                return weather;
            }

            RedeemCredit? credit = RedeemSourceHelper.CreditOf(hit);
            if (credit.HasValue)
            {
                source = hit.GetAttacker() != null ? "creature" : "hazard";
                return credit;
            }

            float now = Time.time;

            switch (hit.m_hitType)
            {
                // Only to who put the streamer in the water, not to an effect that costs stamina (decided).
                case HitData.HitType.Drowning:
                    return CauseCredit(s_swim.ActiveCause(now), "drowning", out source);

                case HitData.HitType.Fall:
                    return CauseCredit(LatestWithin(now, FallCauseWindow, s_terrainFallEligible ? s_terrain : null, s_knockback, s_destroyed), "fall", out source);

                case HitData.HitType.AshlandsLava:
                    return CauseCredit(s_lava.ActiveCause(now), "lava", out source);

                // The boiling sea: only while swimming in it.
                case HitData.HitType.AshlandsOcean:
                    return CauseCredit(s_swim.ActiveCause(now), "boiling water", out source);

                default:
                    return null;
            }
        }

        private static RedeemCredit? CauseCredit(TimedCredit cause, string name, out string source)
        {
            source = cause != null ? name : null;
            return cause?.Credit;
        }

        private static RedeemCredit? WeatherCredit()
        {
            EnvZone zone = s_envZoneTriggeredField?.GetValue(null) as EnvZone;
            TwitchBasePersistentData tag = zone != null ? zone.GetComponent<TwitchBasePersistentData>() : null;

            return CreditOf(tag);
        }

        private static RedeemCredit? CreditOf(TwitchBasePersistentData tag)
        {
            return tag != null && tag.HasRedeemer ? new RedeemCredit(tag.RedeemerId, tag.RedeemerRawTitle) : (RedeemCredit?)null;
        }

        // ── status effects ───────────────────────────────────────────────────

        /// <summary>
        /// Around <c>UpdateStatusEffect</c> of every effect that can deal damage. Returns what to give back to
        /// <see cref="EndEffectTick"/>: an effect's update calls its base class's, which is patched too.
        /// </summary>
        public static StatusEffect BeginEffectTick(StatusEffect effect)
        {
            StatusEffect outer = s_tickingEffect;
            s_tickingEffect = effect.m_character != null && effect.m_character == Player.m_localPlayer ? effect : null;
            return outer;
        }

        public static void EndEffectTick(StatusEffect outer) => s_tickingEffect = outer;

        /// <summary>
        /// A redeem applied a status effect to the streamer: it is the redeemer's until it ends, for the damage it deals
        /// (poison, burning, ...). A newer application of an effect that is still going on replaces it, also one that can't
        /// be credited to anyone.
        /// </summary>
        public static void NoteStatusEffect(StatusEffect active, CustomRewardEvent customRewardEvent)
        {
            if (active == null)
                return;

            bool known = RedeemerTagHelper.TryResolve(customRewardEvent, out string id, out string title);
            SetEffectCredit(active, known ? new RedeemCredit(id, title) : (RedeemCredit?)null);
        }

        /// <summary>For an effect that is put back after a respawn, as a new instance (StatusEffectManager).</summary>
        public static EffectCredit GetEffectCredit(StatusEffect effect)
        {
            return effect != null && s_effectCredits.TryGetValue(effect, out EffectCredit credit) ? credit : null;
        }

        /// <summary>Null leaves the effect without a credit.</summary>
        public static void RestoreEffectCredit(StatusEffect effect, EffectCredit credit)
        {
            if (effect == null)
                return;

            s_effectCredits.Remove(effect);

            if (credit != null)
                s_effectCredits.Add(effect, credit);
        }

        private static void SetEffectCredit(StatusEffect effect, RedeemCredit? credit)
        {
            RestoreEffectCredit(effect, credit.HasValue ? new EffectCredit { Credit = credit.Value } : null);
        }

        /// <summary>
        /// <c>Character.RPC_Damage</c> on the local player (prefix, before the hit is modified):
        /// vanilla zeroes a hit's fire/spirit/poison damage before <c>ApplyDamage</c> and turns it
        /// into a burning/poison status effect afterwards, so it has to be noted here.
        /// </summary>
        public static void NoteIncomingHit(Character target, HitData hit)
        {
            if (hit == null || target != Player.m_localPlayer)
                return;

            s_incomingBurns = hit.m_damage.m_fire > 0f || hit.m_damage.m_spirit > 0f;
            bool startsEffect = s_incomingBurns || hit.m_damage.m_poison > 0f || hit.m_statusEffectHash != 0;
            s_incomingHit = startsEffect ? hit : null;
        }

        /// <summary>
        /// <c>SE_Poison.AddDamage</c> (prefix): poison doesn't add up. A hit at least as strong as what is left replaces the
        /// poison, so from then on it is that hit's, or nobody's; a weaker one changes nothing.
        /// </summary>
        public static void NotePoisonAdded(SE_Poison poison, float damage)
        {
            if (s_incomingHit == null || poison.m_character != Player.m_localPlayer || !ReferenceEquals(s_incomingHit, s_candidateHit))
                return;

            if (ReplacesPoison(damage, poison.m_damageLeft))
                SetEffectCredit(poison, s_candidate);
        }

        /// <summary>The game's own rule in SE_Poison.AddDamage. Pure, for TestDeathCreditCommand.</summary>
        internal static bool ReplacesPoison(float damage, float damageLeft) => damage >= damageLeft;

        /// <summary>
        /// <c>Character.RPC_Damage</c> on the local player (postfix, the effects now exist): puts the hit's credit on the
        /// burning effect it started or added to, and on the effect the hit itself applies. Fire damage adds up, so a hit
        /// that is credited to nobody (a campfire) leaves the redeemer's credit until the burning stops (decided).
        /// </summary>
        public static void TagStartedEffects(Character target, HitData hit)
        {
            if (hit == null || target != Player.m_localPlayer || !ReferenceEquals(hit, s_incomingHit))
                return;

            s_incomingHit = null;

            // ApplyDamage never ran for this hit (early return in vanilla): no effect was started.
            if (!ReferenceEquals(hit, s_candidateHit) || !s_candidate.HasValue)
                return;

            SEMan seman = target.GetSEMan();

            if (s_incomingBurns)
            {
                SetEffectCredit(seman.GetStatusEffect(SEMan.s_statusEffectBurning), s_candidate);
                SetEffectCredit(seman.GetStatusEffect(SEMan.s_statusEffectSpirit), s_candidate);
            }

            // Not the game's poison: that follows NotePoisonAdded.
            if (hit.m_statusEffectHash != 0 && hit.m_statusEffectHash != SEMan.s_statusEffectPoison)
                SetEffectCredit(seman.GetStatusEffect(hit.m_statusEffectHash), s_candidate);

            Jotunn.Logger.LogWarning($"[WBTI] Death credit: hit with an effect (burns {s_incomingBurns}, effect {hit.m_statusEffectHash}) type {hit.m_hitType}, "
                + $"credit {s_candidate.Value} via {s_candidateSource}.");
        }

        // ── terrain ──────────────────────────────────────────────────────────

        /// <summary>
        /// A terrain edit was applied. A fall right after is credited to it unless the redeem gave
        /// no-fall-damage; a dip into water or lava right after is credited either way. Any newer edit
        /// replaces the previous one (including a test redeem while logged out, which can't credit anyone).
        /// </summary>
        public static void NoteTerrainEdit(CustomRewardEvent customRewardEvent, bool noFallDamage)
        {
            bool known = RedeemerTagHelper.TryResolve(customRewardEvent, out string id, out string title);

            s_terrain = known ? NewCause(new RedeemCredit(id, title)) : null;
            s_terrainFallEligible = !noFallDamage;
        }

        /// <summary>
        /// The undo of a terrain edit (it can drop the streamer off raised ground, and no no-fall-damage effect is applied
        /// for it), credited to the marker's redeemer. Every game notes it from its own copy of the marker, and only for a
        /// player who is inside the area.
        /// </summary>
        public static void NoteTerrainReset(GameObject marker, Vector3 center, float radius)
        {
            Player player = Player.m_localPlayer;

            if (player == null || Utils.DistanceXZ(player.transform.position, center) > radius)
                return;

            RedeemCredit? credit = CreditOf(marker.GetComponent<TwitchBasePersistentData>());

            s_terrain = credit.HasValue ? NewCause(credit.Value) : null;
            s_terrainFallEligible = true;
        }

        // ── knockback ────────────────────────────────────────────────────────

        /// <summary>
        /// <c>Character.ForceJump</c> / <c>ApplyPushback</c>: a redeem's object throws the streamer away. Some do that
        /// without any push in the hit itself (Aoe.m_launchCharacters, m_knockBackForce).
        /// </summary>
        public static void NoteLaunch(Character target)
        {
            if (target == null || target != Player.m_localPlayer)
                return;

            RedeemCredit? credit = RedeemSourceHelper.Current?.Credit;

            if (credit.HasValue)
                s_knockback = NewCause(credit.Value);
        }

        // ── a boat or floor destroyed under the streamer ─────────────────────

        // See FlashBangHelper.RegisterRpc - ZRoutedRpc.Register throws on a duplicate name and the
        // instance is recreated per session.
        private static ZRoutedRpc s_registeredRpc;

        public static void RegisterRpc()
        {
            ZRoutedRpc rpc = ZRoutedRpc.instance;

            if (rpc == null || ReferenceEquals(rpc, s_registeredRpc))
                return;

            try
            {
                rpc.Register<ZDOID, string, string>(DestroyedRpcName, RPC_Destroyed);
                s_registeredRpc = rpc;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Could not register the death credit RPC: " + e);
            }
        }

        /// <summary>
        /// Call right before a boat or piece is destroyed because of a redeem, on the game that destroys it: tells every
        /// game who is to blame, so the streamer's can note it if they are on it. The removal itself is a later message
        /// over the same route (ZDOMan's DestroyZDO), so the object is still there when this arrives.
        /// </summary>
        public static void AnnounceDestroyed(GameObject target, RedeemCredit? credit)
        {
            if (!credit.HasValue || target == null || target.GetComponent<WearNTear>() == null || ZRoutedRpc.instance == null)
                return;

            ZNetView view = target.GetComponent<ZNetView>();

            float radius = target.GetComponent<Ship>() != null ? AnnounceRadiusShip : AnnounceRadiusPiece;

            if (view == null || !view.IsValid() || !IsAnyPlayerNear(target.transform.position, radius))
                return;

            ZRoutedRpc.instance.InvokeRoutedRPC(ZNetView.Everybody, DestroyedRpcName, view.GetZDO().m_uid, credit.Value.Id, credit.Value.Title);
        }

        /// <summary>The object's own redeemer is to blame, e.g. a redeem boat whose time runs out.</summary>
        public static void AnnounceDestroyedByItself(GameObject target)
        {
            AnnounceDestroyed(target, target != null ? CreditOf(target.GetComponent<TwitchBasePersistentData>()) : null);
        }

        private static bool IsAnyPlayerNear(Vector3 position, float radius)
        {
            foreach (Player player in Player.GetAllPlayers())
            {
                if (player != null && Vector3.Distance(player.transform.position, position) <= radius)
                    return true;
            }

            return false;
        }

        private static void RPC_Destroyed(long sender, ZDOID id, string redeemerId, string title)
        {
            try
            {
                Player player = Player.m_localPlayer;
                GameObject target = player != null && ZNetScene.instance != null ? ZNetScene.instance.FindInstance(id) : null;

                if (target == null || !IsOn(player, target))
                    return;

                s_destroyed = NewCause(new RedeemCredit(redeemerId, title));
                Jotunn.Logger.LogWarning($"[WBTI] Death credit: '{target.name}' is destroyed under the player, cause {s_destroyed.Credit}.");
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] DeathCreditHelper.RPC_Destroyed failed: " + e);
            }
        }

        // Aboard this ship, or standing on exactly this piece.
        private static bool IsOn(Player player, GameObject target)
        {
            Ship ship = target.GetComponent<Ship>();

            if (ship != null && (ship.IsPlayerInBoat(player) || player.GetStandingOnShip() == ship))
                return true;

            if (!player.IsOnGround())
                return false;

            Collider ground = player.GetLastGroundCollider();
            WearNTear standingOn = ground != null ? ground.GetComponentInParent<WearNTear>() : null;

            return standingOn != null && standingOn.gameObject == target;
        }

        // ── swimming / drowning / lava ───────────────────────────────────────

        /// <summary>Called on every swim tick of the local player.</summary>
        public static void NoteSwimming() => NoteSpell(s_swim, "swimming");

        /// <summary>Called on every tick of the local player in (or right above) lava.</summary>
        public static void NoteLava() => NoteSpell(s_lava, "lava");

        private static void NoteSpell(CauseSpell spell, string name)
        {
            if (spell.Tick(Time.time, s_terrain, s_knockback, s_destroyed, out TimedCredit cause) && cause != null)
                Jotunn.Logger.LogWarning($"[WBTI] Death credit: {name} started, cause {cause.Credit}");
        }

        /// <summary>The most recent of these that isn't older than the window, null for none.</summary>
        internal static TimedCredit LatestWithin(float now, float window, params TimedCredit[] candidates)
        {
            TimedCredit best = null;

            foreach (TimedCredit candidate in candidates)
            {
                if (candidate == null || now - candidate.Time > window)
                    continue;

                if (best == null || candidate.Time > best.Time)
                    best = candidate;
            }

            return best;
        }

        // ── death ────────────────────────────────────────────────────────────

        /// <summary>
        /// <c>Player.OnDeath</c> (prefix, since vanilla shows the "You died" message inside it) on
        /// the local player: credits the death to whoever the killing blow (the last committed hit)
        /// was resolved to, and - if that put it on a leaderboard viewer - queues the killer's name
        /// for <see cref="OverrideDeathMessage"/>.
        /// </summary>
        public static void OnLocalPlayerDeath(Player player)
        {
            if (player != Player.m_localPlayer)
                return;

            s_killerName = null;

            HitData lastHit = s_lastHitRef(player);
            bool hasCredit = lastHit != null && ReferenceEquals(lastHit, s_committedHit) && s_committed.HasValue;

            // A death by a fake viewer (WBTIFakeRedeemer) is only on that viewer, never in the streamer's own total:
            // nothing of it is left after WBTILeaderboardClear.
            bool isFakeViewer = hasCredit && s_committed.Value.Id.StartsWith(LeaderboardHelper.SeedIdPrefix, StringComparison.Ordinal);

            if (!isFakeViewer)
                LeaderboardHelper.RecordStreamerDeath();

            if (!hasCredit)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Death credit: nobody credited for this death. {DescribeKillingBlow(player, lastHit)}");
                return;
            }

            RedeemCredit credit = s_committed.Value;

            s_committedHit = null;
            s_committed = null;

            // Only while logged in to Twitch: no redeems come in otherwise, so nothing to credit (decided 2026-12-16).
            // The streamer's own redeems are credited like a viewer's. A fake viewer is always credited, so the credit can
            // be tested while logged out.
            if (!isFakeViewer && TwitchAuth.GetLoggedInUser() == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Death credit: nobody credited for this death, not logged in to Twitch ({credit} via {s_committedSource}).");
                return;
            }

            Jotunn.Logger.LogWarning($"[WBTI] Death credit: {credit} via {s_committedSource}.");
            s_killerName = LeaderboardHelper.RecordDeath(credit.Id, credit.Title);
        }

        /// <summary>Debug detail for an uncredited death: the killing hit and the active status effects.</summary>
        private static string DescribeKillingBlow(Player player, HitData hit)
        {
            List<string> effects = new List<string>();

            foreach (StatusEffect effect in player.GetSEMan().GetStatusEffects())
                effects.Add(effect.name);

            if (hit == null)
                return $"No last hit. Status effects: [{string.Join(", ", effects)}]";

            Character attacker = hit.GetAttacker();

            return $"Hit: type {hit.m_hitType}, attacker {(attacker != null ? attacker.name : "none")}, "
                + $"hit status effect hash {hit.m_statusEffectHash}, committed {ReferenceEquals(hit, s_committedHit)}. "
                + $"Status effects: [{string.Join(", ", effects)}]";
        }

        /// <summary>
        /// <c>Player.Message</c> (prefix): appends who killed the streamer to vanilla's centered
        /// "You died" message, once, if <see cref="OnLocalPlayerDeath"/> recorded it on a viewer,
        /// and keeps it on screen longer than vanilla's immediate 4 s fade-out.
        /// </summary>
        public static void OverrideDeathMessage(Player player, MessageHud.MessageType type, ref string msg)
        {
            if (s_killerName == null || type != MessageHud.MessageType.Center || msg != "$msg_youdied" || player != Player.m_localPlayer)
                return;

            msg = $"{msg}\nKilled by {s_killerName}";
            s_killerName = null;

            if (MessageHud.instance != null)
                MessageHud.instance.StartCoroutine(HoldCenterMessage(Localization.instance.Localize(msg)));
        }

        /// <summary>
        /// Vanilla shows a center message at full alpha and starts a 4 s fade-out right away (two
        /// buffered cross-fades, one applied per frame). Once those have run, snap it back to full
        /// alpha, hold it, then fade out - unless another center message replaced the text meanwhile.
        /// </summary>
        private static IEnumerator HoldCenterMessage(string text)
        {
            for (int i = 0; i < 3; i++)
                yield return null;

            MessageHud hud = MessageHud.instance;
            if (hud == null || hud.m_messageCenterText == null || hud.m_messageCenterText.text != text)
                yield break;

            hud.m_messageCenterText.CrossFadeAlpha(1f, 0f, ignoreTimeScale: true);

            yield return new WaitForSecondsRealtime(DeathMessageHold);

            if (hud == null || hud.m_messageCenterText == null || hud.m_messageCenterText.text != text)
                yield break;

            hud.m_messageCenterText.CrossFadeAlpha(0f, DeathMessageFade, ignoreTimeScale: true);
        }
    }
}
