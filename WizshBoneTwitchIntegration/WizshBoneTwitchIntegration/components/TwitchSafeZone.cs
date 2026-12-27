using System;
using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Configs;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Components
{
    internal class TwitchSafeZone : MonoBehaviour
    {
        public enum ZoneKind
        {
            Ward,
            Boat,
            Trader,
        }

        private Collider m_collider;

        // Set by AddTo, by whoever adds the zone: they know what it is. Never worked out from the objects around the
        // zone: that took a trader's zone for a ward, so its setting did nothing and it pushed creatures out.
        // [SerializeField], or Unity's Instantiate doesn't copy it from the ward and trader prefabs to the objects in
        // the world (see TwitchWindmillPersistentData).
        [SerializeField] private ZoneKind m_kind;

        // The boat's or ward's own settings (on the parent, which has the ZNetView). Looked up on first use: a ward's
        // child zone can wake before its parent has them.
        private TwitchBuiltSettings m_builtSettings;

        // Every live TwitchSafeZone self-registers here, so the containment checks (IsLocalPlayerInSafeZone,
        // IsPointInSafeZone) can test against the mod's own known safe zones directly
        // instead of running a Physics.OverlapSphere against the whole "character_trigger" layer.
        private static readonly List<TwitchSafeZone> s_activeSafeZones = new List<TwitchSafeZone>();

        // Called from GameAwake_Postfix, as a safety net in case OnDestroy doesn't get to run for
        // every zone before a fresh world load (e.g. a crash).
        public static void ResetActiveSafeZones()
        {
            s_activeSafeZones.Clear();
        }

        // The Help tab's "Unstuck safezones" button: builds the list again from the zones that are really in
        // the world. The list is all that is remembered about safe zones. Never touches the zones themselves.
        public static void RebuildActiveSafeZones()
        {
            s_activeSafeZones.Clear();

            foreach (TwitchSafeZone safeZone in FindObjectsByType<TwitchSafeZone>(FindObjectsSortMode.None))
            {
                // Never set on a placement ghost (see Awake).
                if (safeZone.m_collider != null)
                    s_activeSafeZones.Add(safeZone);
            }
        }

        // Whether the local player stands in a safe zone right now, from their position. Deliberately not
        // remembered or counted from trigger enters and exits: Unity doesn't always send an exit (a destroyed
        // or moved player), and a missed one left the streamer "in a safe zone" everywhere. The redeem checks
        // and the on-screen message (StatusMessages.RegisterSafeZone) all ask this.
        public static bool IsLocalPlayerInSafeZone()
        {
            return Player.m_localPlayer != null && IsBodyInZone(Player.m_localPlayer, false);
        }

        // True if the character is inside a zone that keeps monsters out (hits, see SafeZoneDamageHelper). The same
        // body test as IsLocalPlayerInSafeZone, so at the edge the message and the protection agree.
        public static bool IsInsideMonsterBlockingZone(Character character)
        {
            return IsBodyInZone(character, true);
        }

        // Tests the character's whole collider, so any part of the body inside counts. Not a sphere around their
        // center: that moves up as a player grows (PlayerScaleHelper), out of a boat's low zone while they stand on it.
        // Skips zones that aren't active (see IsActiveZone). monsterBlockingOnly also skips zones that don't keep
        // monsters out (see KeepsMonstersOut).
        private static bool IsBodyInZone(Character character, bool monsterBlockingOnly)
        {
            CapsuleCollider bodyCollider = character.GetCollider();

            if (bodyCollider == null)
                return false;

            foreach (TwitchSafeZone safeZone in s_activeSafeZones)
            {
                if (!safeZone.IsActiveZone())
                    continue;

                if (monsterBlockingOnly && !safeZone.KeepsMonstersOut())
                    continue;

                Collider zoneCollider = safeZone.m_collider;

                if (Physics.ComputePenetration(
                    bodyCollider, bodyCollider.transform.position, bodyCollider.transform.rotation,
                    zoneCollider, zoneCollider.transform.position, zoneCollider.transform.rotation,
                    out _, out _))
                    return true;
            }

            return false;
        }

        public static bool IsPointInSafeZone(Vector3 point)
        {
            return OverlapsSafeZone(point, 0f);
        }

        // The only way to add a safe zone, to a prefab or to an object in the world, so its kind is always given.
        public static void AddTo(GameObject zoneObject, ZoneKind kind)
        {
            zoneObject.AddComponent<TwitchSafeZone>().m_kind = kind;
        }

        // Adds a TwitchSafeZone to a ship's OnboardTrigger, at its vanilla size. Resizing it also changes who
        // the game counts as on board: Ship.OnTriggerEnter/Exit use the same trigger.
        // Only called for ships a player built - see WearNTear_OnPlaced_Postfix in ShipPatchesWBTI and
        // TwitchBasePersistentData.Awake.
        public static void AttachToShip(GameObject shipRoot)
        {
            try
            {
                Transform onboardTriggerTrans = shipRoot.transform.Find("OnboardTrigger");

                if (onboardTriggerTrans == null)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] TwitchSafeZone.AttachToShip: '{shipRoot.name}' has no OnboardTrigger, skipping");
                    return;
                }

                BoxCollider boxCollider = onboardTriggerTrans.gameObject.GetComponent<BoxCollider>();
                boxCollider.includeLayers = LayerMask.GetMask("piece");

                AddTo(onboardTriggerTrans.gameObject, ZoneKind.Boat);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchSafeZone.AttachToShip failed: " + e);
            }
        }

        // General case of IsPointInSafeZone: true if a sphere of the given radius centered at
        // origin overlaps any safe zone's collider (radius 0 = point containment).
        public static bool OverlapsSafeZone(Vector3 origin, float radius)
        {
            return Overlaps(origin, radius, false);
        }

        // False for a zone that is switched off (see IsEnabledBySettings) and for one whose collider is off:
        // ClosestPoint then returns the point itself, which would put every point in the world inside.
        private bool IsActiveZone()
        {
            return m_collider != null && m_collider.enabled && m_collider.gameObject.activeInHierarchy && IsEnabledBySettings();
        }

        // The shared zone test behind the point and sphere queries (a character is tested with its own
        // collider, see IsBodyInZone). Skips zones that aren't active (see IsActiveZone).
        // monsterBlockingOnly also skips zones that don't keep monsters out (see KeepsMonstersOut).
        // ClosestPoint works in world space for the ward capsule, trader capsule and the ship's rotated box alike.
        private static bool Overlaps(Vector3 origin, float radius, bool monsterBlockingOnly)
        {
            foreach (TwitchSafeZone safeZone in s_activeSafeZones)
            {
                if (!safeZone.IsActiveZone())
                    continue;

                if (monsterBlockingOnly && !safeZone.KeepsMonstersOut())
                    continue;

                if (Vector3.Distance(origin, safeZone.m_collider.ClosestPoint(origin)) <= radius)
                    return true;
            }

            return false;
        }

        // True for a Twitch-spawned (not manually claimed), untamed creature that the ward applies
        // to, i.e. one whose redeem didn't set ignoreWard. Shared by the burn/push handling and the
        // projectile blocking (SafeZoneProjectileHelper). All three components are rehydrated from
        // the ZDO on every client, so this gives the same answer for owners and non-owners.
        public static bool IsWardTargetCreature(GameObject creature)
        {
            return IsWardTargetCreature(creature, out _);
        }

        // Same test, also handing back the Humanoid it had to look up anyway (null when the creature
        // has none, or when it isn't a ward target), so callers don't fetch it a second time.
        public static bool IsWardTargetCreature(GameObject creature, out Humanoid humanoid)
        {
            humanoid = null;

            TwitchCreaturePersistentData persistentData = creature.GetComponent<TwitchCreaturePersistentData>();

            if (persistentData == null || persistentData.m_ignoreWard)
                return false;

            TwitchCreatureClaim creatureClaim = creature.GetComponent<TwitchCreatureClaim>();

            if (creatureClaim == null || !creatureClaim.m_isSpawn)
                return false;

            humanoid = creature.GetComponent<Humanoid>();

            if (humanoid != null && humanoid.m_tamed)
            {
                humanoid = null;
                return false;
            }

            return true;
        }

        // True if the point is inside a zone that keeps monsters out. Deliberately only looks at where
        // the projectile is, never where the attack came from: a monster that clips into a zone
        // (pushed in, or spawned there) must not get a free pass for being "already inside".
        public static bool IsInsideMonsterBlockingZone(Vector3 point)
        {
            // ClosestPoint returns the point itself when it is inside; the tolerance absorbs float noise.
            return Overlaps(point, 0.01f, true);
        }

        // Like IsInsideMonsterBlockingZone, but also true within `margin` of such a zone's collider
        // (used to keep idle wander destinations a body's width clear of the edge).
        public static bool IsNearMonsterBlockingZone(Vector3 point, float margin)
        {
            return Overlaps(point, margin, true);
        }

        public static bool HasActiveSafeZones => s_activeSafeZones.Count > 0;

        // Whether this zone pushes spawned monsters out. Only zones that do also stop their projectiles
        // and hits (SafeZoneProjectileHelper, SafeZoneDamageHelper) and their wandering in
        // (SafeZoneAIHelper). Independent of burning. From the ward's own settings, so every game agrees.
        // Only a ward acts on creatures. A boat's zone only stops redeems, on purpose: nobody should be able to
        // shoot creatures from the safety of a boat. Traders have the vanilla "no monsters" area. See
        // SYNC_ISSUES.md decision 3.
        private bool KeepsMonstersOut()
        {
            return m_kind == ZoneKind.Ward && HasBuiltSetting(TwitchBuiltSettings.Flags.PushCreatures);
        }

        private bool BurnsMonsters()
        {
            return m_kind == ZoneKind.Ward && HasBuiltSetting(TwitchBuiltSettings.Flags.BurnCreatures);
        }

        // False while this zone is switched off: a ship's zone saved without a safe zone, a trader's with
        // the streamer's own safezoneTraders off (wards are always on). The zone and its collider stay in
        // place either way, but a zone that is off blocks nothing and nobody counts as inside it. It's also
        // what the debug bounds outline follows.
        private bool IsEnabledBySettings()
        {
            switch (m_kind)
            {
                case ZoneKind.Boat: return HasBuiltSetting(TwitchBuiltSettings.Flags.SafeZone);
                case ZoneKind.Trader: return ProfileSettingsHelper.Current.safezoneTraders;
                default: return true;
            }
        }

        private bool HasBuiltSetting(TwitchBuiltSettings.Flags flag)
        {
            if (m_builtSettings == null && transform.parent != null)
                m_builtSettings = transform.parent.GetComponent<TwitchBuiltSettings>();

            if (m_builtSettings != null)
                return m_builtSettings.Has(flag);

            // Not added (yet): this game's own settings, as before built settings existed.
            ProfileSettingsData settings = ProfileSettingsHelper.Current;

            switch (flag)
            {
                case TwitchBuiltSettings.Flags.SafeZone: return settings.safezoneBoats;
                case TwitchBuiltSettings.Flags.PushCreatures: return settings.wardPushCreatures;
                case TwitchBuiltSettings.Flags.BurnCreatures: return settings.wardBurnCreatures;
                default: return false;
            }
        }

        public void Awake()
        {
            try
            {
                // The hammer's placement ghost is a plain Instantiate of the prefab with
                // ZNetView.m_forceDisableInit set, so this Awake runs on it too. A ghost must never
                // act as a zone (spawn blocking, burn/push, bounds outline): switch it off and don't
                // register it. Not ZNetView.IsValid(): a real piece's ZNetView may Awake after this
                // child, the flag has no such ordering issue.
                if (ZNetView.m_forceDisableInit)
                {
                    Collider ghostCollider = GetComponent<Collider>();

                    if (ghostCollider != null)
                        ghostCollider.enabled = false;

                    enabled = false;
                    return;
                }

                m_collider = GetComponent<Collider>();
                s_activeSafeZones.Add(this);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchSafeZone.Awake failed: " + e);
            }
        }

        // What needs the zone's kind, which a boat's zone only gets right after its Awake (see AddTo). Doesn't run on a
        // placement ghost: Awake switches that one off.
        public void Start()
        {
            try
            {
                if (m_kind == ZoneKind.Trader && m_collider is CapsuleCollider capsule)
                {
                    Vector3 scale = transform.lossyScale;
                    Jotunn.Logger.LogWarning($"[WBTI] Trader safezone '{transform.parent?.name}': lossyScale={scale}, capsule radius={capsule.radius} height={capsule.height} (direction {capsule.direction}) -> world radius~{capsule.radius * Mathf.Max(scale.x, scale.z):F1} height~{capsule.height * scale.y:F1}");
                }

                ColliderBoundsHelper.Register(gameObject, ColliderBoundsHelper.SafeZoneColor, IsEnabledBySettings);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchSafeZone.Start failed: " + e);
            }
        }

        public void OnTriggerStay(Collider collider)
        {
            try
            {
                HandleCreatures(collider);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchSafeZone.OnTriggerStay failed: " + e);
            }
        }

        public void HandleCreatures(Collider collider)
        {
            // No player-name check needed here: IsWardTargetCreature requires the Twitch creature
            // components, which a player never has (and it avoids a Unity .name string allocation
            // per overlapping collider per physics step).
            bool burns = BurnsMonsters();
            bool pushes = KeepsMonstersOut();

            if (!burns && !pushes)
                return;

            if (!IsEnabledBySettings())
                return;

            if (!IsWardTargetCreature(collider.gameObject, out Humanoid humanoid) || humanoid == null)
                return;

            if (burns)
                humanoid.GetComponent<TwitchWardBurn>()?.StartBurning();

            if (pushes)
                SafeZonePushHelper.PushOut(humanoid, m_collider);
        }

        public void OnDestroy()
        {
            try
            {
                s_activeSafeZones.Remove(this);
                ColliderBoundsHelper.Unregister(gameObject);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchSafeZone.OnDestroy failed: " + e);
            }
        }
    }
}
