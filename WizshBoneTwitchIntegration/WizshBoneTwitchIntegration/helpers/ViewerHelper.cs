using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WizshBoneTwitchIntegration.Gui;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchApi;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Banning and unbanning by name (the console commands), and looking up the Twitch ID of viewers that don't have one
    /// yet. The viewers themselves are in <see cref="ViewerStore"/>.
    /// </summary>
    internal static class ViewerHelper
    {
        /// <summary>
        /// Bans a viewer by login, adding them to the viewers when needed. The ban counts by name straight away; the Twitch
        /// ID is looked up when logged in to Twitch. Banning yourself is refused. Shows the result.
        /// </summary>
        public static void Ban(string typedName)
        {
            string name = ViewerStore.Normalize(typedName);

            if (name == "" || RefuseSelfBan("", name))
                return;

            ViewerStore.ChangeResult result = ViewerStore.Change(viewers =>
            {
                ViewerEntry entry = ViewerStore.FindOrAdd(viewers, "", name);

                if (entry.banned)
                    return false;

                entry.banned = true;
                return true;
            });

            switch (result)
            {
                case ViewerStore.ChangeResult.Failed:
                    TellFailed();
                    return;

                case ViewerStore.ChangeResult.Nothing:
                    Tell($"'{name}' is already banned.", ToastType.Warning);
                    return;
            }

            FinishByName(name, $"'{name}' is banned.");
        }

        /// <summary>Unbans a viewer by name; they stay in the viewers, with their colors. Shows the result.</summary>
        public static void Unban(string typedName)
        {
            string name = ViewerStore.Normalize(typedName);

            if (name == "")
                return;

            switch (ViewerStore.Change(viewers => Unban(viewers, viewer => ViewerStore.SameName(viewer.name, name))))
            {
                case ViewerStore.ChangeResult.Failed:
                    TellFailed();
                    return;

                case ViewerStore.ChangeResult.Nothing:
                    Tell($"'{name}' is not banned.", ToastType.Warning);
                    return;
            }

            Tell($"'{name}' is no longer banned.", ToastType.Success);
        }

        /// <summary>True, with a toast, when this viewer is the logged-in streamer: you can't ban yourself.</summary>
        public static bool RefuseSelfBan(string id, string name)
        {
            TwitchUserInfo streamer = TwitchAuth.GetLoggedInUser();

            if (streamer == null || !IsUser(id, name, streamer))
                return false;

            Tell(SelfBanMessage, ToastType.Warning);
            return true;
        }

        public const string SelfBanMessage = "You can't ban yourself.";

        /// <summary>
        /// After a viewer was saved under a typed name: looks up their Twitch ID when they have none, and shows
        /// <paramref name="done"/> (e.g. "'x' added.") with the result.
        /// </summary>
        public static void FinishByName(string name, string done)
        {
            _ = FinishByNameAsync(name, done);
        }

        /// <summary>
        /// Called by TwitchAuth when a login completes, before chat and redemptions come in: removes a ban on the streamer
        /// themselves (made while logged out, or by hand) and looks up the missing Twitch IDs. Never throws.
        /// </summary>
        public static void OnLoginStarted()
        {
            try
            {
                if (!ViewerStore.Sync())
                {
                    Tell(ViewerStore.IsLoaded
                        ? "viewers.yaml can't be read, check it for typos. The viewers and bans from before stay active."
                        : "viewers.yaml can't be read, so there are no viewer colors and no bans. Fix the typo in the file, then open the Viewers tab.",
                        ToastType.Error);
                }

                TwitchUserInfo streamer = TwitchAuth.GetLoggedInUser();

                if (streamer == null)
                    return;

                if (ViewerStore.Change(viewers => Unban(viewers, viewer => IsUser(viewer.id, viewer.name, streamer))) == ViewerStore.ChangeResult.Saved)
                    Tell(SelfBanMessage + " The ban on your own account was removed.", ToastType.Warning);

                _ = FillMissingIdsAsync();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ViewerHelper.OnLoginStarted failed: " + e);
            }
        }

        /// <summary>The viewers file could not be read or saved, so nothing changed.</summary>
        public static void TellFailed()
        {
            Tell("Nothing was changed: viewers.yaml can't be read or saved. Check the file for typos.", ToastType.Error);
        }

        // The viewer is saved by name already. Never throws.
        private static async Task FinishByNameAsync(string name, string done)
        {
            try
            {
                if (!ViewerStore.NamesWithoutId().Contains(name))
                {
                    Tell(done, ToastType.Success);
                    return;
                }

                TwitchUserClient.UserLookup lookup = null;

                if (TwitchAuth.GetLoggedInUser() != null)
                    lookup = await TwitchUserClient.GetUserByLoginAsync(name);

                if (lookup == null || !lookup.Answered)
                {
                    Tell($"{done} The Twitch account is looked up at your next Twitch login, or found when they chat or redeem.", ToastType.Success);
                    return;
                }

                if (lookup.User == null)
                {
                    Tell($"{done} But Twitch doesn't know this name: check the spelling.", ToastType.Warning);
                    return;
                }

                // Read before SetIds, which merges the two and changes the name.
                string otherName = ViewerStore.Find(lookup.User.channelId, null)?.name;

                if (ViewerStore.SetIds(new[] { lookup.User }) == ViewerStore.ChangeResult.Saved && otherName != null)
                    Tell($"{done} This is the same Twitch account as '{otherName}', so they are one viewer now.", ToastType.Success);
                else
                    Tell(done, ToastType.Success);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ViewerHelper.FinishByNameAsync failed: " + e);
            }
        }

        // Asks Twitch only about the viewers without an ID. A name Twitch doesn't know stays, and is asked again at the next
        // login. Never throws.
        private static async Task FillMissingIdsAsync()
        {
            try
            {
                List<string> names = ViewerStore.NamesWithoutId();

                if (names.Count > 0)
                {
                    List<TwitchUserInfo> users = await TwitchUserClient.GetUsersByLoginAsync(names);

                    if (users.Count > 0)
                        ViewerStore.SetIds(users);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] ViewerHelper.FillMissingIdsAsync failed: " + e);
            }
        }

        private static bool Unban(List<ViewerEntry> viewers, Predicate<ViewerEntry> match)
        {
            List<ViewerEntry> banned = viewers.FindAll(viewer => viewer.banned && match(viewer));

            foreach (ViewerEntry viewer in banned)
                viewer.banned = false;

            return banned.Count > 0;
        }

        private static bool IsUser(string id, string name, TwitchUserInfo user)
        {
            return ViewerIdentity.Same(id, name, user.channelId, user.loginName)
                || ViewerIdentity.Same(id, name, user.channelId, user.displayName);
        }

        // Also logged: a toast doesn't show until the window was opened once, and the console commands need an answer.
        private static void Tell(string message, ToastType type)
        {
            Jotunn.Logger.LogWarning("[WBTI] " + message);
            ToastNotifications.Show(message, type);
        }
    }
}
