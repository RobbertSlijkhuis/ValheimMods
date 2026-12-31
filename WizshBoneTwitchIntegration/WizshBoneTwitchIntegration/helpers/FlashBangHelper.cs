using Jotunn.Managers;
using System.Collections;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.TwitchIntegration;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal class FlashBangHelper
    {
        public static int width = Screen.width;
        public static int height = Screen.height;

        // Hard backstop for the white-screen-sticks-forever bug: if the effect never reaches its
        // own cleanup (host coroutine killed by a scene change, an exception mid-effect, etc.),
        // this guarantees the overlay and HUD get cleared regardless of what went wrong.
        private const float SafetyTimeoutSeconds = 60f;

        // Ground explosions are placed on a fixed world-space ring around the player (not relative
        // to facing direction), so the effect reads the same no matter which way they're looking.
        private const int GroundExplosionCount = 6;
        private const float GroundExplosionRadius = 3f;

        // flashStartDuration defaults to 0, which snaps the screen to solid white the same frame
        // the ring explosions spawn - before their particle systems ever render a frame. Give the
        // explosions a brief window on screen before the flash takes over.
        private const float GroundExplosionLeadTime = 0.3f;

        // Other players within this many meters of the streamer's flashbang are flashed too. Fixed
        // on purpose and enforced by the RECEIVER, so no redeem config can widen it. The sent
        // position itself is trusted - a modified client could fake it, which is accepted.
        private const float NearbyPlayerRadius = 20f;
        private const string FlashRpcName = "WBTI_Flashbang";

        // Every overlay until it is destroyed, for ClearUI. Can be more than one: an overlay still fades out for a few
        // seconds after its effect is done, and the next flashbang in the queue can start in that time.
        private static readonly List<GameObject> s_flashes = new List<GameObject>();

        /// <summary>Queues a Flashbang redeem of this player.</summary>
        public static void Enqueue(TwitchCustomRewards customRewards, RedeemData redeem, CustomRewardEvent customRewardEvent)
        {
            FlashBangData data = redeem.flashbangData;
            bool ignoreWard = redeem.ignoreWard;

            customRewards.GetQueue(RedeemType.Flashbang).Enqueue(
                run => AttachFlashBang(customRewards, run, data, ignoreWard, remote: false), customRewardEvent, redeem);
        }

        // Triggered by another player's flashbang, with this player's own Flashbang redeem. Nothing to complete or refund.
        private static void EnqueueRemote(TwitchCustomRewards customRewards, RedeemData redeem)
        {
            FlashBangData data = redeem.flashbangData;
            bool ignoreWard = redeem.ignoreWard;

            customRewards.GetQueue(RedeemType.Flashbang).Enqueue(
                run => AttachFlashBang(customRewards, run, data, ignoreWard, remote: true));
        }

        // Called from GameStart_Postfix (not Awake: ZRoutedRpc is created in ZNet.Awake, so it may not
        // exist yet during Game.Awake). ZRoutedRpc.instance is recreated per session; vanilla
        // registers its own RPCs in Game.Start too.
        // ZRoutedRpc.Register uses Dictionary.Add (throws on a duplicate name) and its function table
        // is private, so remember which instance we already registered on and skip a repeat call.
        private static ZRoutedRpc s_registeredRpc;

        public static void RegisterRpc()
        {
            ZRoutedRpc rpc = ZRoutedRpc.instance;

            if (rpc == null || ReferenceEquals(rpc, s_registeredRpc))
                return;

            try
            {
                rpc.Register<Vector3>(FlashRpcName, RPC_Flashbang);
                s_registeredRpc = rpc;
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Could not register the Flashbang RPC: " + e);
            }
        }

        // Runs on every client (including the sender) - decides locally whether this player is hit
        // and, if so, flashes them with THEIR OWN profile's Flashbang redeem settings.
        private static void RPC_Flashbang(long sender, Vector3 origin)
        {
            try
            {
                if (ZRoutedRpc.instance == null)
                    return;

                // The sender already runs their own flash through the normal redeem path.
                if (sender == ZDOMan.GetSessionID())
                    return;

                // A dedicated server (and anyone dead or loading) has no local player.
                Player local = Player.m_localPlayer;
                if (local == null)
                    return;

                if (Vector3.Distance(local.transform.position, origin) > NearbyPlayerRadius)
                    return;

                // This player's own rejection settings apply, same as for a redeem of their own.
                // (Teleporting is already skipped unconditionally by AttachFlashBang.)
                ProfileSettingsData settings = ProfileSettingsHelper.Current;

                if (settings.rejectWhenPaused && MenuStateHelper.IsInMenu())
                    return;

                if (settings.rejectWhenSleeping && local.IsSleeping())
                    return;

                // No Flashbang in this player's profile = they opted out, don't flash them.
                RedeemData redeem = RedeemHelper.redeems.Find(item => item.enabled && item.type == RedeemType.Flashbang && item.flashbangData != null);
                if (redeem == null)
                    return;

                TwitchCustomRewards customRewards = Game.instance?.gameObject.GetComponent<TwitchCustomRewards>();
                if (customRewards == null)
                    return;

                EnqueueRemote(customRewards, redeem);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("FlashBangHelper.RPC_Flashbang failed: " + e);
            }
        }

        // Runs in the Flashbang queue (RedeemQueue), which refunds the redeem when this throws before run.Started().
        // The fades run on the host, not on the player: the game removes the player 10 seconds after a death.
        // ignoreWard: the redeem ignores safe zones (for another player's flashbang: this player's own Flashbang redeem).
        // remote: triggered by another player's flashbang. The delay already elapsed on their side and the ground
        // explosions already replicate to us, so both are skipped.
        private static IEnumerator AttachFlashBang(MonoBehaviour host, RedeemRun run, FlashBangData flashbangData, bool ignoreWard, bool remote)
        {
            if (!remote)
                yield return new WaitForSeconds(flashbangData.delay);

            // Null from the moment the game removes the dead player (10 seconds after the death) until the respawn.
            // Before that the flash still comes.
            if (Player.m_localPlayer == null)
                throw run.Reject("the streamer is not alive at the moment!", "Player is not alive");

            if (Player.m_localPlayer.IsTeleporting())
                throw run.Reject("the streamer is currently teleporting and can't react!", "Player is teleporting");

            if (!ignoreWard && TwitchSafeZone.IsLocalPlayerInSafeZone())
                throw run.Reject("the streamer is inside a Twitch safe zone!", "Player is in safe zone");

            if (GameCamera.instance == null)
                throw run.Reject("something went wrong!", "Flashbang: GameCamera.instance is null", ExceptionType.Error);

            if (!remote)
            {
                Vector3 origin = Player.m_localPlayer.transform.position;
                SpawnGroundExplosions(origin, flashbangData.soundVolume);

                // Only the position goes out; each receiver applies NearbyPlayerRadius itself.
                ZRoutedRpc.instance?.InvokeRoutedRPC(ZRoutedRpc.Everybody, FlashRpcName, origin);
            }

            yield return new WaitForSeconds(GroundExplosionLeadTime);

            yield return new WaitForEndOfFrame();

            GameObject camera = GameCamera.instance.gameObject;
            GameObject flash = GameObject.Instantiate(WizshBoneTwitchIntegration.Instance.prefabs.Flashbang, camera.transform);
            s_flashes.RemoveAll(item => item == null);
            s_flashes.Add(flash);

            // The overlay exists from here on, and further down the Hud is hidden - a C# try/finally (yield
            // return is not allowed inside a try with a catch clause) guarantees that an exception
            // anywhere in the effect still restores the Hud and clears the overlay instead of leaving
            // the screen stuck.
            bool finishedNormally = false;
            try
            {
                host.StartCoroutine(SafetyTimeoutWatchdog(flash));

                Transform canvasAfterImageTransform = flash.transform.Find("Canvas_AfterImage");
                Transform canvasFlashTransform = flash.transform.Find("Canvas_Flash");

                if (canvasAfterImageTransform == null || canvasFlashTransform == null)
                    throw run.Reject("something went wrong!", "Could not find canvas transforms on Flashbang prefab", ExceptionType.Error);

                Transform afterImageTransform = canvasAfterImageTransform.Find("AfterImage");
                Transform flashTransform = canvasFlashTransform.Find("Flash");
                Transform soundTransform = flash.transform.Find("SFX");

                if (afterImageTransform == null || flashTransform == null || soundTransform == null)
                    throw run.Reject("something went wrong!", "Could not find child transforms on Flashbang prefab", ExceptionType.Error);

                CanvasGroup canvasAfterImageGroup = canvasAfterImageTransform.gameObject.GetComponent<CanvasGroup>();
                CanvasGroup canvasFlashGroup = canvasFlashTransform.gameObject.GetComponent<CanvasGroup>();

                if (canvasAfterImageGroup == null || canvasFlashGroup == null)
                    throw run.Reject("something went wrong!", "Could not find CanvasGroups on Flashbang prefab", ExceptionType.Error);

                ZSFX zsfx = soundTransform.gameObject.GetComponent<ZSFX>();
                if (zsfx != null)
                {
                    zsfx.m_maxVol = flashbangData.soundVolume;
                    zsfx.m_minVol = flashbangData.soundVolume;
                }

                Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();

                Sprite img = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100);

                Image afterImage = afterImageTransform.gameObject.GetComponent<Image>();
                Image flashImage = flashTransform.gameObject.GetComponent<Image>();

                if (afterImage != null)
                    afterImage.sprite = img;

                if (flashImage != null)
                {
                    Color color;
                    ColorUtility.TryParseHtmlString(flashbangData.flashColor, out color);
                    flashImage.color = color;
                }

                run.Started();

                if (flashbangData.flashStartDuration == 0f)
                {
                    canvasFlashGroup.alpha = 1f;
                }
                else
                {
                    host.StartCoroutine(LerpHelper.LerpCanvasGroup(canvasFlashGroup, 0f, 1f, flashbangData.flashStartDuration));
                    yield return new WaitForSeconds(flashbangData.flashStartDuration);
                }

                // flash (and its canvasFlashGroup/canvasAfterImageGroup children) can be destroyed
                // out from under this coroutine while it's suspended: OnSpawned_Postfix calls
                // ClearUI() when the player respawns mid-effect. Bail out cleanly instead of touching
                // a destroyed component below, which throws a MissingReferenceException.
                if (flash == null)
                    yield break;

                if (EnemyHud.instance != null) EnemyHud.instance.gameObject.SetActive(false);
                if (MessageHud.instance != null) MessageHud.instance.gameObject.SetActive(false);
                if (Hud.instance != null) Hud.instance.gameObject.SetActive(false);

                yield return new WaitForSeconds(flashbangData.flashDuration);

                if (flash == null)
                    yield break;

                canvasAfterImageGroup.alpha = 1f;
                host.StartCoroutine(LerpHelper.LerpCanvasGroup(canvasFlashGroup, 1f, 0f, flashbangData.flashEndDuration));

                yield return new WaitForSeconds(1f);

                if (flash == null)
                    yield break;

                host.StartCoroutine(LerpHelper.LerpCanvasGroup(canvasAfterImageGroup, 1f, 0f, flashbangData.flashEndDuration));
                ZNetViewHelper.Destroy(flash, flashbangData.flashEndDuration + 1f);

                yield return new WaitForSeconds(flashbangData.flashEndDuration / 2);

                if (EnemyHud.instance != null) EnemyHud.instance.gameObject.SetActive(true);
                if (MessageHud.instance != null) MessageHud.instance.gameObject.SetActive(true);
                if (Hud.instance != null) Hud.instance.gameObject.SetActive(true);

                finishedNormally = true;
            }
            finally
            {
                if (!finishedNormally)
                {
                    // Interrupted before the delayed destroy above got scheduled/completed - force
                    // an immediate cleanup instead of leaving the overlay/Hud stuck.
                    Jotunn.Logger.LogWarning("FlashBangHelper: Effect ended abnormally, forcing cleanup.");
                    ZNetViewHelper.Destroy(flash);
                    RestoreHud();
                }
            }
        }

        private static IEnumerator SafetyTimeoutWatchdog(GameObject flash)
        {
            yield return new WaitForSeconds(SafetyTimeoutSeconds);

            if (flash == null)
                yield break;

            Jotunn.Logger.LogWarning("FlashBangHelper: Flashbang UI did not clear within the safety timeout, forcing cleanup.");
            ZNetViewHelper.Destroy(flash);
            RestoreHud();
        }

        // Purely visual/sound - the ring is spectacle for the flashbang, not damage, so any Aoe
        // damage the explosion prefab carries by default is stripped before it can hurt the
        // player standing at the center of the ring. Both prefabs carry their own ZNetView, so
        // ZNetView.Awake() registers and replicates them to every other client regardless of
        // which Instantiate call spawned them - no custom sync needed here.
        private static void SpawnGroundExplosions(Vector3 center, float soundVolume)
        {
            GameObject explosionFX = PrefabManager.Instance.GetPrefab("vfx_BombBlob_explode_frost");
            GameObject explosionSFX = PrefabManager.Instance.GetPrefab("sfx_oozebomb_explode");

            if (explosionFX == null || explosionSFX == null)
            {
                Jotunn.Logger.LogWarning("FlashBangHelper: Could not find explosion prefabs, skipping ground explosions.");
                return;
            }

            bool indoor = Player.m_localPlayer != null && Player.m_localPlayer.InInterior();

            for (int i = 0; i < GroundExplosionCount; i++)
            {
                float angle = i * Mathf.PI * 2f / GroundExplosionCount;
                Vector3 candidate = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * GroundExplosionRadius;

                bool foundGround = TransformHelper.TryGetGroundHeight(candidate, center.y, indoor, out float height);
                if (!foundGround)
                    height = center.y;

                candidate.y = height;

                GameObject explosionInstance = UnityEngine.Object.Instantiate(explosionFX, candidate, Quaternion.identity);
                GameObject soundInstance = UnityEngine.Object.Instantiate(explosionSFX, candidate, Quaternion.identity);

                Aoe[] aoes = explosionInstance.GetComponentsInChildren<Aoe>(true);
                foreach (Aoe aoe in aoes)
                {
                    aoe.m_damage = new HitData.DamageTypes();
                    aoe.m_spawnOnHitTerrain = null;
                }

                ZSFX zsfx = soundInstance.GetComponentInChildren<ZSFX>(true);
                if (zsfx != null)
                {
                    zsfx.m_maxVol = soundVolume;
                    zsfx.m_minVol = soundVolume;
                }
            }
        }

        private static void RestoreHud()
        {
            if (EnemyHud.instance != null) EnemyHud.instance.gameObject.SetActive(true);
            if (MessageHud.instance != null) MessageHud.instance.gameObject.SetActive(true);
            if (Hud.instance != null) Hud.instance.gameObject.SetActive(true);
        }

        // On a respawn, and from GameAwake_Postfix: a logout or world change mid-effect destroys the host, and Unity then
        // drops the coroutine without ever reaching its finally block.
        public static void ClearUI()
        {
            foreach (GameObject flash in s_flashes)
                ZNetViewHelper.Destroy(flash);

            s_flashes.Clear();
            RestoreHud();
        }
    }
}
