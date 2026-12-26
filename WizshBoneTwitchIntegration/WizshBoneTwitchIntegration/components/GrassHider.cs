using System;
using System.Collections.Generic;
using UnityEngine;

namespace WizshBoneTwitchIntegration.Components
{
    // Hides the grass and small ground clutter (everything ClutterSystem places) around a set of points
    // for as long as this component exists. Only on this game: clutter isn't networked or saved.
    //
    // Blades are moved far below the ground and back, instead of regenerating the patch without them
    // (ClutterSystem.ResetGrass): GenerateVegPatch draws its random numbers per blade, so leaving one
    // out would shift all the blades placed after it.
    internal class GrassHider : MonoBehaviour
    {
        private const float HideOffset = 5000f;

        // A blade below this height is one we moved: terrain stays far above it.
        private const float HiddenBelow = -2000f;

        private static readonly List<GrassHider> s_active = new List<GrassHider>();

        private readonly List<Vector3> m_points = new List<Vector3>();
        private float m_radius;
        private float m_minX, m_maxX, m_minZ, m_maxZ;

        public void Setup(IEnumerable<Vector3> points, float radius)
        {
            m_points.Clear();
            m_points.AddRange(points);
            m_radius = radius;

            if (m_points.Count == 0)
                return;

            m_minX = m_minZ = float.MaxValue;
            m_maxX = m_maxZ = float.MinValue;

            foreach (Vector3 point in m_points)
            {
                m_minX = Mathf.Min(m_minX, point.x - radius);
                m_maxX = Mathf.Max(m_maxX, point.x + radius);
                m_minZ = Mathf.Min(m_minZ, point.z - radius);
                m_maxZ = Mathf.Max(m_maxZ, point.z + radius);
            }

            if (!s_active.Contains(this))
                s_active.Add(this);

            RefreshPatches();
        }

        public void OnDestroy()
        {
            try
            {
                // Blades that another hider still covers stay hidden.
                if (s_active.Remove(this))
                    RefreshPatches();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] GrassHider.OnDestroy failed: " + e);
            }
        }

        // Called for every newly generated patch (see ClutterPatchesWBTI).
        public static void OnPatchGenerated(ClutterSystem.PatchData patch)
        {
            if (patch != null && s_active.Count > 0)
                Apply(patch);
        }

        private void RefreshPatches()
        {
            ClutterSystem clutterSystem = ClutterSystem.instance;

            if (clutterSystem == null)
                return;

            float halfSize = clutterSystem.m_grassPatchSize / 2f;

            foreach (ClutterSystem.PatchData patch in clutterSystem.m_patches.Values)
            {
                if (patch.center.x + halfSize < m_minX || patch.center.x - halfSize > m_maxX ||
                    patch.center.z + halfSize < m_minZ || patch.center.z - halfSize > m_maxZ)
                    continue;

                Apply(patch);
            }
        }

        // Shows or hides every blade in the patch, depending on whether a hider covers it now.
        private static void Apply(ClutterSystem.PatchData patch)
        {
            foreach (GameObject clutter in patch.m_objects)
            {
                if (clutter == null)
                    continue;

                InstanceRenderer instanced = clutter.GetComponent<InstanceRenderer>();

                if (instanced == null)
                {
                    Vector3 position = clutter.transform.position;
                    bool show = !IsCovered(position.x, position.z);

                    if (clutter.activeSelf != show)
                        clutter.SetActive(show);

                    continue;
                }

                Matrix4x4[] instances = instanced.m_instances;

                for (int i = 0; i < instanced.m_instanceCount; i++)
                {
                    bool hidden = instances[i].m13 < HiddenBelow;
                    bool hide = IsCovered(instances[i].m03, instances[i].m23);

                    if (hide != hidden)
                        instances[i].m13 += hide ? -HideOffset : HideOffset;
                }
            }
        }

        private static bool IsCovered(float x, float z)
        {
            foreach (GrassHider hider in s_active)
            {
                if (hider.Covers(x, z))
                    return true;
            }

            return false;
        }

        private bool Covers(float x, float z)
        {
            if (x < m_minX || x > m_maxX || z < m_minZ || z > m_maxZ)
                return false;

            float radiusSqr = m_radius * m_radius;

            foreach (Vector3 point in m_points)
            {
                float dx = point.x - x;
                float dz = point.z - z;

                if (dx * dx + dz * dz <= radiusSqr)
                    return true;
            }

            return false;
        }
    }
}
