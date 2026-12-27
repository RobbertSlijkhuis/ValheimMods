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
            Player player = Player.m_localPlayer;

            return player != null && OverlapsSafeZone(player.GetCenterPoint(), player.GetRadius());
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

        // Adds a TwitchSafeZone to a ship's OnboardTrigger, sized to fit the ship's own
        // non-trigger colliders (i.e. its hull/deck) rather than a per-prefab hardcoded box, so
        // any current or future boat prefab gets a correctly sized zone with no magic numbers.
        // Only called for ships actually placed by a player - see WearNTear_OnPlaced_Postfix in
        // ShipPatchesWBTI and the ShipSafeZone flag in TwitchBasePersistentData.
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

                Bounds? hullBounds = null;

                foreach (Collider collider in shipRoot.GetComponentsInChildren<Collider>(true))
                {
                    if (collider.isTrigger)
                        continue;

                    // Each corner is taken in the collider's own local space, then carried through
                    // that collider's transform into world space and back into the OnboardTrigger's
                    // local space - never through a world-space AABB (Collider.bounds), which is
                    // axis-aligned to the *world* and therefore a different, wrong shape/size
                    // depending on whatever heading the ship happens to be facing when this runs.
                    foreach (Vector3 localCorner in GetLocalCorners(collider))
                    {
                        Vector3 pointInOnboardSpace = onboardTriggerTrans.InverseTransformPoint(collider.transform.TransformPoint(localCorner));

                        if (hullBounds == null)
                        {
                            hullBounds = new Bounds(pointInOnboardSpace, Vector3.zero);
                        }
                        else
                        {
                            Bounds encapsulated = hullBounds.Value;
                            encapsulated.Encapsulate(pointInOnboardSpace);
                            hullBounds = encapsulated;
                        }
                    }
                }

                if (hullBounds != null)
                {
                    boxCollider.center = hullBounds.Value.center;
                    boxCollider.size = hullBounds.Value.size + new Vector3(0, 2f, 0);
                }

                // Added last, once the collider has its final size/center: the zone counts from the moment it is
                // added (Awake runs inside AddComponent).
                AddTo(onboardTriggerTrans.gameObject, ZoneKind.Boat);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchSafeZone.AttachToShip failed: " + e);
            }
        }

        // The 8 corners of a collider's own local-space bounding box, in the collider's own local
        // space (not world space) - callers transform these through the collider's own transform to
        // get world positions, keeping the result invariant to whatever the collider's current world
        // rotation happens to be. MeshCollider falls back to its shared mesh's local bounds; any
        // other/exotic collider type falls back to its (world-space) Collider.bounds transformed back
        // into that collider's own local space, which is only an approximation for a rotated shape.
        private static Vector3[] GetLocalCorners(Collider collider)
        {
            Vector3 center;
            Vector3 half;

            switch (collider)
            {
                case BoxCollider box:
                    center = box.center;
                    half = box.size / 2f;
                    break;
                case SphereCollider sphere:
                    center = sphere.center;
                    half = Vector3.one * sphere.radius;
                    break;
                case CapsuleCollider capsule:
                    float halfHeight = Mathf.Max(capsule.height, capsule.radius * 2f) / 2f;
                    half = capsule.direction switch
                    {
                        0 => new Vector3(halfHeight, capsule.radius, capsule.radius),
                        2 => new Vector3(capsule.radius, capsule.radius, halfHeight),
                        _ => new Vector3(capsule.radius, halfHeight, capsule.radius),
                    };
                    center = capsule.center;
                    break;
                case MeshCollider mesh when mesh.sharedMesh != null:
                    center = mesh.sharedMesh.bounds.center;
                    half = mesh.sharedMesh.bounds.extents;
                    break;
                default:
                    center = collider.transform.InverseTransformPoint(collider.bounds.center);
                    half = collider.bounds.extents;
                    break;
            }

            Vector3[] corners = new Vector3[8];

            for (int i = 0; i < 8; i++)
            {
                corners[i] = center + new Vector3(
                    (i & 1) == 0 ? -half.x : half.x,
                    (i & 2) == 0 ? -half.y : half.y,
                    (i & 4) == 0 ? -half.z : half.z);
            }

            return corners;
        }

        // General case of IsPointInSafeZone: true if a sphere of the given radius centered at
        // origin overlaps any safe zone's collider (radius 0 = point containment).
        public static bool OverlapsSafeZone(Vector3 origin, float radius)
        {
            return Overlaps(origin, radius, false);
        }

        // The shared zone test behind all the public queries. Skips zones that are switched off (see
        // IsEnabledBySettings) and zones whose collider is off: ClosestPoint then returns the point itself,
        // which would put every point in the world inside. monsterBlockingOnly also skips zones that don't
        // keep monsters out (see KeepsMonstersOut). ClosestPoint works in world space for the ward capsule,
        // trader capsule and the ship's rotated box alike.
        private static bool Overlaps(Vector3 origin, float radius, bool monsterBlockingOnly)
        {
            foreach (TwitchSafeZone safeZone in s_activeSafeZones)
            {
                if (safeZone.m_collider == null || !safeZone.m_collider.enabled || !safeZone.m_collider.gameObject.activeInHierarchy)
                    continue;

                if (!safeZone.IsEnabledBySettings())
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
        // the projectile / victim is, never where the attack came from: a monster that clips into a zone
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
        // (SafeZoneAIHelper). Independent of burning. From the boat's or ward's own settings, so every
        // game agrees; a trader's zone never acts on creatures (traders have the vanilla "no monsters"
        // area, see SYNC_ISSUES.md decision 3).
        private bool KeepsMonstersOut()
        {
            return m_kind != ZoneKind.Trader && HasBuiltSetting(TwitchBuiltSettings.Flags.PushCreatures);
        }

        private bool BurnsMonsters()
        {
            return m_kind != ZoneKind.Trader && HasBuiltSetting(TwitchBuiltSettings.Flags.BurnCreatures);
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
                SafeZoneBurnHelper.Apply(humanoid);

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
