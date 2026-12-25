using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Finds the networked objects loaded on this game that match, for the remove commands. Walks vanilla's own list
    /// of every loaded networked object (ZNetScene.m_instances), so nothing depends on layers or colliders, and there
    /// is no list of our own to keep in sync. Distance is the object's position.
    /// </summary>
    internal static class RedeemSpawnHelper
    {
        private static readonly FieldInfo s_instancesField = AccessTools.Field(typeof(ZNetScene), "m_instances");

        /// <summary>Every match within the radius of the center.</summary>
        public static List<GameObject> Find(Vector3 center, float radius, Func<ZDO, GameObject, bool> match)
        {
            return FindAll(view => Vector3.Distance(view.transform.position, center) <= radius, match);
        }

        /// <summary>Every match loaded on this game.</summary>
        public static List<GameObject> Find(Func<ZDO, GameObject, bool> match)
        {
            return FindAll(null, match);
        }

        // Collects first, so the caller destroys afterwards: ZNetScene.Destroy removes the entry from m_instances, which
        // would break this loop.
        private static List<GameObject> FindAll(Func<ZNetView, bool> inRange, Func<ZDO, GameObject, bool> match)
        {
            List<GameObject> found = new List<GameObject>();

            if (ZNetScene.instance == null)
                return found;

            if (!(s_instancesField?.GetValue(ZNetScene.instance) is Dictionary<ZDO, ZNetView> instances))
            {
                Jotunn.Logger.LogWarning("[WBTI] RedeemSpawnHelper: ZNetScene.m_instances not found");
                return found;
            }

            foreach (KeyValuePair<ZDO, ZNetView> entry in instances)
            {
                ZNetView view = entry.Value;

                // m_instances can hold a view that was already destroyed (see MiscPatchesWBTI.RemoveObjects_Prefix).
                if (view == null || !view.IsValid())
                    continue;

                if (inRange != null && !inRange(view))
                    continue;

                if (match(view.GetZDO(), view.gameObject))
                    found.Add(view.gameObject);
            }

            return found;
        }
    }
}
