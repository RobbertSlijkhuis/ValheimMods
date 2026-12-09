using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    internal class TwitchSafeZoneControls : MonoBehaviour, Hoverable, Interactable, TextReceiver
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

        // Caches the last VisualMode this instance actually applied, so Update() can detect a
        // change made by any client (including this one) and react exactly once - mirrors
        // TwitchSurpriseChest's m_openHandledLocally pattern.
        private VisualMode m_appliedVisualMode;
        // Same idea for the radius: the last value this instance applied locally, so a change
        // written by any other client is picked up once by CheckSyncedState().
        private float m_appliedRadius;
        private float radius;
        private readonly int radiusHash = "SafeZoneRadius_WBTI".GetStableHashCode();

        // The radius limits, in meters, used by the text box and wherever the radius is applied or written.
        private const float MinRadius = 1f;
        private const float MaxRadius = 100f;

        // The radius box is vanilla's TextInput, shared with signs and renames; it only limits the number of characters.
        // This listener makes the text jump to the limit while typing, like the editor's number fields
        // (GuiFieldBuilder.CreateIntField). It acts only while this ward's request is open, and removes itself otherwise.
        private static readonly AccessTools.FieldRef<TextInput, TextReceiver> s_queuedReceiver =
            AccessTools.FieldRefAccess<TextInput, TextReceiver>("m_queuedSign");
        private UnityAction<string> m_radiusBoxListener;
        private readonly int visualModeHash = "SafeZoneVisualMode_WBTI".GetStableHashCode();

        // A player who doesn't own the ward asks the owner to write the change (see "Never take ownership to write" in
        // CLAUDE.md), once, with the exact value. No game applies a change before the ZDO shows it (CheckSyncedState),
        // so a request lost to an owner that has just left changes nothing anywhere: the player sees it didn't work and
        // tries again. Never resent, so an older request can't arrive after a newer one.
        private const string SetModeRpc = "WBTI_Ward_SetMode";
        private const string SetRadiusRpc = "WBTI_Ward_SetRadius";

        public void Awake()
        {
            try
            {
                m_netView = transform.parent.gameObject.GetComponent<ZNetView>();

                if (m_netView == null || !m_netView.IsValid())
                    return;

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

                // The mode and radius only ever change from a player interacting (see Interact()),
                // so a twice-a-second check is plenty responsive without paying a per-frame Update() cost.
                InvokeRepeating(nameof(CheckSyncedState), 0.5f, 0.5f);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("Could not finish TwitchSafeZoneControls Awake: " + e);
            }
        }

        private void CheckSyncedState()
        {
            try
            {
                if (m_netView == null || !m_netView.IsValid())
                    return;

                ZDO zdo = m_netView.GetZDO();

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
                Jotunn.Logger.LogError("TwitchSafeZoneControls.CheckSyncedState failed: " + e);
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
                Jotunn.Logger.LogError("TwitchSafeZoneControls.RPC_SetMode failed: " + e);
            }
        }

        private void RPC_SetRadius(long sender, float value)
        {
            try
            {
                if (!m_netView.IsValid() || !m_netView.IsOwner())
                    return;

                // The sender may be a modified game: the owner clamps, the same as SetText.
                if (float.IsNaN(value))
                    return;

                m_netView.GetZDO().Set(radiusHash, Mathf.Clamp(value, MinRadius, MaxRadius));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchSafeZoneControls.RPC_SetRadius failed: " + e);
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
            string text = $"{inputString} Change radius\n{inputAltString} Cycle shield/projector/hidden";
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

                TextInput.instance.RequestText(this, $"Enter radius ({MinRadius:G}-{MaxRadius:G})", 3);
                WatchRadiusBox();
                return true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError(e);
                return false;
            }
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item)
        {
            return false;
        }

        // The radius the ward has, within the limits: a ward saved with a larger one shows the size it really is.
        public string GetText()
        {
            return $"{m_appliedRadius}";
        }

        public void SetText(string value)
        {
            if (string.IsNullOrEmpty(value) || !IsDigitsOnly(value))
                return;

            float floatValue = Mathf.Clamp(float.Parse(value), MinRadius, MaxRadius);

            // Any player can change the radius, not just the owner. The owner writes it and applies it right away;
            // CheckSyncedState() applies it on every other client. A non-owner doesn't apply it itself: until the
            // owner's write arrives, CheckSyncedState would set the old radius back.
            if (m_netView.IsOwner())
            {
                m_netView.GetZDO().Set(radiusHash, floatValue);
                ApplyRadius(floatValue);
            }
            else
                Request(SetRadiusRpc, floatValue);
        }

        // Added after RequestText, so the box's starting text (set in TextInput.Show) doesn't go through it.
        private void WatchRadiusBox()
        {
            StopWatchingRadiusBox();
            m_radiusBoxListener = OnRadiusBoxChanged;
            TextInput.instance.m_inputField.onValueChanged.AddListener(m_radiusBoxListener);
        }

        private void StopWatchingRadiusBox()
        {
            if (m_radiusBoxListener == null)
                return;

            if (TextInput.instance != null)
                TextInput.instance.m_inputField.onValueChanged.RemoveListener(m_radiusBoxListener);

            m_radiusBoxListener = null;
        }

        private void OnRadiusBoxChanged(string text)
        {
            try
            {
                TextInput input = TextInput.instance;

                // Closed, or the box now belongs to a sign, a rename or another ward.
                if (input == null || !input.m_panel.activeSelf || !ReferenceEquals(s_queuedReceiver(input), this))
                {
                    StopWatchingRadiusBox();
                    return;
                }

                // Anything but a digit is dropped here, not through the field's contentType: the field is shared, and a
                // contentType left on it would strip the letters from the next sign's text when TextInput.Show sets it.
                string shown = KeepDigits(text);

                if (shown.Length > 0)
                {
                    float value = float.Parse(shown);
                    float clamped = Mathf.Clamp(value, MinRadius, MaxRadius);

                    if (clamped != value)
                        shown = clamped.ToString("G");
                }

                if (shown != text)
                    input.m_inputField.SetTextWithoutNotify(shown);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchSafeZoneControls.OnRadiusBoxChanged failed: " + e);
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
                StopWatchingRadiusBox();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchSafeZoneControls.OnDestroy failed: " + e);
            }
        }

        private bool IsDigitsOnly(string value)
        {
            foreach (char character in value)
            {
                if (character < '0' || character > '9')
                    return false;
            }

            return true;
        }

        private static string KeepDigits(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            var digits = new System.Text.StringBuilder(value.Length);

            foreach (char character in value)
            {
                if (character >= '0' && character <= '9')
                    digits.Append(character);
            }

            return digits.ToString();
        }
    }
}
