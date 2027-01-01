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
        // below that block a frozen player (StopEmote, for example) don't block anything the death itself does.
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

        // InventoryGui, the hotbar and the radial menu call Humanoid.DropItem/UseItem directly - none of that goes through
        // Player.Interact(), so a frozen player could still swap weapons, throw items out, or drink a mead/eat food.
        // EquipItem and UnequipItem themselves must stay unblocked: the game also calls them by itself, and goes wrong when
        // they do nothing (a broken or upgraded item stays equipped, a weapon put away for eating doesn't come back). So
        // only the ways a player equips something are blocked: these two, the weapon key and the radial menu's hammer
        // below, InventoryGui.OnSelectedItem and the action queue.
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

        // The key that puts the weapons away. The game also does this by itself for a swimming player, every tick, so that
        // just happens after the freeze.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.HideHandItems))]
        public static bool Humanoid_HideHandItems_Prefix(Humanoid __instance, ref bool __result)
        {
            if (!(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer))
                return true;

            __result = false;
            return false;
        }

        // The same key takes them out again (protected - patched by string name). With onlyRightHand it is the game itself,
        // bringing back the weapon it put away for eating (Humanoid.UpdateUseVisual): that goes on.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Humanoid), "ShowHandItems")]
        public static bool Humanoid_ShowHandItems_Prefix(Humanoid __instance, bool onlyRightHand)
        {
            return onlyRightHand || !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        // The radial menu's hammer button puts the previous weapons back with EquipItem directly, so its whole action is
        // blocked. False makes the menu close, like any action that did nothing (RadialBase.OnInteract).
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Valheim.UI.HammerItemElement), nameof(Valheim.UI.HammerItemElement.Init))]
        public static void HammerItemElement_Init_Postfix(Valheim.UI.HammerItemElement __instance)
        {
            System.Func<bool> interact = __instance.Interact;

            if (interact != null)
                __instance.Interact = () => !TimeStopHelper.IsPlayerFrozen && interact();
        }

        // The radial menu uses an item on the object the player looks at through this, not through UseItem or Interact.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.TryUseItemOnInteractable))]
        public static bool Humanoid_TryUseItemOnInteractable_Prefix(Humanoid __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        // Placing, removing and repairing pieces and opening the build menu all happen in Player.UpdatePlacement (private -
        // patched by string name), called from Player.Update. Turning its takeInput off stops all of them, and
        // CropRemovalPatchesWBTI's remove button too: its postfix reads the same argument. Not done in Player.TakeInput,
        // because other mods check that for their own windows and hotkeys.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), "UpdatePlacement")]
        public static void Player_UpdatePlacement_Prefix(Player __instance, ref bool takeInput)
        {
            if (TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer)
                takeInput = false;
        }

        // Windows that are open when the freeze starts stay open, and the player may open their inventory, but only to
        // look. Besides the Humanoid methods above, the methods below (the private ones patched by string name) are where
        // the inventory, chest, crafting and shop windows change anything.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
        public static bool InventoryGui_OnSelectedItem_Prefix()
        {
            return !TimeStopHelper.IsPlayerFrozen;
        }

        // Only starting a craft is blocked: one that was already running when the freeze started may finish.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(InventoryGui), "OnCraftPressed")]
        public static bool InventoryGui_OnCraftPressed_Prefix()
        {
            return !TimeStopHelper.IsPlayerFrozen;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InventoryGui), "RepairOneItem")]
        public static bool InventoryGui_RepairOneItem_Prefix()
        {
            return !TimeStopHelper.IsPlayerFrozen;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InventoryGui), "OnTakeAll")]
        public static bool InventoryGui_OnTakeAll_Prefix()
        {
            return !TimeStopHelper.IsPlayerFrozen;
        }

        // Every "place stacks" ends here: the button, holding the use key, and the chest owner's answer to that
        // (Container.RPC_StackResponse), which can arrive after the freeze has started.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Inventory), nameof(Inventory.StackAll))]
        public static bool Inventory_StackAll_Prefix(ref int __result)
        {
            if (!TimeStopHelper.IsPlayerFrozen)
                return true;

            __result = 0;
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(StoreGui), "BuySelectedItem")]
        public static bool StoreGui_BuySelectedItem_Prefix()
        {
            return !TimeStopHelper.IsPlayerFrozen;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(StoreGui), "SellItem")]
        public static bool StoreGui_SellItem_Prefix()
        {
            return !TimeStopHelper.IsPlayerFrozen;
        }

        // Pauses the player's queued actions (private - patched by string name): reloading a crossbow, and equipping or
        // unequipping that was already running. They go on after the freeze.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), "UpdateActionQueue")]
        public static bool Player_UpdateActionQueue_Prefix(Player __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        // An attack button held when the freeze starts stays "held", because PlayerController is blocked. Without this, a
        // bow would keep drawing and draining stamina. The draw goes on after the freeze. This is also where the game
        // queues a crossbow reload by itself (private - patched by string name).
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), "PlayerAttackInput")]
        public static bool Player_PlayerAttackInput_Prefix(Player __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        // Pauses the attack in progress. Most attacks already stop with the animation, but one that fires a burst runs on
        // its own timer (Attack.UpdateProjectile) and would keep firing and using eitr (private - patched by string name).
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Humanoid), "UpdateAttack")]
        public static bool Humanoid_UpdateAttack_Prefix(Humanoid __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        // Without stamina in deep water the player takes drowning damage here every second, and a frozen player can't swim
        // out (protected - patched by string name). DeathCreditPatchesWBTI's postfix on it still runs.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), "OnSwimming")]
        public static bool Player_OnSwimming_Prefix(Player __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        // A saddled tame has its own drowning damage, in Sadle.FixedUpdate, which goes on while its AI is off. These two
        // (private - patched by string name) also cover a tame that isn't frozen itself ("Freeze creatures" is off) but
        // whose rider is, and so can't stop it. Both only act on the tame's owner.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Sadle), "UpdateDrown")]
        public static bool Sadle_UpdateDrown_Prefix(Sadle __instance)
        {
            return !TimeStopHelper.IsTameOrRiderFrozen(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Sadle), "UseStamina")]
        public static bool Sadle_UseStamina_Prefix(Sadle __instance)
        {
            return !TimeStopHelper.IsTameOrRiderFrozen(__instance);
        }

        // Runs on the rider's game (private - patched by string name). The saddle keeps its last speed during a freeze, so
        // a tame that was running would keep raising the riding skill.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Sadle), "UpdateRidingSkill")]
        public static bool Sadle_UpdateRidingSkill_Prefix(Sadle __instance)
        {
            return !TimeStopHelper.IsTameOrRiderFrozen(__instance);
        }

        // Private - patched by string name.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), "AutoPickup")]
        public static bool Player_AutoPickup_Prefix(Player __instance)
        {
            return !(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), nameof(Player.StartGuardianPower))]
        public static bool Player_StartGuardianPower_Prefix(Player __instance, ref bool __result)
        {
            if (!(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer))
                return true;

            __result = false;
            return false;
        }

        // Sitting down, the emote wheel and emotes typed in chat all start here.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), nameof(Player.StartEmote))]
        public static bool Player_StartEmote_Prefix(Player __instance, ref bool __result)
        {
            if (!(TimeStopHelper.IsPlayerFrozen && __instance == Player.m_localPlayer))
                return true;

            __result = false;
            return false;
        }

        // The sit key also makes a sitting player stand up (protected - patched by string name).
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player), "StopEmote")]
        public static bool Player_StopEmote_Prefix(Player __instance)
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
