using HarmonyLib;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    internal class TimeStopPatchesWBTI
    {
        // Freezes ANY Aoe (not just Twitch-spawned hazards - monster attacks, thorns, any vanilla
        // area effect) the instant it spawns inside an already-active Time Stop zone. Aoe.Awake()
        // (private - patched by string name) is the earliest point m_activationTimer etc. are
        // initialized, running synchronously during Instantiate() before any physics step could
        // process a trigger/collision on it. See TwitchPhysicsFreezeData.FreezeDamage for why a
        // later poll-only approach isn't fast enough on its own. Every zone covering it holds its
        // root (TwitchTimeStopZone.HoldNewHazard), so multi-Aoe hazards (e.g. Smite's rod + area)
        // share one wrapper rather than getting a separate one each.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Aoe), "Awake")]
        public static void Aoe_Awake_Postfix(Aoe __instance)
        {
            try
            {
                LiveHazardHelper.Add(__instance);
                TwitchTimeStopZone.HoldNewHazard(__instance);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in Aoe_Awake_Postfix: " + e);
            }
        }

        // Every live Projectile, for the time stop zone's poll (LiveHazardHelper). Projectile.Awake is private - patched by
        // string name. Aoes are added in Aoe_Awake_Postfix above.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Projectile), "Awake")]
        public static void Projectile_Awake_Postfix(Projectile __instance)
        {
            try
            {
                LiveHazardHelper.Add(__instance);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in Projectile_Awake_Postfix: " + e);
            }
        }

        // A frozen Aoe deals no trigger/collision damage (Smite's rod). Aoe.CauseTriggerDamage (private - patched by string
        // name) is where OnTriggerEnter/Stay and OnCollisionEnter/Stay all go; Unity sends those to a disabled Aoe too, so
        // disabling it (TwitchPhysicsFreezeData.FreezeDamage) doesn't stop them.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Aoe), "CauseTriggerDamage")]
        public static bool Aoe_CauseTriggerDamage_Prefix(Aoe __instance)
        {
            try
            {
                return !TwitchPhysicsFreezeData.BlocksTriggerDamage(__instance);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in Aoe_CauseTriggerDamage_Prefix: " + e);
                return true;
            }
        }

        // Records when a vanilla destroy timer is due, so a time stop can pause it with the time left (FrozenTimerHelper).
        // Trigger() is also what Awake calls for m_triggerOnAwake.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(TimedDestruction), nameof(TimedDestruction.Trigger), new System.Type[0])]
        public static void TimedDestruction_Trigger_Postfix(TimedDestruction __instance)
        {
            try
            {
                FrozenTimerHelper.OnTimerStarted(__instance, __instance.m_timeout);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in TimedDestruction_Trigger_Postfix: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(TimedDestruction), nameof(TimedDestruction.Trigger), new[] { typeof(float) })]
        public static void TimedDestruction_TriggerTimeout_Postfix(TimedDestruction __instance, float timeout)
        {
            try
            {
                FrozenTimerHelper.OnTimerStarted(__instance, timeout);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in TimedDestruction_TriggerTimeout_Postfix: " + e);
            }
        }

        // Ragdoll.Awake (private - patched by string name) starts its destroy timer with m_ttl.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Ragdoll), "Awake")]
        public static void Ragdoll_Awake_Postfix(Ragdoll __instance)
        {
            try
            {
                FrozenTimerHelper.OnTimerStarted(__instance, __instance.m_ttl);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in Ragdoll_Awake_Postfix: " + e);
            }
        }

        // Runs only for a creature whose AI is switched on (a frozen one's isn't), and acts only on its owner: removes a
        // freeze record left over from a removal that was missed, before the AI acts. See FreezeSyncHelper.ClearStaleRecord.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(BaseAI), nameof(BaseAI.UpdateAI))]
        public static void BaseAI_UpdateAI_Prefix(BaseAI __instance)
        {
            try
            {
                FreezeSyncHelper.ClearStaleRecord(__instance);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in BaseAI_UpdateAI_Prefix: " + e);
            }
        }

        // A trap inside a running time stop zone doesn't fire. Trap.OnTriggerEnter (private - patched by string name) is
        // where the game fires it; TwitchTrapTimeStopHold fires it once the zone ends for whoever is still standing on it.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Trap), "OnTriggerEnter")]
        public static bool Trap_OnTriggerEnter_Prefix(Trap __instance, Collider collider)
        {
            return !TwitchTrapTimeStopHold.TryHold(__instance, collider);
        }

        // Block player input while frozen so the movement system can't fight the frozen rigidbody.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerController), nameof(PlayerController.FixedUpdate))]
        public static bool PlayerController_FixedUpdate_Prefix()
        {
            return !TimeStopHelper.IsPlayerFrozen;
        }

        // Pauses the frozen player's status effects: their timers and their ticks (poison, burning, healing) all run from
        // SEMan.Update, which Character.CustomFixedUpdate keeps calling during a freeze. They go on afterwards with the
        // time they had left. Only a player's own game updates that player's effects, so this needs no syncing.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(SEMan), nameof(SEMan.Update))]
        public static bool SEMan_Update_Prefix(SEMan __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && Player.m_localPlayer != null && __instance == Player.m_localPlayer.GetSEMan());
        }

        // Dying ends the local player's freeze, so it doesn't carry over to the respawned player. A prefix, so the patches
        // below that block a frozen player (UnequipItem, for example) don't block anything the death itself does.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), nameof(Player.OnDeath))]
        public static void Player_OnDeath_Prefix(Player __instance)
        {
            try
            {
                if (__instance == Player.m_localPlayer)
                    TwitchTimeStopZone.ReleaseLocalPlayer();
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("Something went wrong in Player_OnDeath_Prefix: " + e);
            }
        }

        // Player.Update() calls StopDoodadControl() directly off the "Use" key press (letting go
        // of a ship's wheel or a saddle) with no check for anything like our freeze - without this,
        // a frozen player could still voluntarily release the boat/tame they're attached to.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), nameof(Player.StopDoodadControl))]
        public static bool Player_StopDoodadControl_Prefix(Player __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        // Player.Interact() (private - patched by string name) is the single choke point for
        // every player-initiated interaction (doors, portals, levers, signs, chests, etc.) -
        // regardless of target it ends up calling Interactable.Interact(this, hold, alt).
        // Blocking it here covers all of them at once instead of patching each Interactable
        // implementation separately.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), "Interact")]
        public static bool Player_Interact_Prefix(Player __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        // InventoryGui calls Humanoid.EquipItem/UnequipItem/DropItem/UseItem directly off UI
        // clicks - none of that goes through Player.Interact(), so a frozen player could still
        // swap weapons, throw items out, or drink a mead/eat food. EquipItem itself calls
        // UnequipItem internally for weapon-swap cleanup, so blocking all four at their own
        // entry point covers equip, manual unequip, drop, and consume together.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.EquipItem))]
        public static bool Humanoid_EquipItem_Prefix(Humanoid __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.UnequipItem))]
        public static bool Humanoid_UnequipItem_Prefix(Humanoid __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.DropItem))]
        public static bool Humanoid_DropItem_Prefix(Humanoid __instance, ref bool __result)
        {
            if (!(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer))
                return true;

            __result = false;
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.UseItem))]
        public static bool Humanoid_UseItem_Prefix(Humanoid __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        // Character.UpdateRotation() (private - patched by string name) directly overwrites
        // transform.rotation to face the camera/look direction whenever AlwaysRotateCamera() is
        // true (mid-attack, drawing a bow, blocking, etc.), completely independent of
        // PlayerController and of the Rigidbody's FreezeAll constraints (a script assigning
        // transform.rotation bypasses physics constraints, which only stop torque-driven
        // rotation). Without this, a player frozen mid-attack could still turn to face wherever
        // they're looking.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Character), "UpdateRotation")]
        public static bool Character_UpdateRotation_Prefix(Character __instance, ref float __result)
        {
            if (__instance != Player.m_localPlayer || !TimeStopHelper.IsPlayerFrozen)
                return true;

            __result = 0f;
            return false;
        }

        // Ship and Floating (boats, logs, driftwood, other buoyant props) drive their physics via
        // IMonoUpdater.CustomFixedUpdate, which Valheim's own update dispatcher calls directly -
        // disabling the component or freezing the Rigidbody alone doesn't stop them, since they
        // keep repositioning/re-tilting every frame regardless of "enabled".
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Ship), nameof(Ship.CustomFixedUpdate))]
        public static bool Ship_CustomFixedUpdate_Prefix(Ship __instance)
        {
            return !TwitchPhysicsFreezeData.BlocksPhysics(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Floating), nameof(Floating.CustomFixedUpdate))]
        public static bool Floating_CustomFixedUpdate_Prefix(Floating __instance)
        {
            return !TwitchPhysicsFreezeData.BlocksPhysics(__instance);
        }

        // ZSyncTransform is the generic networked-Rigidbody sync component present on virtually
        // every synced physics object (ships, floating debris, etc.) - it manages the Rigidbody's
        // kinematic/velocity state itself based on network ownership every frame via IMonoUpdater.
        // Left unpatched, it fights our freeze (re-clearing isKinematic) and produces a slow drift.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(ZSyncTransform), nameof(ZSyncTransform.CustomFixedUpdate))]
        public static bool ZSyncTransform_CustomFixedUpdate_Prefix(ZSyncTransform __instance)
        {
            return !TwitchPhysicsFreezeData.BlocksPhysics(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ZSyncTransform), nameof(ZSyncTransform.CustomLateUpdate))]
        public static bool ZSyncTransform_CustomLateUpdate_Prefix(ZSyncTransform __instance)
        {
            return !TwitchPhysicsFreezeData.BlocksPhysics(__instance);
        }
    }
}
