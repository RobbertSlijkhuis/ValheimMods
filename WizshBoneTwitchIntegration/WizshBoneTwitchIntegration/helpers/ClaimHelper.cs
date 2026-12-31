using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Gui;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchApi;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Manual claims ("!claim", a "claim:" rename). A claim lives only in the creature's ZDO (ClaimData), and only the
    /// creature's owner writes it, through ClaimRequestHelper's queue. Every game, the one that made the claim too, shows
    /// a claim only as the ZDO has it: TwitchBasePersistentData's watcher hands every change to Apply, the one place that
    /// sets a claim up, changes it or takes it down. Actions (chat, a rename, the console, expiry, numbering) only send a
    /// request and change nothing on their own game, so no game can show a claim the ZDO doesn't have.
    /// </summary>
    internal static class ClaimHelper
    {
        // MIGRATION(1.0.3): 1.0.2 claims.
        public const float OldClaimRetryInterval = 2f;

        /// <summary>
        /// An object a redeem spawned (also one whose redeem this game doesn't have). A creature from a redeem belongs to
        /// its redeemer until it dies or is removed: it can't be claimed, released or renamed with "claim:", and claim code
        /// never touches it. Read from the ZDO, so every game gives the same answer, also before its components are set up.
        /// </summary>
        public static bool IsRedeemCreature(ZDO zdo)
        {
            if (zdo == null)
                return false;

            return TwitchCreaturePersistentData.HasCreatureData(zdo)
                || TwitchBasePersistentData.HasRedeemSpawnMark(zdo)
                || TwitchBasePersistentData.HasRedeemId(zdo)
                || ClaimData.HasOldCreatureText(zdo); // MIGRATION(1.0.3): 1.0.2 creatures.
        }

        public static bool IsRedeemCreature(GameObject gameObject)
        {
            ZNetView netView = gameObject != null ? gameObject.GetComponent<ZNetView>() : null;
            return netView != null && netView.IsValid() && IsRedeemCreature(netView.GetZDO());
        }

        /// <summary>
        /// Counts toward the max-creature limits and the "spawned creatures" Detonate: a creature from a redeem, set up
        /// as one on this game (it has a TwitchCreatureClaim). A creature claimed by hand doesn't count (decided 2026-12-12).
        /// </summary>
        public static bool CountsAsRedeemCreature(GameObject gameObject)
        {
            return gameObject != null && gameObject.GetComponent<TwitchCreatureClaim>() != null && IsRedeemCreature(gameObject);
        }

        /// <summary>
        /// Asks the owner to give the creature to the viewer with Twitch ID <paramref name="userId"/>, shown as
        /// <paramref name="userName"/> (their display name). False when it isn't sent (an object from a redeem).
        /// colorsName: the viewer's login, what the viewers file knows them by without an ID. permanent: a "claim:" rename, which never
        /// expires and isn't stamped with a streamer; a claim accepted from chat is timed and stamped with this streamer's
        /// channel, so only this streamer's game runs its expiry and numbering. The colors are this game's for that viewer;
        /// the claim carries them to every game.
        /// </summary>
        public static bool RequestClaim(GameObject creature, string userId, string userName, string colorsName, bool permanent)
        {
            ZNetView netView = creature != null ? creature.GetComponent<ZNetView>() : null;

            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(userName) || netView == null || !netView.IsValid())
                return false;

            ZDO zdo = netView.GetZDO();

            if (IsRedeemCreature(zdo))
                return false;

            TwitchChatting chatting = Game.instance != null ? Game.instance.GetComponent<TwitchChatting>() : null;
            string channel = permanent || chatting == null ? "" : chatting.ClaimChannel;

            ClaimRequestHelper.RequestClaim(zdo, userId, userName, channel, permanent, ViewerColors.Lookup(userId, colorsName));
            return true;
        }

        /// <summary>Asks the owner to release the creature from the viewer; turned down when it isn't theirs by then.</summary>
        public static void RequestRelease(GameObject creature, string userId, string userName)
        {
            ZNetView netView = creature != null ? creature.GetComponent<ZNetView>() : null;

            if (string.IsNullOrEmpty(userName) || netView == null || !netView.IsValid() || IsRedeemCreature(netView.GetZDO()))
                return;

            ClaimRequestHelper.RequestRelease(netView.GetZDO(), userId, userName);
        }

        /// <summary>
        /// A "claim: name" rename, typed by a player on this game (decided 2026-12-09). A claim only when
        /// <paramref name="typedName"/> is a Twitch login, looked up with this player's Twitch login: the claim gets that
        /// user's ID and display name. When this player isn't logged in to Twitch, or no such user exists, it is a plain
        /// rename to <paramref name="fullText"/>, exactly as typed ("claim:" included), as vanilla Tameable.SetText sends it.
        /// When Twitch could not be asked, nothing changes and the player is told to try again: whether it is a Twitch user
        /// is not known.
        /// </summary>
        public static async void RequestClaimByLogin(Tameable tameable, string typedName, string fullText)
        {
            try
            {
                TwitchUserInfo user = null;

                if (TwitchAuth.GetLoggedInUser() != null)
                {
                    TwitchUserClient.UserLookup lookup = await TwitchUserClient.GetUserByLoginAsync(typedName);

                    if (!lookup.Answered)
                    {
                        ToastNotifications.Show($"Could not ask Twitch whether '{typedName}' is a Twitch user. Try again.", ToastType.Warning);
                        return;
                    }

                    user = lookup.User;
                }

                // Back on the main thread (Unity's synchronization context). The creature may be gone by now.
                if (tameable == null)
                    return;

                ZNetView netView = tameable.GetComponent<ZNetView>();

                if (netView == null || !netView.IsValid())
                    return;

                if (user != null && RequestClaim(tameable.gameObject, user.channelId, user.displayName, user.loginName, permanent: true))
                    return;

                // What vanilla Tameable.SetText sends; on a creature claimed by hand the owner refuses it (RefusesRename).
                netView.InvokeRPC("SetName", fullText, ClaimRequestHelper.LocalAuthor());
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ClaimHelper.RequestClaimByLogin failed: " + e);
            }
        }

        /// <summary>
        /// Shows the claim in the ZDO on this game. previous: the claim the watcher read before (empty on load), so a release
        /// knows which colors to take off. live: a change while the creature was loaded, which plays the claim effect; false
        /// when the creature loads with its claim.
        /// </summary>
        public static void Apply(GameObject gameObject, ClaimData previous, ClaimData current, bool live)
        {
            try
            {
                ZNetView netView = gameObject.GetComponent<ZNetView>();

                if (netView == null || !netView.IsValid())
                    return;

                ZDO zdo = netView.GetZDO();
                TwitchCreatureClaim claim = gameObject.GetComponent<TwitchCreatureClaim>();

                if (IsRedeemCreature(zdo) || (claim != null && claim.m_isSpawn))
                    return;

                TwitchCreaturePersistentData persistentData = gameObject.GetComponent<TwitchCreaturePersistentData>();

                if (!current.IsClaimed)
                {
                    if (claim == null)
                        return;

                    claim.TearDown(previous, live);
                    UnityEngine.Object.Destroy(claim);

                    if (persistentData != null)
                        UnityEngine.Object.Destroy(persistentData);

                    return;
                }

                // Kept on a claimed creature for the follow emote, its colors and its death effects. It holds no copy of
                // the claim: it reads the claim from the ZDO when it needs the viewer or the colors.
                if (persistentData == null)
                    persistentData = gameObject.AddComponent<TwitchCreaturePersistentData>();

                // A viewer's claim this game didn't show yet: a new claim, or another viewer's taking it over. Another
                // viewer by the same rule the owner uses (ViewerIdentity): a name or ID update of the same viewer isn't one.
                bool newClaimant;

                if (claim == null)
                {
                    newClaimant = true;
                    claim = gameObject.AddComponent<TwitchCreatureClaim>();
                    claim.SetUp(current);
                    persistentData.ApplyColors(removeOld: false, playEffect: live);

                    // MIGRATION(1.0.3): 1.0.2 claims.
                    if (ClaimData.IsInOldText(zdo))
                        claim.StartOldClaimMove();
                }
                else if (!ViewerIdentity.Same(claim.ClaimedUserId, claim.ClaimedUserName, current.userId, current.userName))
                {
                    // Another viewer took it over. Every game plays the claim effect itself, with the colors.
                    newClaimant = true;
                    claim.ChangeClaimant(current);
                    persistentData.ApplyColors(removeOld: true, playEffect: live);
                }
                else
                {
                    // The same viewer: their ID or name, the shown name, the streamer, the permanence or the colors changed.
                    // No claim effect.
                    newClaimant = false;
                    claim.UpdateClaim(current);

                    if (!ShownColors(previous).SameAs(ShownColors(current)))
                        persistentData.ApplyColors(removeOld: true);
                }

                if (live && newClaimant)
                    AnnounceIfOwnChatClaim(current, claim.SpeciesName);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ClaimHelper.Apply failed: " + e);
            }
        }

        // "Creature X is now claimed by Y!" in this streamer's chat, for a claim from "!claim" (timed, stamped with the
        // channel of the streamer whose chat it came from) when it first shows live here. Read from the claim, so only that
        // streamer's game posts it, and never again when the creature loads with its claim. A claim that first shows when
        // the creature loads again later (it unloaded before the claim reached this game) is not announced.
        private static void AnnounceIfOwnChatClaim(ClaimData claim, string speciesName)
        {
            TwitchChatting chatting = Game.instance != null ? Game.instance.GetComponent<TwitchChatting>() : null;

            if (chatting == null || claim.permanent)
                return;

            string channel = chatting.ClaimChannel;

            if (channel == "" || claim.channelId != channel)
                return;

            chatting.AnnounceClaim(speciesName, claim.userName);
        }

        /// <summary>
        /// Whether the owner refuses a vanilla rename (Tameable.RPC_SetName): the creature is claimed by hand, so the claim
        /// sets its name, and a release puts back the one from before the claim. To rename it, release it with "unclaim:"
        /// first. Only the owner's answer counts: it is the only game that writes the name.
        /// </summary>
        public static bool RefusesRename(GameObject gameObject)
        {
            ZNetView netView = gameObject != null ? gameObject.GetComponent<ZNetView>() : null;

            if (netView == null || !netView.IsValid() || !netView.IsOwner())
                return false;

            ZDO zdo = netView.GetZDO();

            return ClaimData.Read(zdo).IsClaimed && !IsRedeemCreature(zdo);
        }

        /// <summary>The colors a claim shows: its saved ones, or for a claim saved without them this game's own.</summary>
        public static ViewerColors ShownColors(ClaimData claim)
        {
            return claim.colors ?? ViewerColors.Lookup(claim.userId, claim.userName);
        }

        // MIGRATION(1.0.3): 1.0.2 claims.
        /// <summary>
        /// Moves a 1.0.2 claim from the old text to its own keys, as the owner. True once that is done (here, by another
        /// owner, or by a release meanwhile); false while this game doesn't own the creature. Reading gives the same claim
        /// before and after, except for the colors: an old claim has none saved, so it gets those of whoever moves it,
        /// and a game that showed other colors recolors (Apply, without the claim effect).
        /// </summary>
        public static bool MoveOldClaim(ZNetView netView)
        {
            if (netView == null || !netView.IsValid())
                return true;

            ZDO zdo = netView.GetZDO();

            if (!ClaimData.IsInOldText(zdo))
                return true;

            if (!netView.IsOwner())
                return false;

            ClaimData claim = ClaimData.Read(zdo);
            claim.colors ??= ViewerColors.Lookup(claim.userId, claim.userName);
            claim.Write(zdo);
            return true;
        }

        /// <summary>
        /// Whether the game would save a name on this creature (Tameable.RPC_SetName only names a tamed one), worked out
        /// from the ZDO and the prefab, so it is the same on every game and needs no loaded instance. Tameable.IsTamed is
        /// the character's tamed state (ZDOVars.s_tamed, defaulting to the prefab's) or the prefab's m_startsTamed.
        /// isCreature: it has a Character (a Rocky doesn't). pieceName: the name a non-creature shows without a saved one.
        /// </summary>
        public static bool CanSaveName(ZDO zdo, out bool isCreature, out string pieceName)
        {
            isCreature = false;
            pieceName = "";

            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(zdo.GetPrefab()) : null;

            if (prefab == null)
                return false;

            Tameable tameable = prefab.GetComponent<Tameable>();
            Character character = prefab.GetComponent<Character>();
            Piece piece = prefab.GetComponent<Piece>();

            isCreature = character != null;
            pieceName = piece != null ? piece.m_name ?? "" : "";

            if (tameable == null)
                return false;

            return (character != null && zdo.GetBool(ZDOVars.s_tamed, character.m_tamed)) || tameable.m_startsTamed;
        }

        /// <summary>
        /// Whether the owner turns down a claim request (ClaimRequestHelper.Apply): a "!claim" (timed, not permanent) on a
        /// tame, or on a creature that is already claimed, by another viewer or permanently ("claim:"). A "claim:" is never
        /// turned down here. Tames are never offered (TwitchChatting.ScanAndAssignUsers), but a creature can finish taming
        /// between the offer and the "!claim". With two streamers in one world, both games can accept a "!claim" on the same
        /// creature before either sees the other's claim; the server hands them to the owner one at a time, so the first one
        /// wins and the second is turned down. The same viewer's timed claim is applied again (an owner that took over after
        /// a handover repeats it). The same viewer by ViewerIdentity. Pure, for TestClaimsCommand.
        /// </summary>
        public static bool TurnsDownChatClaim(bool permanent, string userId, string userName, ClaimData claim, bool tamed)
        {
            if (permanent)
                return false;

            return tamed || (claim.IsClaimed && (!ViewerIdentity.Same(claim.userId, claim.userName, userId, userName) || claim.permanent));
        }

        /// <summary>The name saved on a claimed creature: the numbered name, or the viewer's until one is written. Pure.</summary>
        public static string ClaimedTamedName(ClaimData claim)
        {
            return string.IsNullOrEmpty(claim.displayName) ? claim.userName : claim.displayName;
        }

        /// <summary>
        /// The name saved again when a claim is released: the one from before the claim. A creature without one gets an
        /// empty name, so the game shows its species name (Character.m_name). A non-creature (a Rocky) shows its saved name
        /// as is, so it gets its piece name instead of none. Pure.
        /// </summary>
        public static string ReleasedTamedName(string previousTamedName, bool isCreature, string pieceName)
        {
            previousTamedName ??= "";

            if (isCreature || previousTamedName != "")
                return previousTamedName;

            return pieceName ?? "";
        }
    }
}
