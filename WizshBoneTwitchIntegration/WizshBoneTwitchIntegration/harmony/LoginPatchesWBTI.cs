using HarmonyLib;
using System;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Gui;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.TwitchIntegration;

namespace WizshBoneTwitchIntegration.Harmony
{
    [HarmonyPatch]
    public class LoginPatchesWBTI
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Game), "Awake")]
        public static void GameAwake_Postfix()
        {
            try
            {
                Game.instance.gameObject.AddComponent<TwitchChat>();
                Game.instance.gameObject.AddComponent<TwitchCustomRewards>();
                Game.instance.gameObject.AddComponent<TwitchAuth>();
                Game.instance.gameObject.AddComponent<TwitchChatting>();
                Game.instance.gameObject.AddComponent<StatusEffectManager>();
                Game.instance.gameObject.AddComponent<LeaderboardFlusher>();
                Game.instance.gameObject.AddComponent<WizshBoneGUI>();

                TwitchSafeZone.ResetLocalPlayerZoneCount();
                TwitchSafeZone.ResetActiveSafeZones();
                FlashBangHelper.ResetQueue();
                DetonateHelper.ResetQueue();
                SlipperyGroundHelper.ResetState();
                DeathCreditHelper.Reset();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Could not add Twitch components in GameAwake_Postfix: " + e);
            }
        }

        // Game.OnDestroy runs when the game session ends in any way: logout and disconnect load the main menu scene,
        // which destroys Game, and quitting destroys every object.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Game), "OnDestroy")]
        public static void GameOnDestroy_Postfix()
        {
            try
            {
                // Sync offers and the Messages list are for one game session only.
                ProfileSyncHelper.ResetSession();
                MessageLog.Clear();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning("[WBTI] Could not clear the session's syncs and messages in GameOnDestroy_Postfix: " + e);
            }
        }

        // Game.Start, not Awake: ZRoutedRpc is created in ZNet.Awake, which isn't guaranteed to have
        // run before Game.Awake. Vanilla registers its own RPCs in Game.Start for the same reason.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Game), "Start")]
        public static void GameStart_Postfix()
        {
            try
            {
                FlashBangHelper.RegisterRpc();
                ChatBubbleSyncHelper.RegisterRpc();
                ClaimRequestHelper.RegisterRpc();
                FreezeSyncHelper.RegisterRpc();
                DeathCreditHelper.RegisterRpc();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Could not register RPCs in GameStart_Postfix: " + e);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Menu), "OnLogoutYes")]
        public static bool OnLogoutYes_Postfix()
        {
            try
            {
                TwitchAuth auth = Game.instance.gameObject.GetComponent<TwitchAuth>();

                if (auth == null)
                    return true;

                if (auth.m_loggedIn)
                {
                    if (auth.m_customRewards.HasUnresolvedRedeems())
                    {
                        WizshBoneGUI gui = Game.instance.gameObject.GetComponent<WizshBoneGUI>();
                        gui?.ShowExitConfirm(
                            title:       "Log Out",
                            description: "Pending redeems can no longer be completed or refunded. Log out anyway?",
                            onConfirm:   () =>
                            {
                                ExtraConfigHelper.WriteBannedUsersToFile(auth.m_customRewards.m_bannedUsers);
                                auth.LogoutBackToMainMenu();
                            },
                            confirmText: "Log Out",
                            cancelText:  "Open History",
                            onCancel:    () => gui?.ShowHistory()
                        );
                        return false;
                    }

                    ExtraConfigHelper.WriteBannedUsersToFile(auth.m_customRewards.m_bannedUsers);
                    auth.LogoutBackToMainMenu();
                    return false;
                }

                return true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Could not clear rewards on OnLogoutYes_Postfix: " + e);
                return true;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Menu), "OnQuitYes")]
        public static bool OnQuitYes_Prefix(ref Menu __instance)
        {
            try
            {
                if (__instance == null)
                    return true;

                TwitchAuth auth = Game.instance.gameObject.GetComponent<TwitchAuth>();

                if (auth == null)
                    return true;

                if (auth.m_loggedIn)
                {
                    if (auth.m_customRewards.HasUnresolvedRedeems())
                    {
                        WizshBoneGUI gui = Game.instance.gameObject.GetComponent<WizshBoneGUI>();
                        gui?.ShowExitConfirm(
                            title:       "Quit Game",
                            description: "Pending redeems can no longer be completed or refunded. Quit anyway?",
                            onConfirm:   () =>
                            {
                                ExtraConfigHelper.WriteBannedUsersToFile(auth.m_customRewards.m_bannedUsers);
                                auth.LogoutQuitApplication();
                            },
                            confirmText: "Quit",
                            cancelText:  "Open History",
                            onCancel:    () => gui?.ShowHistory()
                        );
                        return false;
                    }

                    ExtraConfigHelper.WriteBannedUsersToFile(auth.m_customRewards.m_bannedUsers);
                    auth.LogoutQuitApplication();
                    return false;
                }

                return true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Could not clear rewards on OnQuitYes_Prefix: " + e);
                return true;
            }
        }
    }
}
