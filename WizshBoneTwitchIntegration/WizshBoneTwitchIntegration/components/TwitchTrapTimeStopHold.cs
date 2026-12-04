using System;
using System.Collections.Generic;
using UnityEngine;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// Added to a trap that something stepped on while it was inside a running time stop zone. The trap doesn't fire then
    /// (TimeStopPatchesWBTI.Trap_OnTriggerEnter_Prefix); this remembers who is still standing on it and fires it for them
    /// once the trap is no longer inside a zone, then removes itself. Only traps stepped on during a time stop get it.
    /// </summary>
    // Tracks who steps off with OnTriggerExit instead of checking who stays with OnTriggerStay: Unity sends no
    // OnTriggerStay for a sleeping rigidbody, such as a player standing still. Lives on the trap's own GameObject, so it
    // gets the same trigger messages as Trap.
    internal class TwitchTrapTimeStopHold : MonoBehaviour
    {
        private readonly HashSet<Collider> m_colliders = new HashSet<Collider>();
        private Trap m_trap;

        /// <summary>True when the trap is inside a running time stop zone: the collider is remembered and the trap must not fire now.</summary>
        public static bool TryHold(Trap trap, Collider collider)
        {
            if (trap == null || !TwitchTimeStopZone.IsInsideAnyZone(trap.transform.position))
                return false;

            TwitchTrapTimeStopHold hold = trap.GetComponent<TwitchTrapTimeStopHold>() ?? trap.gameObject.AddComponent<TwitchTrapTimeStopHold>();
            hold.m_trap = trap;
            hold.m_colliders.Add(collider);
            return true;
        }

        public void OnTriggerExit(Collider collider)
        {
            m_colliders.Remove(collider);
        }

        public void FixedUpdate()
        {
            try
            {
                if (m_trap == null)
                {
                    Destroy(this);
                    return;
                }

                if (TwitchTimeStopZone.IsInsideAnyZone(transform.position))
                    return;

                List<Collider> colliders = new List<Collider>(m_colliders);
                m_colliders.Clear();
                Destroy(this);

                // The game's own checks decide, as if they just stepped on: only while armed, so it fires once, and only
                // in the game of the player or creature standing on it. The patch lets it through now that the zone is gone.
                foreach (Collider collider in colliders)
                {
                    if (collider != null && collider.enabled && collider.gameObject.activeInHierarchy)
                        m_trap.OnTriggerEnter(collider);
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchTrapTimeStopHold.FixedUpdate failed: " + e);
            }
        }
    }
}
