using System;
using UnityEngine;

namespace WizshBoneTwitchIntegration.Models
{
    internal class TwitchCreatureAssignment
    {

        public GameObject creature;
        public int duration;

        /// <summary>The viewer's Twitch ID. Empty for a claim saved before claims had IDs, and for a test redeem while logged out.</summary>
        public string userId;

        /// <summary>The viewer's name as shown: the display name (the login for a claim saved before claims had IDs).</summary>
        public string userName;

        // Stable sort key for TwitchChatting's live per-owner claim index (!unclaim <index>) -
        // never persisted, so a claim that unloads/reloads never carries a stale reserved number.
        public DateTime claimedAt = DateTime.Now;

        public TwitchCreatureAssignment(string userId, string userName, GameObject creature, int duration)
        {

            this.creature = creature;
            this.duration = duration;
            this.userId = userId ?? "";
            this.userName = userName ?? "";
        }

        /// <summary>Whether the chat message is from this assignment's viewer (see ViewerIdentity).</summary>
        public bool Matches(TwitchChatMessage message)
        {
            return ViewerIdentity.Matches(userId, userName, message);
        }

        /// <summary>Whether both assignments belong to the same viewer (see ViewerIdentity).</summary>
        public bool SameViewer(TwitchCreatureAssignment other)
        {
            return other != null && ViewerIdentity.Same(userId, userName, other.userId, other.userName);
        }
    }
}
