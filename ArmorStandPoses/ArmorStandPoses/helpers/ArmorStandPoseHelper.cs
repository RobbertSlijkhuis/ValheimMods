using UnityEngine;

namespace ArmorStandPoses
{
    /// <summary>
    /// Pose changes for armor stands that have no pose switch of their own (the buildable ArmorStand).
    /// The pose in the ZDO is the only source of truth: only the owner writes it, other clients follow it.
    /// </summary>
    internal static class ArmorStandPoseHelper
    {
        public static bool TryGetPosableStand(Switch sw, out ArmorStand stand)
        {
            stand = sw.GetComponentInParent<ArmorStand>();
            return stand != null && IsPosable(stand);
        }

        // The placement ghost has no valid ZNetView, so it is not posable.
        public static bool IsPosable(ArmorStand stand)
        {
            return stand.m_changePoseSwitch == null && stand.m_nview != null && stand.m_nview.IsValid();
        }

        /// <summary>
        /// Asks the owner to save the next pose. Ownership is not requested, unlike the vanilla pose switch does:
        /// the old owner would give it up before RPC_SetPose arrives, and then nobody saves the pose.
        /// </summary>
        public static bool CyclePose(ArmorStand stand)
        {
            if (!HasAccess(stand))
            {
                return false;
            }

            int nextPose = (GetSavedPose(stand) + 1) % stand.m_poseCount;
            stand.m_nview.InvokeRPC(ZNetView.Everybody, "RPC_SetPose", nextPose);
            return true;
        }

        public static void FollowSavedPose(ArmorStand stand)
        {
            int savedPose = GetSavedPose(stand);
            if (savedPose != stand.m_pose)
            {
                stand.SetPose(savedPose);
            }
        }

        public static string GetHoverLine(ArmorStand stand)
        {
            if (!HasAccess(stand))
            {
                return "";
            }

            string altKey = ZInput.IsNonClassicFunctionality() && ZInput.IsGamepadActive() ? "$KEY_AltKeys" : "$KEY_AltPlace";
            return Localization.instance.Localize($"\n[<color=yellow><b>{altKey} + $KEY_Use</b></color>] $armorstandposes_change_pose");
        }

        /// <summary>
        /// The wood does not follow the pose, so it is hidden in every pose but the default one.
        /// An empty stand keeps its wood: the body itself is transparent, so nothing would be left to see.
        /// </summary>
        public static bool ShouldHideWood(ArmorStand stand)
        {
            return GetSavedPose(stand) != 0 && HasItems(stand);
        }

        /// <summary>
        /// True for the equipment of a posable stand that is not in the default pose. Its weapons are shown in the hands.
        /// This is only a local visual: the ZDO keeps the items on the back, as vanilla saves them.
        /// </summary>
        public static bool ShowsWeaponsInHands(VisEquipment visEquipment)
        {
            if (!visEquipment.m_isArmorStand)
            {
                return false;
            }

            ArmorStand stand = visEquipment.GetComponentInParent<ArmorStand>();
            return stand != null && IsPosable(stand) && GetSavedPose(stand) != 0;
        }

        public static void GetRightHandItem(VisEquipment visEquipment, ref int hash, ref int quality)
        {
            ZDO zdo = visEquipment.m_nview.GetZDO();
            int weapon = zdo.GetInt(ZDOVars.s_rightBackItem);
            if (weapon != 0 && !IsLeftHandWeapon(weapon))
            {
                hash = weapon;
                quality = zdo.GetInt(ZDOVars.s_rightBackItemQuality);
            }
        }

        public static void GetLeftHandItem(VisEquipment visEquipment, ref int hash, ref int variant, ref int quality)
        {
            ZDO zdo = visEquipment.m_nview.GetZDO();
            int weapon = zdo.GetInt(ZDOVars.s_rightBackItem);
            int shield = zdo.GetInt(ZDOVars.s_leftBackItem);
            if (weapon != 0 && IsLeftHandWeapon(weapon))
            {
                hash = weapon;
                variant = 0;
                quality = zdo.GetInt(ZDOVars.s_rightBackItemQuality);
            }
            else if (shield != 0 && CanHoldShieldWith(weapon))
            {
                hash = shield;
                variant = zdo.GetInt(ZDOVars.s_leftBackItemVariant);
                quality = zdo.GetInt(ZDOVars.s_leftBackItemQuality);
            }
        }

        /// <summary>
        /// Takes the items that are shown in the hands off the back.
        /// </summary>
        public static void RemoveHandItemsFromBack(ref int leftItem, ref int rightItem)
        {
            if (CanHoldShieldWith(rightItem))
            {
                leftItem = 0;
            }
            rightItem = 0;
        }

        // Same hands as Humanoid.EquipItem uses.
        private static bool IsLeftHandWeapon(int weaponHash)
        {
            ItemDrop.ItemData.ItemType type = GetItemType(weaponHash);
            return type == ItemDrop.ItemData.ItemType.Bow || type == ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft;
        }

        // Same combinations as Humanoid.EquipItem allows. With any other weapon the shield stays on the back.
        private static bool CanHoldShieldWith(int weaponHash)
        {
            if (weaponHash == 0)
            {
                return true;
            }

            ItemDrop.ItemData.ItemType type = GetItemType(weaponHash);
            return type == ItemDrop.ItemData.ItemType.OneHandedWeapon || type == ItemDrop.ItemData.ItemType.Torch;
        }

        private static ItemDrop.ItemData.ItemType GetItemType(int itemHash)
        {
            GameObject itemPrefab = ObjectDB.instance.GetItemPrefab(itemHash);
            return itemPrefab != null
                ? itemPrefab.GetComponent<ItemDrop>().m_itemData.m_shared.m_itemType
                : ItemDrop.ItemData.ItemType.None;
        }

        private static bool HasItems(ArmorStand stand)
        {
            for (int i = 0; i < stand.m_slots.Count; i++)
            {
                if (stand.HaveAttachment(i))
                {
                    return true;
                }
            }
            return false;
        }

        private static int GetSavedPose(ArmorStand stand)
        {
            return stand.m_nview.GetZDO().GetInt(ZDOVars.s_pose, 0);
        }

        private static bool HasAccess(ArmorStand stand)
        {
            return PrivateArea.CheckAccess(stand.transform.position, 0f, flash: false);
        }
    }
}
