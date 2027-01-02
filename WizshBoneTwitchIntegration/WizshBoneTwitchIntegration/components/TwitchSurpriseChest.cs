using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// A surprise chest carries everything it needs in its own ZDO: its settings with the loot that was picked when it
    /// spawned (YAML), whether it is open, and which loot entry is next. No client needs the redeem. Only the owner
    /// opens it, hands out the loot and removes it, and any later owner continues from what the ZDO says.
    /// </summary>
    internal class TwitchSurpriseChest : MonoBehaviour
    {
        private const string RequestOpenRpc = "WBTI_SurpriseChest_RequestOpen";

        private static readonly int s_dataHash         = "WBTI_SurpriseChest_Data".GetStableHashCode();
        private static readonly int s_redeemerNameHash = "WBTI_SurpriseChest_RedeemerName".GetStableHashCode();
        private static readonly int s_redeemTitleHash  = "WBTI_SurpriseChest_RedeemTitle".GetStableHashCode();
        private static readonly int s_ignoreWardHash   = "WBTI_SurpriseChest_IgnoreWard".GetStableHashCode();
        private static readonly int s_openedHash       = "WBTI_SurpriseChest_Opened".GetStableHashCode();
        private static readonly int s_nextItemHash     = "WBTI_SurpriseChest_NextItem".GetStableHashCode();

        // The player the loot creatures follow (when commandable or "always follow owner"): the streamer, written at
        // spawn, replaced by whoever opens the chest. Empty for a chest without one: they follow the owner that hands them out.
        private static readonly int s_followPlayerHash = "WBTI_SurpriseChest_FollowPlayer".GetStableHashCode();

        // MIGRATION(1.0.3): 1.0.2 surprise chests.
        // "redeemer|title" of a chest saved before it carried its own settings. Only read, to migrate it.
        private static readonly int s_legacyDataHash = "SurpriseChestData_WBTI".GetStableHashCode();

        // How long a chest that needs no interaction stays closed.
        private const float AutoOpenDelay = 1.5f;

        // From opening to the first piece of loot, so the open animation can finish.
        private const float FirstItemDelay = 4f;

        // How long the chest lingers after its last piece of loot has come out, before removing itself.
        private const float DespawnDelayAfterLoot = 10f;

        // What the owner is waiting to do (see GetNextStep). Zero and up is the index of the loot entry to hand out.
        private const int StepNone = -1;
        private const int StepAutoOpen = -2;
        private const int StepDespawn = -3;

        private ZNetView m_netView;

        // The open state this copy has shown, following the ZDO "opened" flag (see Update()), like vanilla Door keeps
        // its animator state.
        private bool m_openHandledLocally;

        // The chest was already open when this copy was created (a reload, a portal, a player arriving later): the lid
        // still opens, but the opening effect only plays on a game that has the chest loaded when it opens.
        private bool m_openedBeforeLoad;

        // The settings were read from the ZDO. Failed: they are there, but can't be read.
        private bool m_loaded;
        private bool m_loadFailed;

        private bool m_wasOwner;
        private bool m_migrationTried; // MIGRATION(1.0.3): 1.0.2 surprise chests.
        private int m_step = StepNone;
        private float m_stepStartedAt;

        private string m_redeemerName;
        private string m_redeemTitle;
        private bool m_ignoreWard;
        private float m_force;
        private List<SurpriseChestSpawnData> m_items;
        // TODO: implement mimic behaviour
        private bool m_mimic;
        private int m_yeetChance = 5;
        private float m_spawnDelay = 0.7f;
        private Transform m_spawnPoint;
        private Quaternion m_spawnPointOriginalRotation;

        public bool m_interact;
        public TwitchSurpriseChestInteract m_surpriseChestInteract;
        public string m_type;

        public bool IsOpened => m_netView != null && m_netView.IsValid() && m_netView.GetZDO().GetBool(s_openedHash, false);

        EffectList chestOpeningEffects = new EffectList();
        EffectList despawnEffect = new EffectList();
        EffectList spawnEffects = new EffectList();
        EffectList spawnItemEffects = new EffectList();

        private Minimap.PinData m_mapPin;

        public void Awake()
        {
            try
            {
                chestOpeningEffects = WizshBoneTwitchIntegration.Instance.effectLists.ChestOpenEffect;
                despawnEffect = WizshBoneTwitchIntegration.Instance.effectLists.SpawnEffectMedium;
                spawnEffects = WizshBoneTwitchIntegration.Instance.effectLists.SpawnEffectMedium;
                spawnItemEffects = WizshBoneTwitchIntegration.Instance.effectLists.SpawnItemEffect;

                m_netView = gameObject.GetComponent<ZNetView>();
                m_surpriseChestInteract = transform.Find("chest_top").gameObject.GetComponent<TwitchSurpriseChestInteract>();
                m_spawnPoint = transform.Find("spawnpoint");
                m_spawnPointOriginalRotation = m_spawnPoint.rotation;

                m_netView?.Register<string>(RequestOpenRpc, RPC_RequestOpen);

                m_openedBeforeLoad = IsOpened;
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("TwitchSurpriseChest.Awake failed: " + e);
            }
        }

        /// <summary>
        /// Called on the client that spawns the chest. <paramref name="chestData"/> is the chest's own copy with its
        /// loot already picked (<see cref="SurpriseChestHelper.RollLoot"/>), never the redeem's.
        /// </summary>
        public void Init(SurpriseChestData chestData, CustomRewardEvent customRewardEvent, bool ignoreWard)
        {
            WriteData(chestData, customRewardEvent.RedeemerId, customRewardEvent.RedeemerName, customRewardEvent.CustomRewardTitle, ignoreWard);

            // The streamer, who is the local player here: a chest that opens by itself has no opener.
            if (Player.m_localPlayer != null)
                m_netView.GetZDO().Set(s_followPlayerHash, Player.m_localPlayer.GetPlayerName());

            gameObject.GetComponent<TwitchBasePersistentData>()?.SetRedeemId(customRewardEvent.RedeemId);
            RedeemerTagHelper.Apply(gameObject, customRewardEvent);

            TryLoad();
            TriggerSpawnEffects();
        }

        // One-time config, written by the chest's owner: the spawner, or whoever migrates an old chest.
        private void WriteData(SurpriseChestData chestData, string redeemerId, string redeemerName, string redeemTitle, bool ignoreWard)
        {
            ZDO zdo = m_netView.GetZDO();

            zdo.Set(s_redeemerNameHash, redeemerName ?? "");
            zdo.Set(s_redeemTitleHash, redeemTitle ?? "");
            zdo.Set(s_ignoreWardHash, ignoreWard);

            // For the creatures that come out: another player's game can be the one that hands out the loot.
            SpawnerSettings.Local(redeemerId, redeemerName).Write(zdo);

            zdo.Set(s_dataHash, DataYamlHelper.ToYaml(chestData));
        }

        // Called from Update until it succeeds: an old chest only gets its settings once its owner migrates it.
        private void TryLoad()
        {
            if (m_loaded || m_loadFailed)
                return;

            ZDO zdo = m_netView.GetZDO();
            string yaml = zdo.GetString(s_dataHash, "");

            if (yaml == "")
                return;

            SurpriseChestData chestData = DataYamlHelper.FromYaml<SurpriseChestData>(yaml);

            if (chestData == null)
            {
                m_loadFailed = true;
                return;
            }

            m_redeemerName = zdo.GetString(s_redeemerNameHash, "");
            m_redeemTitle = zdo.GetString(s_redeemTitleHash, "");
            m_ignoreWard = zdo.GetBool(s_ignoreWardHash, false);
            ApplyChestData(chestData);
            m_loaded = true;

            if (Minimap.instance != null)
                m_mapPin = Minimap.instance.AddPin(transform.position, Minimap.PinType.Icon3, "Surprise Chest", false, false);
        }

        private void ApplyChestData(SurpriseChestData chestData)
        {
            m_force = chestData.force;
            m_items = chestData.items;
            m_interact = chestData.interact;
            m_mimic = chestData.mimicChance == 0 ? false : Random.Range(0, 100) <= chestData.mimicChance;
            m_spawnDelay = chestData.spawnDelay;
            m_type = chestData.type;
            m_yeetChance = chestData.yeetChance;
        }

        // MIGRATION(1.0.3): 1.0.2 surprise chests.
        // A closed chest saved before it carried its own settings: its owner picks the loot now and writes everything,
        // if it has the redeem. Without the redeem nothing is written, and the next load or owner tries again.
        private void MigrateOldChest()
        {
            if (m_migrationTried)
                return;

            m_migrationTried = true;

            string legacyData = m_netView.GetZDO().GetString(s_legacyDataHash, "");

            if (legacyData == "")
                return;

            int separator = legacyData.IndexOf('|');
            string redeemerName = separator < 0 ? legacyData : legacyData.Substring(0, separator);
            string redeemTitle = separator < 0 ? "" : legacyData.Substring(separator + 1);

            TwitchBasePersistentData baseData = gameObject.GetComponent<TwitchBasePersistentData>();
            RedeemData redeem = RedeemHelper.FindRedeem(baseData?.RedeemId, redeemTitle);

            if (redeem == null || redeem.chestData == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not find the redeem of an old surprise chest ('{redeemTitle}'), so it can't be opened.");
                return;
            }

            // A chest saved before ids were stored gets its id written now.
            baseData?.SetRedeemId(redeem.id);

            WriteData(SurpriseChestHelper.RollLoot(redeem.chestData, redeem.ignoreWard), TwitchBasePersistentData.ReadRedeemerId(m_netView.GetZDO()), redeemerName, redeemTitle, redeem.ignoreWard);
            TryLoad();
        }

        // Asks the owner to open the chest. Only the owner writes the "opened" flag, so two players interacting at the
        // same time can't each spawn the loot. A request that gets lost leaves the chest closed, to be tried again. The
        // open animation/effect is NOT played from here - every client (including this one) picks that up from Update()
        // reading the flag back.
        public bool TryTriggerOpen()
        {
            if (m_netView == null || !m_netView.IsValid() || IsOpened || Player.m_localPlayer == null)
                return false;

            m_netView.InvokeRPC(RequestOpenRpc, Player.m_localPlayer.GetPlayerName());
            return true;
        }

        // Without an owner the request goes to everyone, hence the owner check. The opener is saved with the flag, so
        // the loot creatures follow them whichever game hands the loot out.
        private void RPC_RequestOpen(long sender, string openerName)
        {
            try
            {
                if (!m_netView.IsValid() || !m_netView.IsOwner() || IsOpened)
                    return;

                TryLoad();

                if (!m_loaded)
                    return;

                if (!string.IsNullOrEmpty(openerName))
                    m_netView.GetZDO().Set(s_followPlayerHash, openerName);

                m_netView.GetZDO().Set(s_openedHash, true);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("TwitchSurpriseChest.RPC_RequestOpen failed: " + e);
            }
        }

        private void PlayOpenEffects()
        {
            m_surpriseChestInteract.m_animator.SetTrigger("Open");

            if (!m_openedBeforeLoad)
                TriggerChestOpeningEffect();
        }

        // The despawn effect is NOT played from here: OnDestroy also runs when the chest merely
        // unloads (owner walks away) or is deleted by WBTIRemoveChests, and by this point the ZDO is
        // already reset so ownership can't be checked. RunStep plays it on a real despawn.
        public void OnDestroy()
        {
            try
            {
                if (m_mapPin != null && Minimap.instance != null)
                    Minimap.instance.RemovePin(m_mapPin);
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("TwitchSurpriseChest.OnDestroy failed: " + e);
            }
        }

        public void Update()
        {
            try
            {
                if (m_mapPin != null)
                    m_mapPin.m_pos = transform.position;

                if (m_netView == null || !m_netView.IsValid())
                    return;

                TryLoad();

                // Every replicated instance of this chest reacts identically to the shared "opened" ZDO
                // flag instead of only the client that set it - see the no-RPC ZDO pattern in CLAUDE.md.
                if (!m_openHandledLocally && IsOpened)
                {
                    m_openHandledLocally = true;
                    PlayOpenEffects();
                }

                UpdateAsOwner();
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("TwitchSurpriseChest.Update failed: " + e);
            }
        }

        // The owner runs the chest: what to do next follows from the ZDO alone, so a new owner (or this one after a
        // reload) simply continues. Only the wait isn't saved; it starts over with every new step and every new owner.
        private void UpdateAsOwner()
        {
            if (!m_netView.IsOwner())
            {
                m_wasOwner = false;
                return;
            }

            if (!m_wasOwner)
            {
                m_wasOwner = true;
                m_migrationTried = false; // MIGRATION(1.0.3): 1.0.2 surprise chests.
                m_step = StepNone;
            }

            // Respawning or still loading: spawning loot (and picking it, for an old chest) needs the local player.
            if (Player.m_localPlayer == null)
                return;

            int step = GetNextStep(out float wait);

            if (step != m_step)
            {
                m_step = step;
                m_stepStartedAt = Time.time;
            }

            if (step == StepNone || Time.time - m_stepStartedAt < wait)
                return;

            // Restarted up front, so a step that fails is tried again after its wait instead of every frame.
            m_stepStartedAt = Time.time;
            RunStep(step);
        }

        private int GetNextStep(out float wait)
        {
            wait = 0f;

            if (!IsOpened)
            {
                // MIGRATION(1.0.3): 1.0.2 surprise chests.
                if (!m_loaded && !m_loadFailed)
                    MigrateOldChest();

                // A closed chest whose settings can't be read (m_loadFailed) stays closed on purpose, not removed: a
                // later version of the mod may read them again, and then the chest still opens with its loot.
                if (!m_loaded || m_interact)
                    return StepNone;

                wait = AutoOpenDelay;
                return StepAutoOpen;
            }

            int nextItem = m_netView.GetZDO().GetInt(s_nextItemHash, 0);

            if (m_loaded && m_items != null && nextItem < m_items.Count)
            {
                wait = nextItem == 0 ? FirstItemDelay : m_spawnDelay;
                return nextItem;
            }

            // Also an open chest without settings: an old one that got stuck open, with nothing left to hand out.
            wait = DespawnDelayAfterLoot;
            return StepDespawn;
        }

        private void RunStep(int step)
        {
            if (step == StepAutoOpen)
            {
                m_netView.GetZDO().Set(s_openedHash, true);
                return;
            }

            if (step == StepDespawn)
            {
                TriggerDespawnEffects();
                ZNetViewHelper.Destroy(gameObject);
                return;
            }

            // Raised before the entry spawns: an error then loses this one entry at most, and never repeats it.
            m_netView.GetZDO().Set(s_nextItemHash, step + 1);

            // A creature can have reached its Max spawned limit since the loot was picked; it is skipped then.
            if (new SurpriseChestHelper.LootDraw().IsSpawnable(m_items[step]))
                SpawnItem(m_items[step], step);
        }

        private void SpawnItem(SurpriseChestSpawnData spawnData, int index)
        {
            try
            {
                float force = m_yeetChance > 0 && Random.Range(0, 100) <= m_yeetChance ? 1000f : m_force;

                m_spawnPoint.rotation = m_spawnPointOriginalRotation;
                m_spawnPoint.Rotate(Vector3.up, ChangeAngleByIndex(index));

                if (spawnData.creatureData != null)
                {
                    // The loot creatures credit the chest redeem's redeemer (tag read from this chest's base data).
                    TwitchBasePersistentData chestTag = gameObject.GetComponent<TwitchBasePersistentData>();
                    string chestRedeemerId = chestTag != null && chestTag.HasRedeemer ? chestTag.RedeemerId : null;
                    string followPlayerName = m_netView.GetZDO().GetString(s_followPlayerHash, "");

                    // This game can be another player's (the chest's owner): the conditions are the spawner's, as they
                    // were when the chest spawned. A chest saved without them uses this game's own.
                    SpawnerSettings spawner = SpawnerSettings.Read(m_netView.GetZDO());

                    foreach (CreatureData creature in spawnData.creatureData)
                    {
                        bool allowed = spawner != null
                            ? spawner.IsAllowed(creature.unlockCondition, creature.lockCondition)
                            : ProgressionHelper.IsAllowed(creature.unlockCondition, creature.lockCondition);

                        if (!allowed)
                            continue;

                        if (creature.amount > 0)
                            CreatureHelper.SpawnCreatures(creature, m_spawnPoint, new CustomRewardEvent() { RedeemerName = m_redeemerName, RedeemerId = chestRedeemerId, CustomRewardTitle = m_redeemTitle, RedeemId = chestTag?.RedeemId }, m_ignoreWard, force, SpawnerSettings.Read(m_netView.GetZDO()), followPlayerName);
                    }
                }

                if (spawnData.itemData != null)
                    ItemHelper.SpawnItem(spawnData.itemData, m_spawnPoint, force);

                TriggerSpawnItemEffect();
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("TwitchSurpriseChest.SpawnItem failed: " + e);
            }
        }

        // Every game that has the chest loaded when it opens plays this, so it is created local-only
        // (ZNetView.m_forceDisableInit, which makes its ZNetView remove itself in Awake): fx_HildirChest_Unlock has a
        // ZNetView, and a networked copy per game reached every player and was never removed, because its
        // TimedDestruction doesn't start on Awake and EffectList.Create doesn't start it. So the timer is started here.
        // The flag is global: every ZNetView that wakes while it is set stays local, so it is set only for this one
        // Create call, and always cleared again.
        private void TriggerChestOpeningEffect()
        {
            GameObject[] effects;

            ZNetView.m_forceDisableInit = true;
            try
            {
                effects = chestOpeningEffects.Create(transform.position, transform.rotation);
            }
            finally
            {
                ZNetView.m_forceDisableInit = false;
            }

            foreach (GameObject fx in effects)
            {
                foreach (TimedDestruction timer in fx.GetComponentsInChildren<TimedDestruction>())
                    timer.Trigger();
            }
        }

        private void TriggerDespawnEffects()
        {
            despawnEffect.Create(transform.position, transform.rotation);
        }

        private void TriggerSpawnEffects()
        {
            spawnEffects.Create(transform.position, transform.rotation);
        }

        private void TriggerSpawnItemEffect()
        {
            spawnItemEffects.Create(transform.position, transform.rotation);
        }

        private float ChangeAngleByIndex(int index)
        {
            switch (index % 5)
            {
                case 0:
                default:
                    return 0f;
                case 1:
                    return 25f;
                case 2:
                    return -25f;
                case 3:
                    return 50f;
                case 4:
                    return -50f;
            }
        }
    }
}
