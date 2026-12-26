using System.Collections.Generic;
using UnityEngine;

namespace ArmorStandPoses
{
    /// <summary>
    /// Hides the wood of a posable armor stand when ArmorStandPoseHelper.ShouldHideWood says so.
    /// Only the renderers are switched off: WearNTear.SetHealthVisual activates the wood objects again on health updates.
    /// </summary>
    internal class ArmorStandPoseVisuals : MonoBehaviour
    {
        private readonly List<MeshRenderer> m_woodRenderers = new List<MeshRenderer>();
        private ArmorStand m_stand;
        private bool m_woodHidden;

        private void Awake()
        {
            m_stand = GetComponent<ArmorStand>();

            WearNTear wearNTear = GetComponent<WearNTear>();
            if (wearNTear != null)
            {
                AddWoodRenderers(wearNTear.m_new);
                AddWoodRenderers(wearNTear.m_worn);
                AddWoodRenderers(wearNTear.m_broken);
            }
        }

        private void Update()
        {
            if (!ArmorStandPoseHelper.IsPosable(m_stand))
            {
                return;
            }

            bool hideWood = ArmorStandPoseHelper.ShouldHideWood(m_stand);
            if (hideWood == m_woodHidden)
            {
                return;
            }

            m_woodHidden = hideWood;
            foreach (MeshRenderer woodRenderer in m_woodRenderers)
            {
                woodRenderer.enabled = !hideWood;
            }
        }

        private void AddWoodRenderers(GameObject woodModel)
        {
            if (woodModel != null)
            {
                m_woodRenderers.AddRange(woodModel.GetComponentsInChildren<MeshRenderer>(includeInactive: true));
            }
        }
    }
}
