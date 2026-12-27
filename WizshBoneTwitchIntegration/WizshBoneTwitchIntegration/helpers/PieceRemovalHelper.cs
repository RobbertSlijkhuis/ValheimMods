using UnityEngine;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Lets players remove their own boats with the hammer. The game only lets you break a boat by hitting it, which does
    /// nothing on an indestructible one. Only boats a player built: one from a redeem (Boat rain) must not be removable
    /// before it lands. Crops: see <see cref="CropRemovalHelper"/>.
    /// </summary>
    internal static class PieceRemovalHelper
    {
        /// <summary>Lets the hammer remove this one boat. The game only reads it in Player.RemovePiece.</summary>
        public static void AllowRemoval(GameObject root)
        {
            Piece piece = root.GetComponent<Piece>();

            if (piece != null)
                piece.m_canBeRemoved = true;
        }
    }
}
