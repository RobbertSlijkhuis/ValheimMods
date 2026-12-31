using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.TwitchApi
{
    /// <summary>Twitch users, from Helix's "Get Users" (no user id given = the token's own user).</summary>
    internal static class TwitchUserClient
    {
        // What a Twitch login can be: letters, digits and '_'. Anything else can't be one, so isn't asked for.
        private static readonly Regex s_loginPattern = new Regex("^[A-Za-z0-9_]{1,25}$");

        /// <summary>The logged-in user, or null when Twitch could not be asked or its answer could not be read.</summary>
        public static async Task<TwitchUserInfo> GetMyUserAsync()
        {
            TwitchHelixClient.Response response = await TwitchHelixClient.SendAsync(HttpMethod.Get, "users");

            if (!response.IsSuccess)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not read your Twitch account: {response}");
                return null;
            }

            if (!TryReadFirstUser(response.Body, "your Twitch account", out TwitchUserInfo user))
                return null;

            if (user == null)
                Jotunn.Logger.LogWarning("[WBTI] Twitch returned no account for this login.");

            return user;
        }

        /// <summary>The answer to a lookup by login.</summary>
        public sealed class UserLookup
        {
            /// <summary>False when Twitch could not be asked or its answer could not be read: whether the user exists is not known.</summary>
            public bool Answered;

            /// <summary>The user, or null when there is none (or the lookup wasn't answered).</summary>
            public TwitchUserInfo User;
        }

        /// <summary>
        /// The Twitch user with this login (any capitals, spaces around it ignored). Answered without a user when there is
        /// none or the name can't be a login; not answered when Twitch could not be asked. Needs a login, no scope.
        /// </summary>
        public static async Task<UserLookup> GetUserByLoginAsync(string login)
        {
            login = (login ?? "").Trim().ToLowerInvariant();

            if (!s_loginPattern.IsMatch(login))
                return new UserLookup { Answered = true };

            TwitchHelixClient.Response response = await TwitchHelixClient.SendAsync(HttpMethod.Get, "users", "login=" + Uri.EscapeDataString(login));

            if (!response.IsSuccess)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not look up Twitch user '{login}': {response}");
                return new UserLookup { Answered = false };
            }

            bool read = TryReadFirstUser(response.Body, $"Twitch user '{login}'", out TwitchUserInfo user);
            return new UserLookup { Answered = read, User = user };
        }

        // Twitch's limit for one Get Users request.
        private const int MaxUsersPerRequest = 100;

        /// <summary>
        /// The Twitch users with these logins, the ones that exist. A login that isn't in the answer doesn't exist, can't be
        /// a login, or could not be asked (logged). Needs a login, no scope.
        /// </summary>
        public static async Task<List<TwitchUserInfo>> GetUsersByLoginAsync(IEnumerable<string> logins)
        {
            List<TwitchUserInfo> users = new List<TwitchUserInfo>();
            List<string> valid = logins
                .Select(login => (login ?? "").Trim().ToLowerInvariant())
                .Where(login => s_loginPattern.IsMatch(login))
                .Distinct()
                .ToList();

            for (int i = 0; i < valid.Count; i += MaxUsersPerRequest)
            {
                List<string> batch = valid.GetRange(i, Math.Min(MaxUsersPerRequest, valid.Count - i));
                string query = string.Join("&", batch.Select(login => "login=" + Uri.EscapeDataString(login)));
                TwitchHelixClient.Response response = await TwitchHelixClient.SendAsync(HttpMethod.Get, "users", query);

                // Twitch refuses the whole request when it calls one of the logins malformed: asks this batch one by one.
                if (response.Status == 400 && batch.Count > 1)
                {
                    foreach (string login in batch)
                    {
                        UserLookup lookup = await GetUserByLoginAsync(login);

                        if (lookup.User != null)
                            users.Add(lookup.User);
                    }

                    continue;
                }

                if (!response.IsSuccess)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Could not look up {batch.Count} Twitch user(s): {response}");
                    return users;
                }

                try
                {
                    if (JObject.Parse(response.Body)["data"] is JArray data)
                        users.AddRange(data.Select(ReadUser).Where(user => user != null));
                }
                catch (Exception e)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] Could not read the Twitch users: {e.Message}");
                    return users;
                }
            }

            return users;
        }

        // The first user in a Get Users answer. False (logged) when the answer can't be read; true with a null user for
        // an empty list (no such user).
        private static bool TryReadFirstUser(string body, string what, out TwitchUserInfo user)
        {
            user = null;

            try
            {
                // An empty list (no such user) must give null instead of throwing.
                JToken data = (JObject.Parse(body)["data"] as JArray)?.FirstOrDefault();

                user = ReadUser(data);
                return true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not read {what}: {e.Message}");
                return false;
            }
        }

        // Null for no user, or one without an id.
        private static TwitchUserInfo ReadUser(JToken data)
        {
            if (data == null || string.IsNullOrEmpty((string)data["id"]))
                return null;

            return new TwitchUserInfo
            {
                channelId = (string)data["id"],
                loginName = (string)data["login"] ?? "",
                displayName = (string)data["display_name"] ?? (string)data["login"] ?? "",
                broadcasterType = (string)data["broadcaster_type"] ?? ""
            };
        }
    }
}
