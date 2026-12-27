using UnityEngine;
using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// An indestructible boat or crop that talks back when the player hits it, to say which tool removes it
    /// (<see cref="PieceRemovalHelper"/>, <see cref="CropRemovalHelper"/>). Only the player who hits it sees the bubble.
    /// </summary>
    internal static class RemovalHintHelper
    {
        private const float BubbleSeconds = 5f;
        private const float BubbleRange = 30f;

        private static readonly string[] BoatLines =
        {
            "Is that all you've got? Try a hammer.",
            "I'm indestructible, not deaf. Use the hammer!",
            "That tickles. The hammer is what you're looking for.",
            "I survived the sea, I'll survive you. Bring a hammer.",
        };

        private static readonly string[] CropLines =
        {
            "Ow! Rude. Use the cultivator.",
            "I'm just a baby! Get the cultivator if you must.",
            "You can't hurt me, I'm organic. Try the cultivator.",
            "Stop hitting your food! The cultivator does this properly.",
        };

        // One bubble at a time, also when a swing hits a whole row of crops.
        private static float s_nextBubbleTime;

        /// <summary>
        /// For a hit that was blocked because <paramref name="target"/> is indestructible. Never throws: the hit has to stay
        /// blocked when the bubble fails.
        /// </summary>
        public static void OnHitBlocked(GameObject target, HitData hit)
        {
            try
            {
                ShowHint(target, hit);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] RemovalHintHelper.OnHitBlocked failed: " + e);
            }
        }

        private static void ShowHint(GameObject target, HitData hit)
        {
            if (Time.time < s_nextBubbleTime || Chat.instance == null || Player.m_localPlayer == null)
                return;

            if (hit.GetAttacker() != Player.m_localPlayer)
                return;

            // A redeem's own hit can have the player as its attacker (meteors).
            if (RedeemSourceHelper.Current != null || RedeemSourceHelper.CreditOf(hit) != null)
                return;

            string[] lines;
            Vector3 offset;

            switch (TwitchBuiltSettings.KindOf(target))
            {
                case TwitchBuiltSettings.Kind.Boat:
                    lines = BoatLines;
                    // Where it was hit: the middle of a big boat can be out of view.
                    offset = hit.m_point - target.transform.position + Vector3.up * 0.3f;
                    break;
                case TwitchBuiltSettings.Kind.Crop:
                    lines = CropLines;
                    offset = Vector3.up;
                    break;
                default:
                    return;
            }

            s_nextBubbleTime = Time.time + BubbleSeconds;
            Chat.instance.SetNpcText(target, offset, BubbleRange, BubbleSeconds, "", lines[Random.Range(0, lines.Length)], large: false);
        }
    }
}
