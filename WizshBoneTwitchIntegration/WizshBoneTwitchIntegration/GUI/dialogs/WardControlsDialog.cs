using Jotunn.Managers;
using System;
using UnityEngine;
using UnityEngine.UI;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// The Twitch Ward's own settings panel, opened by using a ward (<see cref="Components.TwitchSafeZoneControls"/>):
    /// its radius, and whether it pushes and burns spawned creatures. Owned by <see cref="WizshBoneGUI"/>, so it works
    /// without the WizshBone window open. Save hands the values to the caller, which writes them to the ward (or asks
    /// the ward's owner to); this panel never touches the ward itself.
    /// </summary>
    internal class WardControlsDialog
    {
        private GameObject m_panel;
        private InputField m_radiusInput;
        private Toggle     m_pushToggle;
        private Toggle     m_burnToggle;
        private Button     m_saveButton;
        private Button     m_cancelButton;
        private bool       m_blockingInput;

        private int m_radius;
        private bool m_push;
        private bool m_burn;

        private const float PanelWidth  = 420f;
        private const float PanelHeight = 300f;
        private const float TitleY      = -40f;
        private const float FirstRowY   = -95f;
        private const float RowGap      = 48f;
        private const float LabelX      = -60f;
        private const float LabelWidth  = 240f;
        private const float FieldX      = 120f;
        private const float FieldWidth  = 100f;
        private const float SaveBtnX    = -110f;
        private const float CancelBtnX  =  110f;
        private const float BtnY        =  40f;
        private const float BtnWidth    =  160f;
        private const float BtnHeight   =  50f;

        /// <summary>
        /// Creates the panel once and hides it. Must be called after <see cref="GUIManager.OnCustomGUIAvailable"/>.
        /// </summary>
        public void Init()
        {
            if (m_panel != null)
                return;

            m_panel = GUIManager.Instance.CreateWoodpanel(
                parent:    GUIManager.CustomGUIFront.transform,
                anchorMin: new Vector2(0.5f, 0.5f),
                anchorMax: new Vector2(0.5f, 0.5f),
                position:  Vector2.zero,
                width:     PanelWidth,
                height:    PanelHeight,
                draggable: false
            );

            CreateText("Twitch Ward", new Vector2(0f, TitleY), PanelWidth - 40f, 18, GUIManager.Instance.ValheimOrange, TextAnchor.MiddleCenter);

            CreateLabel("Radius (meters)", 0);
            m_radiusInput = GuiFieldBuilder.CreateIntField(m_panel, new Vector2(FieldX, FirstRowY), FieldWidth, 0,
                value => m_radius = value, maxLength: 3, min: 1, max: 100);

            CreateLabel("Push spawned creatures out", 1);
            m_pushToggle = GuiFieldBuilder.CreateBoolField(m_panel, new Vector2(FieldX, FirstRowY - RowGap), FieldWidth, false, value => m_push = value);

            CreateLabel("Burn spawned creatures", 2);
            m_burnToggle = GuiFieldBuilder.CreateBoolField(m_panel, new Vector2(FieldX, FirstRowY - 2f * RowGap), FieldWidth, false, value => m_burn = value);

            m_saveButton = CreateButton("Save", SaveBtnX, GUIManager.Instance.ValheimOrange);
            m_cancelButton = CreateButton("Cancel", CancelBtnX, GUIManager.Instance.ValheimBeige);
            m_cancelButton.onClick.AddListener(Hide);

            m_panel.SetActive(false);
        }

        /// <summary>
        /// Shows the panel with the ward's current values. <paramref name="onSave"/> gets the radius, push and burn the
        /// player saved. False when the panel isn't initialised yet.
        /// </summary>
        public bool Show(int radius, bool push, bool burn, Action<int, bool, bool> onSave)
        {
            if (m_panel == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] WardControlsDialog.Show called before Init().");
                return false;
            }

            m_radius = Mathf.Clamp(radius, 1, 100);
            m_push = push;
            m_burn = burn;

            m_radiusInput.SetTextWithoutNotify(m_radius.ToString());
            m_pushToggle.SetIsOnWithoutNotify(push);
            m_burnToggle.SetIsOnWithoutNotify(burn);

            m_saveButton.onClick.RemoveAllListeners();
            m_saveButton.onClick.AddListener(() =>
            {
                Hide();
                onSave?.Invoke(m_radius, m_push, m_burn);
            });

            m_panel.transform.SetAsLastSibling();
            m_panel.SetActive(true);

            if (!m_blockingInput)
            {
                m_blockingInput = true;
                InputBlockGate.Push();
            }

            return true;
        }

        public void Hide()
        {
            if (m_panel != null)
                m_panel.SetActive(false);

            if (m_blockingInput)
            {
                m_blockingInput = false;
                InputBlockGate.Pop();
            }
        }

        public bool IsVisible => m_panel != null && m_panel.activeSelf;

        private void CreateLabel(string text, int row)
        {
            CreateText(text, new Vector2(LabelX, FirstRowY - row * RowGap), LabelWidth, GuiFieldBuilder.FieldFontSize + 1,
                GUIManager.Instance.ValheimBeige, TextAnchor.MiddleLeft);
        }

        private void CreateText(string text, Vector2 position, float width, int fontSize, Color color, TextAnchor alignment)
        {
            Text label = GUIManager.Instance.CreateText(
                text:                text,
                parent:              m_panel.transform,
                anchorMin:           new Vector2(0.5f, 1f),
                anchorMax:           new Vector2(0.5f, 1f),
                position:            position,
                font:                GUIManager.Instance.AveriaSerifBold,
                fontSize:            fontSize,
                color:               color,
                outline:             true,
                outlineColor:        Color.black,
                width:               width,
                height:              30f,
                addContentSizeFitter: false
            ).GetComponent<Text>();
            label.alignment = alignment;
        }

        private Button CreateButton(string text, float posX, Color textColor)
        {
            GameObject btnObj = GuiHelper.CreateButton(
                text:      text,
                parent:    m_panel.transform,
                anchorMin: new Vector2(0.5f, 0f),
                anchorMax: new Vector2(0.5f, 0f),
                position:  new Vector2(posX, BtnY),
                width:     BtnWidth,
                height:    BtnHeight
            );
            btnObj.SetActive(true);
            btnObj.GetComponentInChildren<Text>().color = textColor;
            return btnObj.GetComponent<Button>();
        }
    }
}
