using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Gui;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    internal class TwitchSafeZoneControls : MonoBehaviour, Hoverable, Interactable
    {
        // Shared across every client via ZDO (see the ZDO replication pattern in CLAUDE.md) - any player
        // can be the one to cycle it via alt+use, not just the owner, so the shield dome and
        // projector stay in sync for everyone looking at the same ward.
        private enum VisualMode
        {
            Shield,
            Projector,
            None
        }

        private ZNetView m_netView;
        private Transform projectorTransform;
        private Transform colliderTrans;
        private Transform parentTrans;
        private VisualMode visualMode;

        // The ward's push and burn, saved on the ward (SYNC_ISSUES.md decisions 3 and 12). TwitchSafeZone reads them;
        // this class changes them from the ward panel and re-reads them when another game changed them.
        private TwitchBuiltSettings m_builtSettings;

        // Caches the last VisualMode this instance actually applied, so Update() can detect a
        // change made by any client (including this one) and react exactly once - mirrors
        // TwitchSurpriseChest's m_openHandledLocally pattern.
        private VisualMode m_appliedVisualMode;
        // Same idea for the radius: the last value this instance applied locally, so a change
        // written by any other client is picked up once by CheckSyncedState().
        private float m_appliedRadius;
        private float radius;
        private readonly int radiusHash = "SafeZoneRadius_WBTI".GetStableHashCode();

        // The radius limits, in meters, used by the ward panel and wherever the radius is applied or written.
        private const float MinRadius = 1f;
        private const float MaxRadius = 100f;

        private readonly int visualModeHash = "SafeZoneVisualMode_WBTI".GetStableHashCode();

        // A player who doesn't own the ward asks the owner to write the change (see "Never take ownership to write" in
        // CLAUDE.md), once, with the exact value. No game applies a change before the ZDO shows it (CheckSyncedState),
        // so a request lost to an owner that has just left changes nothing anywhere: the player sees it didn't work and
        // tries again. Never resent, so an older request can't arrive after a newer one.
        private const string SetModeRpc = "WBTI_Ward_SetMode";
        private const string SetRadiusRpc = "WBTI_Ward_SetRadius";
        private const string SetPushRpc = "WBTI_Ward_SetPush";
        private const string SetBurnRpc = "WBTI_Ward_SetBurn";

        public void Awake()
        {
            try
            {
                m_netView = transform.parent.gameObject.GetComponent<ZNetView>();

                if (m_netView == null || !m_netView.IsValid())
                    return;

                // The ward is a custom piece, so it adds its own built settings here rather than through
                // TwitchBasePersistentData. Written from the builder's settings when the ward is placed.
                m_builtSettings = TwitchBuiltSettings.Ensure(transform.parent.gameObject, TwitchBuiltSettings.Kind.Ward);

                projectorTransform = transform.Find("projector");
                colliderTrans = transform.parent.Find("safezone");
                parentTrans = transform.parent;
                radius = m_netView.GetZDO().GetFloat(radiusHash, 30f);
                visualMode = (VisualMode)m_netView.GetZDO().GetInt(visualModeHash, (int)VisualMode.Shield);
                m_appliedVisualMode = visualMode;

                ApplyRadius(radius);
                ApplyVisualMode();

                m_netView.Register<int>(SetModeRpc, RPC_SetMode);
                m_netView.Register<float>(SetRadiusRpc, RPC_SetRadius);
                m_netView.Register<bool>(SetPushRpc, RPC_SetPush);
                m_netView.Register<bool>(SetBurnRpc, RPC_SetBurn);

                // The mode, radius, push and burn only ever change from a player interacting (see Interact()),
                // so a twice-a-second check is plenty responsive without paying a per-frame Update() cost.
                InvokeRepeating(nameof(CheckSyncedState), 0.5f, 0.5f);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Could not finish TwitchSafeZoneControls Awake: " + e);
            }
        }

        private void CheckSyncedState()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

                // MIGRATION(1.0.3): wards built before the prefab was a distant object are saved without it, so they
                // unload while a player is still inside a large zone. The game only corrects that while the ward loads
                // and only on its owner (ZNetView.Awake), and a ward usually has no owner yet at that moment.
                if (m_netView.IsOwner() && zdo.Distant != m_netView.m_distant)
                    zdo.SetDistant(m_netView.m_distant);

                // Push and burn: TwitchSafeZone reads them from here on every query, so a re-read is all a change needs.
                m_builtSettings?.Refresh();

                // Clamped the same way ApplyRadius does: m_appliedRadius holds the clamped value, so
                // comparing the raw ZDO value would never match an out-of-range one and re-apply
                // (and rebuild the dome) on every check.
                float zdoRadius = Mathf.Clamp(zdo.GetFloat(radiusHash, radius), MinRadius, MaxRadius);

                if (!Mathf.Approximately(zdoRadius, m_appliedRadius))
                    ApplyRadius(zdoRadius);

                VisualMode zdoVisualMode = (VisualMode)zdo.GetInt(visualModeHash, (int)VisualMode.Shield);

                if (zdoVisualMode == m_appliedVisualMode)
                    return;

                visualMode = zdoVisualMode;
                m_appliedVisualMode = zdoVisualMode;
                ApplyVisualMode();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchSafeZoneControls.CheckSyncedState failed: " + e);
            }
        }

        // The owner writes the change; CheckSyncedState then applies it on every game, the sender's included.
        private void RPC_SetMode(long sender, int mode)
        {
            try
            {
                if (!m_netView.IsValid() || !m_netView.IsOwner())
                    return;

                if (mode < (int)VisualMode.Shield || mode > (int)VisualMode.None)
                    return;

                m_netView.GetZDO().Set(visualModeHash, mode);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchSafeZoneControls.RPC_SetMode failed: " + e);
            }
        }

        private void RPC_SetRadius(long sender, float value)
        {
            try
            {
                if (!m_netView.IsValid() || !m_netView.IsOwner())
                    return;

                // The sender may be a modified game: the owner clamps, the same as the ward panel.
                if (float.IsNaN(value))
                    return;

                m_netView.GetZDO().Set(radiusHash, Mathf.Clamp(value, MinRadius, MaxRadius));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchSafeZoneControls.RPC_SetRadius failed: " + e);
            }
        }

        private void RPC_SetPush(long sender, bool on)
        {
            try
            {
                // SetFlag writes only on the owner.
                m_builtSettings?.SetFlag(TwitchBuiltSettings.Flags.PushCreatures, on);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchSafeZoneControls.RPC_SetPush failed: " + e);
            }
        }

        private void RPC_SetBurn(long sender, bool on)
        {
            try
            {
                // SetFlag writes only on the owner.
                m_builtSettings?.SetFlag(TwitchBuiltSettings.Flags.BurnCreatures, on);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchSafeZoneControls.RPC_SetBurn failed: " + e);
            }
        }

        // Any other game than the owner asks the owner, once. Without an owner the request goes to everyone and nobody
        // writes it (the owner check in the handlers): nothing changes, and the player tries again.
        private void Request(string rpc, object value)
        {
            m_netView.InvokeRPC(rpc, value);
        }

        public string GetHoverText()
        {
            string title = "Twitch Ward (Active)\n";
            string inputString = Localization.instance.Localize("[<color=yellow>$KEY_Use</color>]");
            string inputAltString = Localization.instance.Localize("[<color=yellow>$KEY_AltPlace + $KEY_Use</color>]");
            string text = $"{inputString} Ward settings\n{inputAltString} Cycle shield/projector/hidden";
            return title + text;
        }

        public string GetHoverName()
        {
            return gameObject.name;
        }

        public float GetHoverOffset()
        {
            return 0f;
        }

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            try
            {
                if (hold)
                    return false;

                if (alt)
                {
                    if (projectorTransform == null)
                        throw new Exception("Could not find projector gameObject");

                    // Cycles on from the mode in the ZDO. Two presses before the first change has arrived ask for the same
                    // next mode twice, so they move one step.
                    VisualMode currentMode = (VisualMode)m_netView.GetZDO().GetInt(visualModeHash, (int)VisualMode.Shield);

                    VisualMode nextMode = currentMode switch
                    {
                        VisualMode.Shield => VisualMode.Projector,
                        VisualMode.Projector => VisualMode.None,
                        _ => VisualMode.Shield,
                    };

                    // Any player can interact with this ward, not just its owner. CheckSyncedState then applies the
                    // change on every client, including this one.
                    if (m_netView.IsOwner())
                        m_netView.GetZDO().Set(visualModeHash, (int)nextMode);
                    else
                        Request(SetModeRpc, (int)nextMode);

                    return true;
                }

                return OpenSettingsPanel();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchSafeZoneControls.Interact failed: " + e);
                return false;
            }
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item)
        {
            return false;
        }

        // The panel shows the values the ward has now (from the ZDO, within the limits).
        private bool OpenSettingsPanel()
        {
            WizshBoneGUI gui = Game.instance?.gameObject.GetComponent<WizshBoneGUI>();

            if (gui == null || m_builtSettings == null)
                return false;

            m_builtSettings.Refresh();

            int shownRadius = Mathf.RoundToInt(m_appliedRadius);
            bool shownPush = m_builtSettings.Has(TwitchBuiltSettings.Flags.PushCreatures);
            bool shownBurn = m_builtSettings.Has(TwitchBuiltSettings.Flags.BurnCreatures);

            return gui.ShowWardControls(shownRadius, shownPush, shownBurn,
                (newRadius, push, burn) => SaveSettings(newRadius, push, burn, newRadius != shownRadius, push != shownPush, burn != shownBurn));
        }

        // Any player can change the ward, not just the owner. Only what this player changed is saved, compared with what
        // the panel showed when it opened: compared with the ward's values now, a value another player changed in the
        // meantime would be set back. The owner writes it and applies the radius right away; CheckSyncedState() applies
        // everything on every other client. A non-owner doesn't apply anything itself: until the owner's write arrives,
        // CheckSyncedState would set the old values back.
        private void SaveSettings(int newRadius, bool push, bool burn, bool radiusChanged, bool pushChanged, bool burnChanged)
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                float radiusValue = Mathf.Clamp(newRadius, MinRadius, MaxRadius);

                if (m_netView.IsOwner())
                {
                    if (radiusChanged)
                    {
                        m_netView.GetZDO().Set(radiusHash, radiusValue);
                        ApplyRadius(radiusValue);
                    }

                    if (pushChanged)
                        m_builtSettings.SetFlag(TwitchBuiltSettings.Flags.PushCreatures, push);

                    if (burnChanged)
                        m_builtSettings.SetFlag(TwitchBuiltSettings.Flags.BurnCreatures, burn);

                    return;
                }

                if (radiusChanged)
                    Request(SetRadiusRpc, radiusValue);

                if (pushChanged)
                    Request(SetPushRpc, push);

                if (burnChanged)
                    Request(SetBurnRpc, burn);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchSafeZoneControls.SaveSettings failed: " + e);
            }
        }

        // Local-only: applies the radius to this client's copy of the ward. Never writes the ZDO.
        private void ApplyRadius(float value)
        {
            if (colliderTrans == null || projectorTransform == null || parentTrans == null)
                throw new Exception("Transform is null");

            value = Mathf.Clamp(value, MinRadius, MaxRadius);
            m_appliedRadius = value;
            radius = value;

            CircleProjector projectorComp = projectorTransform.gameObject.GetComponent<CircleProjector>();
            CapsuleCollider colliderComp = colliderTrans.gameObject.GetComponent<CapsuleCollider>();
            ParticleSystemForceField forceFieldComp = parentTrans.gameObject.GetComponent<ParticleSystemForceField>();
            projectorComp.m_radius = value;
            projectorComp.m_nrOfSegments = Mathf.RoundToInt(value * 4f);
            projectorComp.m_speed = 3.2f / value;
            colliderComp.radius = value;
            forceFieldComp.endRange = value;

            ColliderBoundsHelper.Refresh(colliderTrans.gameObject);

            if (visualMode == VisualMode.Shield)
                ShieldDomeHelper.ShowDome(this, parentTrans.position, value, ShieldColors.Ward);
        }

        // Applies the current visualMode to both the projector and the shield dome, showing at
        // most one of them at a time (or neither, for VisualMode.None).
        private void ApplyVisualMode()
        {
            projectorTransform.gameObject.SetActive(visualMode == VisualMode.Projector);

            if (visualMode == VisualMode.Shield)
                ShieldDomeHelper.ShowDome(this, parentTrans.position, m_appliedRadius, ShieldColors.Ward);
            else
                ShieldDomeHelper.HideDome(this);
        }

        public void OnDestroy()
        {
            try
            {
                ShieldDomeHelper.HideDome(this);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] TwitchSafeZoneControls.OnDestroy failed: " + e);
            }
        }
    }
}
