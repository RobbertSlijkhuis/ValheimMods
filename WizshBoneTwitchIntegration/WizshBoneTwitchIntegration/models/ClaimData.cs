using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Models
{
    /// <summary>
    /// A claim made by hand ("!claim" or a "claim:" rename), kept in its own ZDO keys. The only place that knows these
    /// keys. Claims saved before the keys existed are read from the old creature text, until the owner moves them here.
    /// </summary>
    internal class ClaimData
    {
        private static readonly int s_userIdHash      = "WBTI_Claim_UserId".GetStableHashCode();
        private static readonly int s_userNameHash    = "WBTI_Claim_UserName".GetStableHashCode();
        private static readonly int s_displayNameHash = "WBTI_Claim_DisplayName".GetStableHashCode();
        private static readonly int s_channelIdHash   = "WBTI_Claim_ChannelId".GetStableHashCode();
        private static readonly int s_permanentHash   = "WBTI_Claim_Permanent".GetStableHashCode();
        private static readonly int s_colorHash         = "WBTI_Claim_Color".GetStableHashCode();
        private static readonly int s_emissionColorHash = "WBTI_Claim_EmissionColor".GetStableHashCode();

        // The Tameable's saved name from before the creature was claimed, put back when the claim is released. Saved by
        // the owner when an unclaimed creature gets claimed; a takeover keeps it. Missing (a claim from before this key,
        // or a 1.0.2 claim) reads as empty.
        private static readonly int s_previousTamedNameHash = "WBTI_Claim_PreviousTamedName".GetStableHashCode();

        // MIGRATION(1.0.3): 1.0.2 claims (also OldClaimParts below).
        // The old text, shared with creatures from a redeem saved before they carried their own settings.
        private static readonly int s_oldTextHash = "CreatureData_WBTI".GetStableHashCode();

        // The released 1.0.0 to 1.0.2 saved a claim as "<name>|||False|<following>|": empty title and prefab, ignore
        // ward off, and no summoned prefab. These are the parts after the name.
        private const int OldClaimParts = 5;

        /// <summary>
        /// The Twitch ID of the viewer the creature belongs to, what a claim is matched by (ViewerIdentity). Empty for a
        /// claim saved before claims had IDs: it is matched by name until the viewer chats and the managing streamer's game
        /// has the ID stamped on it (MIGRATION(1.0.3), TwitchCreatureClaim.CheckChatForMessage).
        /// </summary>
        public string userId = "";

        /// <summary>
        /// The viewer's name: their display name, kept up to date when they chat under a new one (the login for a claim
        /// saved before claims had IDs, until stamped). Empty means not claimed.
        /// </summary>
        public string userName = "";

        /// <summary>The name shown, with the "[n]" suffix. Written by the managing streamer's game only.</summary>
        public string displayName = "";

        /// <summary>The Twitch ID of the streamer who manages the claim. Empty for a "claim:" rename nobody adopted yet.</summary>
        public string channelId = "";

        /// <summary>A "claim:" rename, which never expires.</summary>
        public bool permanent = true;

        /// <summary>
        /// The viewer's colors, from the viewers file of the game that made the claim. Null for a claim saved without
        /// them: then each game looks them up in its own viewers file.
        /// </summary>
        public ViewerColors colors;

        public bool IsClaimed => userName != "";

        public bool SameAs(ClaimData other)
        {
            return other != null && userId == other.userId && userName == other.userName && displayName == other.displayName
                && channelId == other.channelId && permanent == other.permanent && ViewerColors.Same(colors, other.colors);
        }

        /// <summary>Never null. Not claimed when the creature has no claim.</summary>
        public static ClaimData Read(ZDO zdo)
        {
            string userName = zdo.GetString(s_userNameHash, "");

            if (userName != "")
            {
                return new ClaimData
                {
                    userId = zdo.GetString(s_userIdHash, ""),
                    userName = userName,
                    displayName = zdo.GetString(s_displayNameHash, ""),
                    channelId = zdo.GetString(s_channelIdHash, ""),
                    permanent = zdo.GetBool(s_permanentHash, false),
                    colors = ViewerColors.Read(zdo, s_colorHash, s_emissionColorHash),
                };
            }

            return ReadOld(zdo) ?? new ClaimData(); // MIGRATION(1.0.3): 1.0.2 claims, the ReadOld part.
        }

        // MIGRATION(1.0.3): 1.0.2 claims.
        /// <summary>Whether the claim is still in the old text, waiting to be moved to its own keys.</summary>
        public static bool IsInOldText(ZDO zdo)
        {
            return zdo.GetString(s_userNameHash, "") == "" && ReadOld(zdo) != null;
        }

        /// <summary>Only as the owner of the ZDO. Also empties the old text when it holds a claim.</summary>
        public void Write(ZDO zdo)
        {
            bool emptyOldText = ReadOld(zdo) != null; // MIGRATION(1.0.3): 1.0.2 claims (also the emptyOldText lines below).

            zdo.Set(s_userIdHash, userId);
            zdo.Set(s_userNameHash, userName);
            zdo.Set(s_displayNameHash, displayName);
            zdo.Set(s_channelIdHash, channelId);
            zdo.Set(s_permanentHash, permanent);
            colors?.Write(zdo, s_colorHash, s_emissionColorHash);

            if (emptyOldText)
                zdo.Set(s_oldTextHash, "");
        }

        /// <summary>Only as the owner of the ZDO. Also clears the saved previous name.</summary>
        public static void Clear(ZDO zdo)
        {
            new ClaimData { permanent = false, colors = new ViewerColors() }.Write(zdo);
            zdo.Set(s_previousTamedNameHash, "");
        }

        /// <summary>The Tameable's saved name from before the claim. Empty when none was saved.</summary>
        public static string ReadPreviousTamedName(ZDO zdo)
        {
            return zdo.GetString(s_previousTamedNameHash, "");
        }

        /// <summary>Only as the owner of the ZDO.</summary>
        public static void WritePreviousTamedName(ZDO zdo, string tamedName)
        {
            zdo.Set(s_previousTamedNameHash, tamedName ?? "");
        }

        // MIGRATION(1.0.3): 1.0.2 claims.
        // Null when the old text isn't a 1.0.2 claim. A creature with the redeem marker is never a claim: 1.0.2 didn't
        // save claims on those, and this keeps a redeem title ending in '|' from looking like one.
        private static ClaimData ReadOld(ZDO zdo)
        {
            string userName = ParseOldClaimText(zdo.GetString(s_oldTextHash, ""));

            if (userName == null || TwitchBasePersistentData.HasRedeemSpawnMark(zdo))
                return null;

            return new ClaimData { userName = userName };
        }

        // MIGRATION(1.0.3): 1.0.2 claims.
        /// <summary>
        /// The claimant in a 1.0.2 claim's text, null when the text isn't one. The name can hold a '|', so it is everything
        /// before the fixed parts at the end. 1.0.2 only saved permanent claims, without a shown name or streamer; a
        /// streamer's game adopts the claim again (see TwitchCreatureClaim.SetDisplayIndex). Pure, for TestClaimsCommand.
        /// </summary>
        public static string ParseOldClaimText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return null;

            string[] parts = text.Split('|');
            int last = parts.Length - 1;
            int nameParts = parts.Length - OldClaimParts;

            if (nameParts < 1 || parts[last] != "" || !bool.TryParse(parts[last - 1], out _) || parts[last - 2] != "False"
                || parts[last - 3] != "" || parts[last - 4] != "")
                return null;

            string userName = string.Join("|", parts, 0, nameParts);
            return userName == "" ? null : userName;
        }

        // MIGRATION(1.0.3): 1.0.2 claims and creatures.
        /// <summary>Whether the old text (shared by 1.0.2 claims and creatures) holds a 1.0.2 creature from a redeem.</summary>
        public static bool HasOldCreatureText(ZDO zdo)
        {
            string text = zdo.GetString(s_oldTextHash, "");
            return text != "" && ReadOld(zdo) == null && TwitchCreaturePersistentData.TryParseOldData(text, out _, out _, out _, out _, out _);
        }
    }
}
