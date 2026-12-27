using HarmonyLib;
using System.Reflection;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Lets players remove crops with the tool that plants them, the cultivator. The game only lets you break a crop by
    /// hitting it, which does nothing on an indestructible one. The tool removes nothing else, and the hammer stays out of
    /// it. Separate from the boats (PieceRemovalHelper): this reads private parts of Player, and when a game update renames
    /// one, only this stops working.
    /// </summary>
    internal static class CropRemovalHelper
    {
        // How long the game keeps a press of the remove button (Player.UpdatePlacement).
        private const float RemovePressWindow = 0.2f;

        // The highest number of removals the game remembers (Player.UpdatePlacement).
        private const int MaxRemoveDebt = 20;

        private static readonly Color HighlightColor = new Color(0.6f, 0.8f, 1f);

        // The crop that is lit up now, null for none.
        private static GameObject s_highlightedCrop;

        // The last build table HoldsCropTool looked through, and what it found.
        private static PieceTable s_checkedTable;
        private static bool s_checkedTableHasCrops;

        // The last press of the remove button, and what the player aimed at then.
        private static float s_removePressedTime = -9999f;
        private static Piece s_removePressedPiece;
        private static bool s_removeWasBlocked;

        private static readonly MethodInfo s_getBuildStamina = AccessTools.Method(typeof(Player), "GetBuildStamina");
        private static readonly MethodInfo s_getPlaceDurability = AccessTools.Method(typeof(Player), "GetPlaceDurability");

        private static readonly AccessTools.FieldRef<Player, bool> s_blockRemoveRef =
            AccessTools.FieldRefAccess<Player, bool>("m_blockRemove");

        private static readonly AccessTools.FieldRef<Player, float> s_lastToolUseTimeRef =
            AccessTools.FieldRefAccess<Player, float>("m_lastToolUseTime");

        private static readonly AccessTools.FieldRef<Player, int> s_buildRemoveDebtRef =
            AccessTools.FieldRefAccess<Player, int>("m_buildRemoveDebt");

        /// <summary>
        /// Every frame, after the game looked at what the player aims at: the crop the held tool can remove lights up like
        /// a building piece does. Always the hammer's blue (WearNTear.Highlight): the other colors show how well a piece is
        /// supported, which a crop doesn't have.
        /// </summary>
        public static void UpdateHighlight(Player player)
        {
            Piece piece = player.GetHoveringPiece();
            GameObject crop = IsCrop(piece) && IsPlantedBy(player.RightItem, piece) ? piece.gameObject : null;

            if (crop == s_highlightedCrop)
                return;

            // Null when it was removed or has grown in the meantime: nothing to put back then.
            if (s_highlightedCrop != null)
            {
                MaterialMan.instance.ResetValue(s_highlightedCrop, ShaderProps._Color);
                MaterialMan.instance.ResetValue(s_highlightedCrop, ShaderProps._EmissionColor);
            }

            s_highlightedCrop = crop;

            if (crop == null)
                return;

            MaterialMan.instance.SetValue(crop, ShaderProps._EmissionColor, HighlightColor * 0.4f);
            MaterialMan.instance.SetValue(crop, ShaderProps._Color, HighlightColor);
        }

        /// <summary>
        /// Whether the player holds a tool that plants crops, the cultivator. The game lights up every building piece the
        /// player aims at, with any build tool, also when that tool can't remove it.
        /// </summary>
        public static bool HoldsCropTool(Player player)
        {
            PieceTable table = player?.RightItem?.m_shared.m_buildPieces;

            if (table == null)
                return false;

            // Asked every frame while aiming at a building piece, and the hammer's table is long.
            if (table != s_checkedTable)
            {
                s_checkedTable = table;
                s_checkedTableHasCrops = table.m_pieces.Exists(prefab => prefab != null && TwitchBuiltSettings.KindOf(prefab) == TwitchBuiltSettings.Kind.Crop);
            }

            return s_checkedTableHasCrops;
        }

        /// <summary>
        /// The remove button for the tool that plants crops, right after the game handled its input. The game ignores the
        /// button for that tool (PieceTable.m_canRemovePieces is off), or another mod handles it but not for crops
        /// (PlantEverything). This only acts on a crop that is still there after that, so nothing of theirs has to be
        /// blocked. Costs the same as removing with the hammer.
        /// </summary>
        public static void HandleRemoveButton(Player player)
        {
            Piece piece = player.GetHoveringPiece();

            if (IsRemovePressed(player))
            {
                s_removePressedTime = Time.time;
                s_removePressedPiece = piece;
            }

            // The last tool use: also when the game itself just removed something.
            if (Time.time - s_removePressedTime >= RemovePressWindow || Time.time - s_lastToolUseTimeRef(player) <= player.m_removeDelay)
                return;

            ItemDrop.ItemData tool = player.RightItem;

            // Only what the player aimed at when pressing: PlantEverything can have removed something in front of a crop.
            if (piece != s_removePressedPiece || !IsCrop(piece) || !IsPlantedBy(tool, piece))
                return;

            s_removePressedTime = -9999f;

            if (!player.HaveStamina(tool.m_shared.m_attack.m_attackStamina))
            {
                Hud.instance.StaminaBarEmptyFlash();
                return;
            }

            if (!RemoveCrop(player, tool, piece))
                return;

            // The rest is what the game does after the hammer removed something.
            s_lastToolUseTimeRef(player) = Time.time;
            player.AddNoise(50f);
            player.UseStamina((float)s_getBuildStamina.Invoke(player, null));

            // Without this, planting and removing the same crop over and over would raise the skill.
            if (tool.m_shared.m_buildPieces.m_skill != Skills.SkillType.None && s_buildRemoveDebtRef(player) < MaxRemoveDebt)
                s_buildRemoveDebtRef(player)++;

            if (tool.m_shared.m_useDurability)
                tool.m_durability -= (float)s_getPlaceDurability.Invoke(player, new object[] { tool }) * Game.m_durabilityRate;
        }

        // The game's own check of the button (Player.UpdatePlacement). Not its m_removePressedTime: the game has already
        // cleared that when another mod lets this tool remove things. m_blockRemove is on while the button is used to copy
        // a piece. The game can turn it off right after its check, so its value from the previous frame counts too.
        private static bool IsRemovePressed(Player player)
        {
            bool wasBlocked = s_removeWasBlocked;
            s_removeWasBlocked = s_blockRemoveRef(player);

            if (wasBlocked || s_removeWasBlocked)
                return false;

            return (!ZInput.IsGamepadActive() && ZInput.GetButtonUp("Remove")) || ZInput.GetButtonUp("JoyRemove");
        }

        // Player.RemovePiece for a crop, but with the effects of planting it (Player.PlacePiece and UpdatePlacement). Not
        // RemovePiece itself: a crop has no WearNTear with its own sound, so that always adds the sound of breaking wood
        // (Player.m_removeEffects). This way the crop also doesn't have to be removable for the hammer.
        private static bool RemoveCrop(Player player, ItemDrop.ItemData tool, Piece crop)
        {
            TwitchCropRemoval removal = crop.GetComponent<TwitchCropRemoval>();

            // Not when another mod removed it in this same frame: the object itself is only gone in the next one.
            if (removal == null || !removal.CanRequest)
                return false;

            Vector3 position = crop.transform.position;

            if (Location.IsInsideNoBuildLocation(position))
            {
                player.Message(MessageHud.MessageType.Center, "$msg_nobuildzone");
                return false;
            }

            if (!PrivateArea.CheckAccess(position))
            {
                player.Message(MessageHud.MessageType.Center, "$msg_privatezone");
                return false;
            }

            // The effects are not made a child of the crop: they would be gone together with it.
            crop.m_placeEffect.Create(position, crop.transform.rotation, null, 1f, -1, player.GetZDOID());
            tool.m_shared.m_buildEffect.Create(player.transform.position, Quaternion.identity, null, 1f, -1, player.GetZDOID());

            // Last: when this game owns the crop, it is gone right after this.
            removal.Request();

            player.FaceLookDirection();
            player.GetZAnim().SetTrigger(tool.m_shared.m_attack.m_attackAnimation);
            return true;
        }

        private static bool IsCrop(Piece piece)
        {
            return piece != null && TwitchBuiltSettings.KindOf(piece.gameObject) == TwitchBuiltSettings.Kind.Crop;
        }

        private static bool IsPlantedBy(ItemDrop.ItemData tool, Piece crop)
        {
            PieceTable table = tool?.m_shared.m_buildPieces;

            if (table == null)
                return false;

            string prefabName = Utils.GetPrefabName(crop.gameObject);
            return table.m_pieces.Exists(prefab => prefab != null && prefab.name == prefabName);
        }
    }
}
