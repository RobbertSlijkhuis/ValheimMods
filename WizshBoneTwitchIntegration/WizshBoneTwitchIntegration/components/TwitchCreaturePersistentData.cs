using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>
    /// A creature from a redeem carries its own settings in its ZDO (the CreatureData it spawned with, as YAML), so it
    /// is the same for everyone with the mod, also without the redeem. What changes after spawning has its own key.
    /// A manual claim (no redeem behind it) also lives here, in its own keys (see ClaimData).
    /// </summary>
    internal class TwitchCreaturePersistentData : MonoBehaviour
    {
        private static readonly int s_dataHash         = "WBTI_Creature_Data".GetStableHashCode();
        private static readonly int s_redeemerNameHash = "WBTI_Creature_RedeemerName".GetStableHashCode();
        private static readonly int s_redeemTitleHash  = "WBTI_Creature_RedeemTitle".GetStableHashCode();
        private static readonly int s_ignoreWardHash   = "WBTI_Creature_IgnoreWard".GetStableHashCode();
        private static readonly int s_maxHealthHash    = "WBTI_Creature_MaxHealth".GetStableHashCode();
        private static readonly int s_damageMultiplierHash = "WBTI_Creature_DamageMultiplier".GetStableHashCode();

        // MIGRATION(1.0.3): 1.0.2 creatures and claims (also OldDataParts and MigrationRetryInterval below).
        // Creatures and manual claims saved before they had their own keys. Only read, to migrate them; ClaimData reads
        // the claims and empties it when it moves one.
        private static readonly int s_creatureDataHash = "CreatureData_WBTI".GetStableHashCode();
        // The parts of the old text when the title has no '|' in it.
        private const int OldDataParts = 6;

        private const float MigrationRetryInterval = 2f;

        private const string SetFollowRpc = "WBTI_Creature_SetFollow";

        private ZNetView m_netView;

        // This creature's own copy of the settings it spawned with. Null for a manual claim, and for an old creature
        // whose redeem this client doesn't have.
        private CreatureData m_creatureData;

        // MIGRATION(1.0.3): 1.0.2 creatures.
        // Saved before creatures carried their own settings, and not migrated yet (see MigrateOldCreature).
        private bool m_isOldCreature;

        // Set up from what the ZDO holds, not spawned by this client just now (see RestoreMaxHealth).
        private bool m_loadedFromZdo;

        // Start has run, and with it the first recolor (see ApplyColors).
        private bool m_started;

        // A live claim set up before Start: Start plays the claim effect with the colors (see ApplyColors).
        private bool m_claimEffectPending;

        private string m_redeemerName;

        // The viewer colors saved on the creature: in its spawner settings, or in its claim. Null for a creature saved
        // without them (see RedeemerColors).
        private ViewerColors m_viewerColors;

        // The colors it is recolored with: the saved ones, or for a creature saved without them this game's own.
        public ViewerColors RedeemerColors => m_viewerColors ?? ViewerColors.Lookup(m_redeemerName);

        // Manual claims only. The shown name (with the "[n]" suffix) is computed and written solely by the managing
        // streamer's client (see TwitchCreatureClaim.SetDisplayIndex): the suffix depends on which of the viewer's
        // claims are loaded, so other clients read it. The channel is the Twitch ID of that streamer, the only one
        // whose client runs the expiry and numbers it; empty for a "claim:" rename until a streamer's client adopts it.
        private ClaimData m_claim = new ClaimData();

        // MIGRATION(1.0.3): 1.0.2 claims.
        // Still in the old text, to be moved to the claim's own keys by the owner (see ConvertOldClaim).
        private bool m_isOldClaim;

        public string ClaimChannel => m_claim.channelId;

        // Empty for a manual claim, and for a component that was just added and has no data yet.
        private string m_redeemTitle = "";

        public bool m_ignoreWard;
        public bool m_allowDamageStructures = true;

        // The "same faction" setting of the streamer when the creature spawned.
        private bool m_sameFaction;

        // Only on the game that spawns the creature: the player it starts out following (see ClaimFollowTargetWhenPlayerReady),
        // null for the local player. A surprise chest's loot follows whoever opened the chest.
        private string m_followPlayerName;

        // The general settings this creature spawned with. One that has none saved uses this client's own.
        public SpawnerSettings Spawner => SpawnerSettings.Read(m_netView != null ? m_netView.GetZDO() : null) ?? SpawnerSettings.Local(m_redeemerName);

        // Fixed at spawn, like the max health. Only calculated here for a creature that has none saved.
        public float DamageMultiplier
        {
            get
            {
                ZDO zdo = m_netView != null ? m_netView.GetZDO() : null;

                if (zdo != null && zdo.GetFloat(s_damageMultiplierHash, out float saved))
                    return saved;

                return CalculateMultiplier(Spawner.GetDamageScale(m_creatureData?.damageScale ?? 0f));
            }
        }

        // The prefab's own root scale (e.g. TrollFrost is 4), and the creature's natural size in this world: that times
        // what the game applies for the world settings (CreatureHelper.GetWorldScaleFactor). Read in Awake for every
        // instance (including claimed wild creatures that never run ApplyVariables). Attack scaling is relative to the
        // native scale, so the world settings don't change attacks, like they don't for vanilla creatures; the death
        // effects follow the visual scale, so a ragdoll matches the body.
        private Vector3 m_prefabScale = Vector3.one; // replaced in Awake
        private Vector3 m_nativeScale = Vector3.one; // replaced in Awake
        public float NativeScale => m_nativeScale.x;

        // How much bigger than its prefab the creature is right now: the world settings and its size together.
        public float VisualScale => m_prefabScale.x > 0f ? transform.localScale.x / m_prefabScale.x : 1f;

        // Permanent feature (see CreatureData.fullyPassive). Read by
        // harmony/SpecialRedeemPatchesWBTI.cs's IsEnemy prefix.
        public bool IsFullyPassive;

        // See CreatureData.muteIdleSound. Besides cancelling BaseAI's DoIdleSound and clearing its
        // alert effects, this lets harmony/AnimationSoundPatchesWBTI.cs skip idle and alert sounds
        // spawned from animation events.
        public bool IsIdleSoundMuted;

        // Permanent feature (see CreatureData.alwaysFollowOwner). Read by
        // harmony/SpecialRedeemPatchesWBTI.cs's Follow prefix, to make this creature keep closing
        // the gap instead of stopping ~3m out like a normal followed creature.
        public bool WantsToCloseDistance;

        // Read only: shared by everything that uses this creature's settings. Clone it before changing anything.
        public CreatureData Settings => m_creatureData;
        public string RedeemerName => m_redeemerName;
        public string RedeemTitle => m_redeemTitle;

        // The id of the redeem that spawned this creature, kept on the base data (shared with the other persistent components).
        public string RedeemId => gameObject.GetComponent<TwitchBasePersistentData>()?.RedeemId;

        // A claim made by hand (no redeem behind it) has no creature settings, title or id. Needs a valid m_netView.
        private bool IsManualClaim => m_netView.GetZDO().GetString(s_dataHash, "") == "" && m_redeemTitle == "" && string.IsNullOrEmpty(RedeemId);

        // Not a creature that was only claimed or renamed by hand.
        public bool IsFromRedeem => m_netView != null && m_netView.IsValid() && !IsManualClaim;

        public string ColorOverride => m_creatureData?.color;
        public string EmissionColorOverride => m_creatureData?.emissionColor;
        public bool ForceColorOverride => m_creatureData?.forceColor ?? false;

        public void Awake()
        {
            try
            {
                m_netView = gameObject.GetComponent<ZNetView>();
                ReadNativeScale();

                if (m_netView == null || !m_netView.IsValid())
                    return;

                // This component can be removed and added again (a released claim), and registering twice throws.
                m_netView.Unregister(SetFollowRpc);
                m_netView.Register<string, bool>(SetFollowRpc, RPC_SetFollow);

                ZDO zdo = m_netView.GetZDO();

                if (zdo.GetString(s_dataHash, "") != "")
                {
                    LoadCreatureData(zdo);
                    return;
                }

                ClaimData claim = ClaimData.Read(zdo);

                if (claim.IsClaimed)
                {
                    LoadClaim(claim);
                    m_isOldClaim = ClaimData.IsInOldText(zdo); // MIGRATION(1.0.3): 1.0.2 claims.
                    return;
                }

                // MIGRATION(1.0.3): 1.0.2 creatures, from here to the end of the try block. Once removed, Awake ends
                // here: the component was just added, and SetData, SetInherited or SetClaim follows.
                string oldData = zdo.GetString(s_creatureDataHash, "");

                // Just added to a creature that is being spawned or claimed; SetData, SetInherited or SetClaim follows.
                if (oldData == "")
                    return;

                if (!TryReadOldData(oldData, out string savedPrefabName, out string actualPrefabName))
                    return;

                TwitchCreatureClaim creatureClaim = gameObject.AddComponent<TwitchCreatureClaim>();

                m_isOldCreature = true;

                CreatureData oldCreatureData = FindOldCreatureData(savedPrefabName, actualPrefabName);

                if (oldCreatureData == null)
                    return;

                m_creatureData = oldCreatureData.DeepClone<CreatureData>();

                // MIGRATION(1.0.3): 1.0.2 creatures, "commandable" as it worked when it spawned. Every game applies
                // it to its own copy, and the owner saves it with the creature (MigrateOldCreature).
                CreatureHelper.ApplyOldCommandable(m_creatureData, Utils.GetPrefabName(gameObject), CreatureHelper.IsCommandablePrefab);
                m_sameFaction = ProfileSettingsHelper.Current.creaturesSameFaction;

                creatureClaim.ReInit(m_redeemerName, isSpawn: true, m_creatureData, colors: RedeemerColors);
                ApplyCreatureData();
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError($"Error in TwitchCreaturePersistentData: {e}");
                Jotunn.Logger.LogError($"{m_redeemerName}, {m_redeemTitle}");
            }
        }

        // Sets this client's copy up from the creature's own settings in the ZDO; no redeem needed.
        private void LoadCreatureData(ZDO zdo)
        {
            m_loadedFromZdo = true;
            m_redeemerName = zdo.GetString(s_redeemerNameHash, "");
            m_redeemTitle = zdo.GetString(s_redeemTitleHash, "");
            m_ignoreWard = zdo.GetBool(s_ignoreWardHash, false);
            m_sameFaction = SpawnerSettings.ReadSameFaction(zdo);
            m_viewerColors = SpawnerSettings.Read(zdo)?.viewerColors;

            m_creatureData = DataYamlHelper.FromYaml<CreatureData>(zdo.GetString(s_dataHash, ""));

            // ReInit before applying: it captures the species name, which ApplyHumanoid can replace.
            TwitchCreatureClaim creatureClaim = gameObject.GetComponent<TwitchCreatureClaim>() ?? gameObject.AddComponent<TwitchCreatureClaim>();
            creatureClaim.ReInit(m_redeemerName, isSpawn: true, m_creatureData, colors: RedeemerColors);

            if (m_creatureData != null)
                ApplyCreatureData();
        }

        // Written once, by the owner: the spawner, or whoever migrates an old creature.
        private void WriteCreatureData(SpawnerSettings spawner)
        {
            if (!m_netView.IsOwner())
                return;

            ZDO zdo = m_netView.GetZDO();

            zdo.Set(s_redeemerNameHash, m_redeemerName ?? "");
            zdo.Set(s_redeemTitleHash, m_redeemTitle ?? "");
            zdo.Set(s_ignoreWardHash, m_ignoreWard);
            spawner.Write(zdo);
            zdo.Set(s_damageMultiplierHash, CalculateMultiplier(spawner.GetDamageScale(m_creatureData.damageScale)));
            zdo.Set(s_dataHash, DataYamlHelper.ToYaml(m_creatureData));
        }

        // Sets this client's copy of a manual claim up. ReInit applies the shown name itself (numbered on the managing
        // streamer's client, read from the claim everywhere else); don't set Character.m_name here, it would undo a
        // just-applied "[n]" suffix. Can be on an AnimalAI creature (e.g. Deer) with no Humanoid component.
        private void LoadClaim(ClaimData claim)
        {
            m_claim = claim;
            m_redeemerName = claim.userName;
            m_viewerColors = claim.colors;

            TwitchCreatureClaim creatureClaim = gameObject.GetComponent<TwitchCreatureClaim>() ?? gameObject.AddComponent<TwitchCreatureClaim>();
            creatureClaim.ReInit(claim.userName, isSpawn: false, displayName: claim.displayName, permanent: claim.permanent, colors: RedeemerColors);
        }

        // MIGRATION(1.0.3): 1.0.2 creatures.
        // The text of a creature saved by the released 1.0.0 to 1.0.2: "viewer|title|prefab|ignoreWard|following|summonedPrefab".
        // A title with a '|' in it was cut into several parts, so the title is everything between the viewer and the last
        // four parts. Claims in this text are read by ClaimData. False for a text in any other format.
        private bool TryReadOldData(string text, out string savedPrefabName, out string actualPrefabName)
        {
            string[] data = text.Split('|');
            int last = data.Length - 1;

            savedPrefabName = "";
            actualPrefabName = "";

            if (data.Length < OldDataParts || !bool.TryParse(data[last - 2], out bool ignoreWard))
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not read the old data of creature '{gameObject.name}', skipping its settings.");
                return false;
            }

            m_redeemerName   = data[0];
            m_redeemTitle    = string.Join("|", data, 1, data.Length - OldDataParts + 1);
            savedPrefabName  = data[last - 3];
            m_ignoreWard     = ignoreWard;
            // data[last - 1] said whether it was following, which the game's own "follow" field does now.
            actualPrefabName = data[last];
            return true;
        }

        // MIGRATION(1.0.3): 1.0.2 creatures.
        // The settings an old creature has in this client's redeems, null when it doesn't have them.
        private CreatureData FindOldCreatureData(string savedPrefabName, string actualPrefabName)
        {
            // A redeem shower has no settings for its creatures, they all spawn with the defaults.
            if (savedPrefabName == "")
                return new CreatureData();

            TwitchBasePersistentData baseData = gameObject.GetComponent<TwitchBasePersistentData>();
            RedeemData redeem = RedeemHelper.FindRedeem(baseData?.RedeemId, m_redeemTitle);

            if (redeem == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not find redeem '{m_redeemTitle}' of an old creature, skipping its settings.");
                return null;
            }

            // A creature saved before ids were stored gets its id written now (by its owner).
            baseData?.SetRedeemId(redeem.id);

            CreatureData found = RedeemHelper.FindRedeemCreatureData(redeem, savedPrefabName);

            if (found == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not find creature '{savedPrefabName}' in redeem '{m_redeemTitle}', skipping its settings.");
                return null;
            }

            // Summoned by another creature: savedPrefabName is the summoner's, actualPrefabName this creature's own.
            return actualPrefabName != "" ? CreatureHelper.CloneForChild(found, actualPrefabName) : found;
        }

        // MIGRATION(1.0.3): 1.0.2 creatures.
        // Repeats until the ZDO holds the settings of this old creature: written here once this client owns it and has
        // the redeem, or by another owner meanwhile. A client without the redeem sets its copy up as soon as they are there.
        private void MigrateOldCreature()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

                if (zdo.GetString(s_dataHash, "") != "")
                {
                    CancelInvoke(nameof(MigrateOldCreature));

                    if (m_creatureData == null)
                    {
                        LoadCreatureData(zdo);
                        ApplyColors(removeOld: true);
                    }
                    else
                    {
                        // The owner saved its colors; this game showed its own until now.
                        ViewerColors previousColors = RedeemerColors;
                        m_viewerColors = SpawnerSettings.Read(zdo)?.viewerColors;

                        if (!RedeemerColors.SameAs(previousColors))
                        {
                            gameObject.GetComponent<TwitchCreatureClaim>()?.SetColors(RedeemerColors);
                            ApplyColors(removeOld: true);
                        }
                    }

                    return;
                }

                if (m_creatureData == null || !m_netView.IsOwner())
                    return;

                CancelInvoke(nameof(MigrateOldCreature));

                // The general settings and colors it spawned with were never saved, so it gets those of whoever migrates it.
                SpawnerSettings spawner = SpawnerSettings.Local(m_redeemerName);
                m_viewerColors = spawner.viewerColors;
                WriteCreatureData(spawner);
                ApplySpawnStats();

                // Older creatures can miss this marker, and a "claim:" rename on one would be saved as a manual claim.
                gameObject.GetComponent<TwitchBasePersistentData>()?.MarkRedeemSpawn();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchCreaturePersistentData.MigrateOldCreature failed: " + e);
            }
        }

        // MIGRATION(1.0.3): 1.0.2 claims.
        // Repeats until the claim is in its own keys: moved here once this client owns the creature, or by another owner
        // (or a release) meanwhile. Reading gives the same claim before and after, except for the colors: the mover's are
        // saved, and a game that showed other colors recolors (OnZdoChanged, without the claim effect).
        private void ConvertOldClaim()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

                if (ClaimData.IsInOldText(zdo))
                {
                    if (!m_netView.IsOwner())
                        return;

                    // An old claim has no colors saved, so it gets those of whoever moves it.
                    ClaimData claim = ClaimData.Read(zdo);
                    claim.colors ??= ViewerColors.Lookup(claim.userName);
                    claim.Write(zdo);
                }

                CancelInvoke(nameof(ConvertOldClaim));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchCreaturePersistentData.ConvertOldClaim failed: " + e);
            }
        }

        // Runs once per instance: ApplyVariables multiplies the creature's speeds.
        private void ApplyCreatureData()
        {
            ApplyVariables(m_creatureData);
            ApplyHumanoid(m_redeemerName, m_creatureData);
            ApplyMonsterAI(m_creatureData);
            ApplyAllowDrops(m_creatureData);
            ApplyTameable(m_creatureData);
            CreatureGearHelper.Apply(gameObject.GetComponent<Humanoid>(), m_creatureData);
        }

        // Called once by CreatureHelper.ApplyInheritedScaling, on the owning client, right after a creature summoned by
        // another creature's own SpawnAbility is instantiated (a Warlock/Oozer/Gjall's reinforcements). Everything comes
        // from the summoner; childCreatureData is its settings under this child's own prefab.
        public void SetInherited(string redeemerName, string redeemTitle, string redeemId, bool ignoreWard, SpawnerSettings spawner, CreatureData childCreatureData)
        {
            m_creatureData = childCreatureData.DeepClone<CreatureData>();
            m_redeemerName = redeemerName;
            m_redeemTitle  = redeemTitle;
            m_ignoreWard   = ignoreWard;
            m_sameFaction  = spawner.sameFaction;

            // A summoner saved without colors: this game's, looked up now and saved on the child.
            spawner.viewerColors ??= ViewerColors.Lookup(redeemerName);
            m_viewerColors = spawner.viewerColors;

            WriteCreatureData(spawner);

            TwitchBasePersistentData baseData = gameObject.GetComponent<TwitchBasePersistentData>();
            baseData?.SetFlag(PersistentComponentFlags.Creature, true);
            baseData?.SetRedeemId(redeemId);

            TwitchCreatureClaim creatureClaim = gameObject.GetComponent<TwitchCreatureClaim>() ?? gameObject.AddComponent<TwitchCreatureClaim>();
            creatureClaim.ReInit(m_redeemerName, isSpawn: true, m_creatureData, colors: RedeemerColors);

            ApplyCreatureData();
            ApplySpawnStats();
        }

        public void Start()
        {
            try
            {
                DisableUnsummon();
                m_started = true;
                ApplyColors(removeOld: false, playEffect: m_claimEffectPending);
                m_claimEffectPending = false;
                RestoreMaxHealth();

                // MIGRATION(1.0.3): 1.0.2 creatures and claims.
                if (m_isOldCreature)
                    InvokeRepeating(nameof(MigrateOldCreature), 0f, MigrationRetryInterval);

                if (m_isOldClaim)
                    InvokeRepeating(nameof(ConvertOldClaim), 0f, MigrationRetryInterval);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchCreaturePersistentData.Start failed: " + e);
            }
        }

        // The game removes some summons when the player they follow is offline or too far away. Never a creature from a
        // redeem. For the third rule, the staff limit, see UnsummonMaxInstances_Transpiler.
        private void DisableUnsummon()
        {
            Tameable tameable = gameObject.GetComponent<Tameable>();

            if (tameable == null || !IsFromRedeem)
                return;

            tameable.m_unsummonDistance = 0f;
            tameable.m_unsummonOnOwnerLogoutSeconds = 0f;
        }

        // Applies this creature's colors from its current state. Start applies them first; before that nothing happens,
        // so a change made before Start (a first claim, TwitchCreatureClaim.Init) is applied once, by Start. removeOld:
        // take off colors applied earlier when there are none now (a claim that changed hands). playEffect: a live claim,
        // so the claim effect plays when the colors are applied (by Start, when called before it).
        public void ApplyColors(bool removeOld, bool playEffect = false)
        {
            if (!m_started)
            {
                m_claimEffectPending |= playEffect;
                return;
            }

            if (m_redeemerName == null)
                return;

            if (RecolorHelper.ApplyColors(RedeemerColors, gameObject, ColorOverride, ForceColorOverride, EmissionColorOverride, removeOld) && playEffect)
                TwitchCreatureClaim.PlayClaimEffect(gameObject);
        }

        // Character.Awake resets the max health of a creature that is at full health to prefab health * level when its
        // owner loads it, which drops a custom max health and the scaling. It has run by now, so put the saved one back.
        private void RestoreMaxHealth()
        {
            if (!m_loadedFromZdo || m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                return;

            Character character = gameObject.GetComponent<Character>();
            float savedMaxHealth = m_netView.GetZDO().GetFloat(s_maxHealthHash, 0f);

            if (character == null || savedMaxHealth <= 0f || Mathf.Approximately(character.GetMaxHealth(), savedMaxHealth))
                return;

            // Full against the reset max health, or still holding the full health from before the reset.
            float health = character.GetHealth();
            bool wasFull = health >= character.GetMaxHealth() || Mathf.Approximately(health, savedMaxHealth);

            SetMaxHealth(character, savedMaxHealth, wasFull ? savedMaxHealth : Mathf.Min(health, savedMaxHealth));
        }

        private float CalculateMaxHealth(Character character)
        {
            float maxHealth = m_creatureData.maxHealth > 0 ? m_creatureData.maxHealth : character.GetMaxHealthBase() * character.GetLevel();

            return maxHealth * CalculateMultiplier(Spawner.GetHealthScale(m_creatureData.healthScale));
        }

        // The health or damage multiplier for the bosses defeated right now. A scale of 0 means not scaled.
        private float CalculateMultiplier(float scale)
        {
            if (scale == 0)
                return 1f;

            ValheimCreature valheimCreature = CreatureHelper.GetValheimCreature(gameObject.name);

            if (valheimCreature == null)
            {
                Jotunn.Logger.LogWarning($"No ValheimCreature entry found for {gameObject.name}, skipping scaling.");
                return 1f;
            }

            return CreatureHelper.CalculateScale(ProgressionHelper.GetPlayerTier(), valheimCreature.tier, scale);
        }

        // Only as the owner. Our own key keeps the max health too, so a reset by Character.Awake can be recognised.
        private void SetMaxHealth(Character character, float maxHealth, float health)
        {
            ZDO zdo = m_netView.GetZDO();

            character.SetMaxHealth(maxHealth);
            character.SetHealth(health);

            // SetHealth skips a value equal to the last one this client set, which another owner can have changed since.
            zdo.Set(ZDOVars.s_health, health);
            zdo.Set(s_maxHealthHash, maxHealth);
        }

        // A creature from a redeem. Without spawner, the creature gets this client's general settings. followPlayerName: the
        // player a commandable or "always follow owner" creature starts out following, null for the local player.
        public void SetData(string name, CreatureData creatureData, string redeemTitle = "", bool ignoreWard = false, string redeemId = "", SpawnerSettings spawner = null, string followPlayerName = null)
        {
            spawner ??= SpawnerSettings.Local(name);

            // A chest saved without colors: this game's, looked up now and saved on the creature.
            spawner.viewerColors ??= ViewerColors.Lookup(name);

            m_creatureData     = creatureData.DeepClone<CreatureData>();
            m_redeemerName     = name;
            m_redeemTitle      = redeemTitle;
            m_ignoreWard       = ignoreWard;
            m_sameFaction      = spawner.sameFaction;
            m_viewerColors     = spawner.viewerColors;
            m_followPlayerName = followPlayerName;

            WriteCreatureData(spawner);

            TwitchBasePersistentData baseData = gameObject.GetComponent<TwitchBasePersistentData>();
            baseData?.SetFlag(PersistentComponentFlags.Creature, true);
            baseData?.SetRedeemId(redeemId);

            ApplyCreatureData();
            ApplySpawnStats();

            // A commandable creature starts out following.
            FollowOnSpawn();
        }

        // A manual claim, made by TwitchCreatureClaim.Init(string). channelId is the managing streamer's Twitch ID, empty
        // for a "claim:" rename. This game's copy is set up at once; the ZDO is written by the creature's owner
        // (ClaimRequestHelper), and the Creature flag with it. tamedName: the Tameable name to save with it, null to leave it.
        public void SetClaim(string userName, string channelId, bool permanent, string tamedName)
        {
            // Looked up once, here; the claim carries them to every game.
            ViewerColors colors = ViewerColors.Lookup(userName);

            m_creatureData = null;
            m_redeemerName = userName;
            m_redeemTitle  = "";
            m_viewerColors = colors;
            m_claim = new ClaimData { userName = userName, channelId = channelId, permanent = permanent, colors = colors };

            if (m_netView == null || !m_netView.IsValid())
                return;

            ClaimRequestHelper.RequestClaim(m_netView.GetZDO(), userName, channelId, permanent, tamedName, colors);
        }

        // Called by TwitchCreatureClaim.OnDestroy() when a manual claim is released - without this, the
        // claim keys (and the Creature flag that makes TwitchBasePersistentData re-add this component at all)
        // would still be set, so the next reload would bring the claim right back. The owner clears it, and puts
        // tamedName back as the saved name (null leaves it), only while the creature is still userName's.
        public void ClearClaimData(string userName, string tamedName)
        {
            m_claim = new ClaimData();

            if (m_netView == null || !m_netView.IsValid())
                return;

            ClaimRequestHelper.RequestRelease(m_netView.GetZDO(), userName, tamedName);
        }

        // Whether the creature is this viewer's as far as this game knows: its own claim (set at once, also while the
        // request is on its way) or another game's, read from the ZDO (OnZdoChanged, up to a second late). Only
        // decides what this game shows and asks for: the owner checks every request against its own ZDO, and the
        // server hands requests to it in order, so a request based on an outdated view is turned down.
        public bool HoldsClaim(string userName)
        {
            return m_claim.userName == userName;
        }

        // The numbered shown name of a manual claim, so other clients can show it (see m_claim), and the streamer who
        // numbers it: stamping an unstamped claim (a "claim:" rename) is the adoption. The owner only writes it while the
        // ZDO holds this viewer's claim, unstamped or with this channel, so it never writes back an older claimant,
        // channel or permanence. If two streamers adopt at the same moment the first to reach the server wins; the other
        // client sees the winner's channel through OnZdoChanged and from then on only mirrors the claim. Always sent:
        // this game's claim may still be on its way, so the ZDO can't tell whether it is needed; an unchanged name
        // changes nothing in the ZDO.
        public void SetClaimDisplay(string userName, string channelId, string displayName)
        {
            if (m_netView == null || !m_netView.IsValid())
                return;

            if (m_claim.userName == userName)
            {
                m_claim.channelId = channelId;
                m_claim.displayName = displayName;
            }

            // Written to the Tameable too: Tameable.GetHoverName() prefers its saved name over Character.m_name.
            Tameable tameable = gameObject.GetComponent<Tameable>();
            string tamedName = tameable != null ? displayName : null;

            ClaimRequestHelper.RequestDisplay(m_netView.GetZDO(), userName, channelId, displayName, tamedName);
        }

        // Called by TwitchBasePersistentData's claim watcher when the claim changed while this
        // component was already running - i.e. a manual claim was made, renamed or released by another
        // client after this one loaded the creature. Only manual claims are live-updated; a redeem spawn's
        // data doesn't change after it spawned. The watcher can't tell who wrote the change, so this
        // client's own writes land here too and are no-ops because the state already matches.
        public void OnZdoChanged()
        {
            if (m_netView == null || !m_netView.IsValid() || !IsManualClaim)
                return;

            ClaimData claimData = ClaimData.Read(m_netView.GetZDO());
            TwitchCreatureClaim claim = gameObject.GetComponent<TwitchCreatureClaim>();

            if (!claimData.IsClaimed)
            {
                claim?.ApplyRemoteRelease();
                Destroy(this);
                return;
            }

            ViewerColors previousColors = RedeemerColors;

            m_claim = claimData;
            m_redeemerName = claimData.userName;
            m_viewerColors = claimData.colors;

            // Same claimant: the display name, the managing channel (e.g. another streamer won an adoption race, which
            // makes this client a read-only mirror), the permanence (a "claim:" rename to the same name) or the colors (a
            // claim again from a game with other colors for this viewer, or an old claim that got its colors saved)
            // changed. No claim effect: the claimant didn't change.
            if (claim != null && claim.ClaimedUserName == claimData.userName)
            {
                claim.ApplyStoredDisplayName(claimData.displayName);
                claim.ApplyPermanent(claimData.permanent);

                if (!RedeemerColors.SameAs(previousColors))
                {
                    claim.SetColors(RedeemerColors);
                    ApplyColors(removeOld: true);
                }

                return;
            }

            // A new claimant, or a claim that isn't set up here yet. ReInit replaces any previous assignment.
            if (claim == null)
                claim = gameObject.AddComponent<TwitchCreatureClaim>();

            claim.ReInit(claimData.userName, isSpawn: false, displayName: claimData.displayName, permanent: claimData.permanent, colors: RedeemerColors);
            // Another game made this claim. Every game plays the claim effect itself, with the colors.
            ApplyColors(removeOld: true, playEffect: true);
        }

        /// <summary>Asks the owner of this creature to let it follow the local player, or to let it stay. Friendly creatures only, and following only when commandable.</summary>
        public void RequestFollow(bool follow)
        {
            Character character = gameObject.GetComponent<Character>();
            Tameable tameable = gameObject.GetComponent<Tameable>();

            if (m_netView == null || !m_netView.IsValid() || character == null || !character.IsTamed())
                return;

            // Staying is always allowed: one that isn't commandable (anymore) can still be following from before.
            if (tameable == null || (follow && !tameable.m_commandable))
                return;

            m_netView.InvokeRPC(SetFollowRpc, Player.m_localPlayer.GetPlayerName(), follow);
        }

        // Saves the same as a toggle by hand (Tameable.RPC_Command), so the game restores it after a reload. It says what
        // to do instead of toggling, and only counts for a creature that follows nobody or this player.
        private void RPC_SetFollow(long sender, string playerName, bool follow)
        {
            try
            {
                // Without an owner the message goes to everyone, hence the owner check.
                if (this == null || m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                    return;

                MonsterAI monsterAI = gameObject.GetComponent<MonsterAI>();

                // The game restores following through Tameable.
                if (monsterAI == null || gameObject.GetComponent<Tameable>() == null)
                    return;

                string followedName = GetFollowedPlayerName(monsterAI);

                if (follow)
                {
                    if (followedName != "" && followedName != playerName)
                        return;

                    Player player = Player.GetAllPlayers().FirstOrDefault(p => p.GetPlayerName() == playerName);

                    monsterAI.ResetPatrolPoint();
                    m_netView.GetZDO().Set(ZDOVars.s_follow, playerName);

                    // Null when this client doesn't have that player loaded. The game then sets it once it does.
                    monsterAI.SetFollowTarget(player != null ? player.gameObject : null);
                    return;
                }

                // Always follow owner can't be told to stay this way.
                if (followedName != playerName || WantsToCloseDistance)
                    return;

                m_netView.GetZDO().Set(ZDOVars.s_follow, "");
                monsterAI.SetFollowTarget(null);
                monsterAI.SetPatrolPoint();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchCreaturePersistentData.RPC_SetFollow failed: " + e);
            }
        }

        // Who it is following right now, otherwise the saved name (that player can be offline). Empty for nobody.
        private string GetFollowedPlayerName(MonsterAI monsterAI)
        {
            GameObject target = monsterAI.GetFollowTarget();
            Player player = target != null ? target.GetComponent<Player>() : null;

            return player != null ? player.GetPlayerName() : m_netView.GetZDO().GetString(ZDOVars.s_follow, "");
        }

        private void ApplyVariables(CreatureData creatureData)
        {
            m_allowDamageStructures = creatureData.allowDamageStructures;
            transform.localScale    = m_nativeScale * creatureData.size;

            if (creatureData.speedMultiplier != 1f)
            {
                Character character = gameObject.GetComponent<Character>();

                if (character != null)
                {
                    character.m_speed        *= creatureData.speedMultiplier;
                    character.m_walkSpeed    *= creatureData.speedMultiplier;
                    character.m_runSpeed     *= creatureData.speedMultiplier;
                    character.m_flySlowSpeed *= creatureData.speedMultiplier;
                    character.m_flyFastSpeed *= creatureData.speedMultiplier;
                    character.m_swimSpeed    *= creatureData.speedMultiplier;
                }
            }
        }

        // Sets m_prefabScale and m_nativeScale. CreatureData.size is a multiplier on the native scale
        // (size 1 = the size a wild one has in this world), and attack ranges and spawn offsets are
        // authored against the prefab scale, so attack scaling is current / native - which works out
        // to just size (see AttackScaleHelper.GetAttackScale). Read from the prefab rather than the
        // instance so it doesn't depend on whether something already changed the instance's scale;
        // when the prefab can't be found the instance's own scale stands in for both, so the factors
        // are 1 rather than the raw root scale.
        private void ReadNativeScale()
        {
            if (m_netView != null && m_netView.IsValid() && ZNetScene.instance != null)
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(m_netView.GetZDO().GetPrefab());

                if (prefab != null && prefab.transform.localScale.x > 0f)
                {
                    m_prefabScale = prefab.transform.localScale;
                    m_nativeScale = m_prefabScale * CreatureHelper.GetWorldScaleFactor(gameObject.GetComponent<Character>());
                    return;
                }
            }

            m_prefabScale = transform.localScale;
            m_nativeScale = transform.localScale;
        }

        // Runs on every load. The level is only set at spawn (ApplySpawnStats); for the health see RestoreMaxHealth.
        private void ApplyHumanoid(string redeemerName, CreatureData creatureData)
        {
            Humanoid humanoid = gameObject.GetComponent<Humanoid>();

            if (humanoid == null)
            {
                Jotunn.Logger.LogWarning("Humanoid component is null on " + gameObject.name);
                return;
            }

            humanoid.m_boss               = creatureData.isBoss;
            humanoid.m_bossEvent          = creatureData.bossEvent;
            humanoid.m_defeatSetGlobalKey = "";

            if (m_sameFaction)
                humanoid.m_faction = Character.Faction.Boss;

            if (creatureData.friendly)
            {
                humanoid.m_faction = Character.Faction.Players;
                humanoid.m_group   = WizshBoneTwitchIntegration.HumanoidGroupSpawnFriendly;
            }

            if (creatureData.group != null)
                humanoid.m_group = creatureData.group;

            if (creatureData.rename)
                humanoid.m_name = creatureData.name ?? redeemerName;
        }

        // Level and full health: once, by the owner, when the creature spawns (or when an old one is migrated).
        private void ApplySpawnStats()
        {
            Humanoid humanoid = gameObject.GetComponent<Humanoid>();

            if (humanoid == null || !m_netView.IsOwner())
                return;

            // Not set again on an old creature that already has it: that could undo its recolor (LevelEffects).
            if (humanoid.GetLevel() != m_creatureData.level)
                humanoid.SetLevel(m_creatureData.level);

            float maxHealth = CalculateMaxHealth(humanoid);
            SetMaxHealth(humanoid, maxHealth, maxHealth);
        }

        private void ApplyMonsterAI(CreatureData creatureData)
        {
            MonsterAI monsterAI = gameObject.GetComponent<MonsterAI>();

            if (monsterAI == null)
            {
                Jotunn.Logger.LogWarning("MonsterAI component is null on " + gameObject.name);
                return;
            }

            monsterAI.m_mistVision = creatureData.mistVision;

            // See the field comment on CreatureData.fullyPassive.
            IsFullyPassive = creatureData.fullyPassive;
            IsIdleSoundMuted = creatureData.muteIdleSound;

            if (creatureData.muteIdleSound)
            {
                // BaseAI.Awake() already scheduled DoIdleSound, so cancel it; a zero chance also keeps
                // it silent if anything re-arms the invoke later.
                monsterAI.m_idleSoundChance = 0f;
                monsterAI.CancelInvoke("DoIdleSound");

                // Alert sounds are BaseAI.m_alertedEffects, created in SetAlerted. Swapping in an
                // empty list only affects this instance, not the shared prefab's list.
                monsterAI.m_alertedEffects = new EffectList();
            }
            else if (creatureData.idleSoundInterval > 0)
            {
                monsterAI.m_idleSoundChance = 1f;
                monsterAI.m_idleSoundInterval = creatureData.idleSoundInterval;

                // BaseAI.Awake() already scheduled DoIdleSound via InvokeRepeating using its prefab
                // default interval before we get here - just changing m_idleSoundInterval wouldn't
                // affect that already-running timer, so re-arm it to actually apply the override.
                monsterAI.CancelInvoke("DoIdleSound");
                monsterAI.InvokeRepeating("DoIdleSound", creatureData.idleSoundInterval, creatureData.idleSoundInterval);
            }
        }

        private void ApplyAllowDrops(CreatureData creatureData)
        {
            if (creatureData.allowDrops)
                return;

            CharacterDrop characterDrop = gameObject.GetComponent<CharacterDrop>();

            if (characterDrop == null)
            {
                Jotunn.Logger.LogWarning("CharacterDrop component is null on " + gameObject.name);
                return;
            }

            // CharacterDrop.m_drops isn't just loot - some creatures (e.g. the Oozer's on-death
            // split into two Blobs) use it to spawn another creature as a core mechanic, not an item
            // drop. allowDrops is meant to suppress loot farming, not break that - only strip entries
            // whose prefab is an actual item (has ItemDrop), leaving creature-spawn entries intact.
            characterDrop.m_drops.RemoveAll(drop => drop.m_prefab != null && drop.m_prefab.GetComponent<ItemDrop>() != null);
        }

        private void ApplyTameable(CreatureData creatureData)
        {
            if (!creatureData.friendly)
                return;

            Tameable tameable = gameObject.GetComponent<Tameable>();

            if (tameable == null)
                tameable = gameObject.AddComponent<Tameable>();

            tameable.m_monsterAI.MakeTame();

            // Also turns it off for a creature that the base game makes commandable, like the wolf.
            tameable.m_commandable = creatureData.commandable;

            // See the field comment on CreatureData.alwaysFollowOwner. Player.m_localPlayer
            // is only assigned later by an explicit SetLocalPlayer() call, not during Awake() - on a
            // relog/zone-reload this Awake()-driven rehydration can easily run before that happens, so a
            // one-shot null check here silently drops the follow target. Retry briefly instead.
            if (creatureData.alwaysFollowOwner)
                StartCoroutine(ClaimFollowTargetWhenPlayerReady(tameable.m_monsterAI, m_followPlayerName));

            WantsToCloseDistance = creatureData.alwaysFollowOwner;
        }

        // Only for a creature that just spawned. After a reload an empty "follow" field means that a
        // commandable creature was told to stay.
        private void FollowOnSpawn()
        {
            if (m_creatureData.friendly && m_creatureData.commandable)
                StartCoroutine(ClaimFollowTargetWhenPlayerReady(gameObject.GetComponent<MonsterAI>(), m_followPlayerName));
        }

        // The player to follow is stored by name in the ZDO's vanilla "follow" field
        // (ZDOVars.s_follow). Whenever the follow target is null - after that player died and respawned
        // as a new object, or ownership moved to another client - vanilla Tameable.UpdateSavedFollowTarget
        // looks the named player up again, on whichever client owns the creature.
        //
        // So only the owner writes the name, and only while it is still empty (a fresh spawn, or a
        // creature from before this field was used); every other client leaves the target alone instead
        // of pointing it at its own local player.
        //
        // Bounded wait (10s) rather than an indefinite one, in case Player.m_localPlayer genuinely never
        // shows up (e.g. this instance rehydrating in a context with no local player at all).
        //
        // playerName: the player to follow, null or empty for the local player. When that player isn't
        // loaded on this game, only the name is saved and Tameable.UpdateSavedFollowTarget sets the target
        // once they are.
        private IEnumerator ClaimFollowTargetWhenPlayerReady(MonsterAI monsterAI, string playerName)
        {
            float timeout = 10f;

            while (Player.m_localPlayer == null && timeout > 0f)
            {
                yield return null;
                timeout -= Time.deltaTime;
            }

            if (Player.m_localPlayer == null || monsterAI == null || m_netView == null || !m_netView.IsValid() || !m_netView.IsOwner())
                yield break;

            ZDO zdo = m_netView.GetZDO();

            if (!string.IsNullOrEmpty(zdo.GetString(ZDOVars.s_follow)))
                yield break;

            if (string.IsNullOrEmpty(playerName))
                playerName = Player.m_localPlayer.GetPlayerName();

            zdo.Set(ZDOVars.s_follow, playerName);

            Player player = Player.GetAllPlayers().FirstOrDefault(p => p.GetPlayerName() == playerName);

            if (player != null)
                monsterAI.SetFollowTarget(player.gameObject);
        }
    }
}
