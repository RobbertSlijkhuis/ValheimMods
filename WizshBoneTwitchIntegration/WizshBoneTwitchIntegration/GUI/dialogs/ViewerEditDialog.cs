using System;
using Jotunn.GUI;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// A reusable modal panel prompting for a viewer's name, colors and ban - the editable
    /// <c>ViewerEntry</c> fields (<see cref="WizshBoneTwitchIntegration.Models.ViewerEntry"/>;
    /// <c>effects</c> isn't editable here, matching RedesignUI.dc.html's viewer-edit modal). Same
    /// panel lifecycle as <see cref="InputDialog"/> (<see cref="Init"/> once, <see cref="Show"/>,
    /// <see cref="Hide"/>, <see cref="IsVisible"/>, blocks input via <see cref="InputBlockGate"/>),
    /// with two side-by-side color swatches (<see cref="GuiFieldBuilder.CreateColorField"/>): the
    /// main color and the emission (glow) color.
    ///
    /// The emission color is "linked" to the main color while the two are equal: the emission swatch
    /// then follows the main swatch as it is picked, and a linked emission color is handed back as ""
    /// (<c>ViewerEntry.emissionColor</c>'s "same as color"), so a later change to the main color keeps
    /// the glow in step.
    /// </summary>
    internal class ViewerEditDialog
    {
        private GameObject m_panel;
        private Text       m_titleText;
        private Text       m_descriptionText;
        private InputField m_nameInput;
        private Toggle     m_bannedToggle;
        private Text       m_noColorButtonText;
        private string     m_resetColor;
        private GameObject m_colorSwatch;
        private GameObject m_emissionSwatch;
        private Text       m_feedbackText;
        private Button     m_confirmButton;
        private Button     m_cancelButton;
        private Text       m_confirmButtonText;
        private bool       m_blockingInput;

        private Text       m_colorLabel;

        private string m_currentColor = "#ffffff";
        private string m_currentEmissionColor = "#ffffff";
        private bool   m_emissionLinked = true;

        // Whether the viewer has a color: one was picked, or the viewer already had one. Without it the viewer is
        // saved without colors and isn't recolored (ViewerEntry.color); the swatches then only hold the picker's start.
        private bool   m_hasColor;

        private const string ColorLabelText   = "Color";
        private const string NoColorLabelText = "Color (none)";

        private const float PanelWidth   = 460f;
        private const float PanelHeight  = 470f;
        private const float TitleY       = -40f;
        private const float DescriptionY = -80f;
        private const float NameLabelY   = -120f;
        private const float NameInputY   = -150f;
        private const float ColorLabelY  = -195f;
        private const float ColorSwatchY = -225f;
        private const float NoColorBtnY  = -265f;
        private const float NoColorBtnH  = 30f;
        private const float BannedY      = -315f;
        private const float BannedLabelInset = 40f;
        private const float FeedbackY    = -355f;
        private const float FieldWidth   = 360f;
        private const float ColorGap     = 12f;   // makes ColorWidth even (174), so ColorX and EmissionX are whole pixels
        private const float ColorWidth   = (FieldWidth - ColorGap) / 2f;
        private const float ColorX       = -(ColorWidth + ColorGap) / 2f;
        private const float EmissionX    =  (ColorWidth + ColorGap) / 2f;
        private const float ConfirmBtnX  = -110f;
        private const float CancelBtnX   =  110f;
        private const float BtnY         =  40f;
        private const float BtnWidth     =  160f;
        private const float BtnHeight    =  50f;

        /// <summary>
        /// Creates the panel once and hides it. Call <see cref="Show"/> to display it.
        /// Must be called after <see cref="GUIManager.OnCustomGUIAvailable"/>.
        /// </summary>
        public void Init()
        {
            if (m_panel != null)
                return;

            m_panel = GUIManager.Instance.CreateWoodpanel(
                parent:    GUIManager.CustomGUIFront.transform,
                anchorMin: new Vector2(0.5f, 0.5f),
                anchorMax: new Vector2(0.5f, 0.5f),
                position:  new Vector2(0f, 0f),
                width:     PanelWidth,
                height:    PanelHeight,
                draggable: false
            );
            m_panel.transform.SetAsLastSibling();

            m_titleText       = CreateCenteredLabel(TitleY, 18, GUIManager.Instance.ValheimOrange, 30f);
            m_descriptionText = CreateCenteredLabel(DescriptionY, 14, GUIManager.Instance.ValheimBeige, 50f);

            CreateFieldLabel("Name", NameLabelY);
            m_nameInput = GuiFieldBuilder.CreateInputField(m_panel, new Vector2(0f, NameInputY), FieldWidth);

            m_colorLabel = CreateFieldLabel(ColorLabelText, ColorLabelY, ColorX, ColorWidth);
            CreateFieldLabel("Emission color", ColorLabelY, EmissionX, ColorWidth);
            // The swatches are (re)built fresh via RebuildColorSwatch/RebuildEmissionSwatch, since
            // GuiFieldBuilder.CreateColorField bakes its initial color in at creation time and has
            // no public "set color" API afterwards.

            GameObject noColorBtn = GuiHelper.CreateButton(
                text:      "No color",
                parent:    m_panel.transform,
                anchorMin: new Vector2(0.5f, 1f),
                anchorMax: new Vector2(0.5f, 1f),
                position:  new Vector2(ColorX, NoColorBtnY),
                width:     ColorWidth,
                height:    NoColorBtnH
            );
            noColorBtn.SetActive(true);
            noColorBtn.GetComponent<Button>().onClick.AddListener(OnNoColor);
            m_noColorButtonText = noColorBtn.GetComponentInChildren<Text>();

            m_bannedToggle = GuiFieldBuilder.CreateBoolField(m_panel, new Vector2(0f, BannedY), FieldWidth, false, null);
            CreateFieldLabel("Banned", BannedY, BannedLabelInset / 2f, FieldWidth - BannedLabelInset);

            m_feedbackText = CreateCenteredLabel(FeedbackY, GuiFieldBuilder.FieldFontSize, GUIManager.Instance.ValheimYellow, 30f);

            m_confirmButton     = CreateButton(ConfirmBtnX, GUIManager.Instance.ValheimOrange);
            m_confirmButtonText = m_confirmButton.GetComponentInChildren<Text>();

            m_cancelButton = CreateButton(CancelBtnX, GUIManager.Instance.ValheimBeige);
            m_cancelButton.GetComponentInChildren<Text>().text = "Cancel";

            m_panel.SetActive(false);
        }

        /// <summary>
        /// Displays the dialog prefilled with <paramref name="suggestedName"/>/
        /// <paramref name="suggestedColor"/>/<paramref name="suggestedEmissionColor"/> (empty =
        /// same as the main color)/<paramref name="suggestedBanned"/>. The name can't be changed with
        /// <paramref name="nameLocked"/>. With <paramref name="resetColor"/> the "No color" button is a "Reset" button,
        /// which puts both colors back to it. Cancel always closes the panel. Confirm invokes
        /// <paramref name="onConfirm"/> with the trimmed name, the color hex, the emission color
        /// hex ("" when it matches the color) and whether they are banned: a null return closes the panel, a non-null return is
        /// treated as a validation error and shown inline, leaving the panel open.
        /// </summary>
        public void Show(
            string title,
            string description,
            string suggestedName,
            string suggestedColor,
            string suggestedEmissionColor,
            bool suggestedBanned,
            bool nameLocked,
            Func<string, string, string, bool, string> onConfirm,
            string confirmText = "Confirm",
            string cancelText  = "Cancel",
            string resetColor  = null)
        {
            if (m_panel == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] ViewerEditDialog.Show called before Init().");
                return;
            }

            m_titleText.text         = title;
            m_descriptionText.text   = description;
            m_confirmButtonText.text = confirmText;
            m_cancelButton.GetComponentInChildren<Text>().text = cancelText;
            m_nameInput.text         = suggestedName;
            m_nameInput.interactable = !nameLocked;
            m_bannedToggle.isOn      = suggestedBanned;
            m_resetColor             = resetColor;
            m_noColorButtonText.text = string.IsNullOrEmpty(resetColor) ? "No color" : "Reset";
            m_feedbackText.text      = "";

            SetHasColor(!string.IsNullOrEmpty(suggestedColor));

            string color = string.IsNullOrEmpty(suggestedColor) ? "#ffffff" : suggestedColor;
            string emissionColor = string.IsNullOrEmpty(suggestedEmissionColor) ? color : suggestedEmissionColor;

            m_emissionLinked = IsSameColor(color, emissionColor);
            RebuildColorSwatch(color);
            RebuildEmissionSwatch(emissionColor);

            m_confirmButton.onClick.RemoveAllListeners();
            m_confirmButton.onClick.AddListener(() =>
            {
                GuiHelper.CloseOpenColorPicker();

                string name  = m_nameInput.text.Trim();

                // An emission color without a main color recolors nothing (ViewerColors.HasColors), so it isn't saved.
                string savedColor = m_hasColor ? m_currentColor : "";
                string emission = !m_hasColor || m_emissionLinked || IsSameColor(m_currentEmissionColor, m_currentColor) ? "" : m_currentEmissionColor;
                string error = onConfirm?.Invoke(name, savedColor, emission, m_bannedToggle.isOn);

                if (error != null)
                {
                    m_feedbackText.text = error;
                    return;
                }

                Hide();
            });

            m_cancelButton.onClick.RemoveAllListeners();
            m_cancelButton.onClick.AddListener(() =>
            {
                GuiHelper.CloseOpenColorPicker();
                Hide();
            });

            m_panel.transform.SetAsLastSibling();
            m_panel.SetActive(true);

            if (!m_blockingInput)
            {
                m_blockingInput = true;
                InputBlockGate.Push();
            }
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

        private void RebuildColorSwatch(string hexValue)
        {
            m_currentColor = hexValue;

            if (m_colorSwatch != null)
                GameObject.Destroy(m_colorSwatch);

            m_colorSwatch = GuiFieldBuilder.CreateColorField(
                m_panel, new Vector2(ColorX, ColorSwatchY), ColorWidth, m_currentColor,
                "Pick Viewer Color", OnColorPicked, applyLive: true);
        }

        private void RebuildEmissionSwatch(string hexValue)
        {
            m_currentEmissionColor = hexValue;

            if (m_emissionSwatch != null)
                GameObject.Destroy(m_emissionSwatch);

            m_emissionSwatch = GuiFieldBuilder.CreateColorField(
                m_panel, new Vector2(EmissionX, ColorSwatchY), ColorWidth, m_currentEmissionColor,
                "Pick Viewer Emission Color", OnEmissionColorPicked, applyLive: true);
        }

        private void SetHasColor(bool hasColor)
        {
            m_hasColor = hasColor;
            m_colorLabel.text = hasColor ? ColorLabelText : NoColorLabelText;
        }

        // "No color": removes the viewer's color; the swatches go back to white as the picker's start.
        // "Reset" (a viewer with a default color): back to that color, with the emission color following it.
        private void OnNoColor()
        {
            GuiHelper.CloseOpenColorPicker();

            bool hasDefault = !string.IsNullOrEmpty(m_resetColor);
            string color = hasDefault ? m_resetColor : "#ffffff";

            SetHasColor(hasDefault);
            m_emissionLinked = true;
            RebuildColorSwatch(color);
            RebuildEmissionSwatch(color);
        }

        private void OnColorPicked(string hex)
        {
            m_currentColor = hex;
            SetHasColor(true);

            if (m_emissionLinked)
                RebuildEmissionSwatch(hex);
        }

        private void OnEmissionColorPicked(string hex)
        {
            m_currentEmissionColor = hex;
            m_emissionLinked = IsSameColor(hex, m_currentColor);
        }

        private static bool IsSameColor(string hexA, string hexB)
        {
            return string.Equals(hexA, hexB, StringComparison.OrdinalIgnoreCase);
        }

        private Text CreateCenteredLabel(float y, int fontSize, Color color, float height)
        {
            Text label = GUIManager.Instance.CreateText(
                text:                "",
                parent:              m_panel.transform,
                anchorMin:           new Vector2(0.5f, 1f),
                anchorMax:           new Vector2(0.5f, 1f),
                position:            new Vector2(0f, y),
                font:                GUIManager.Instance.AveriaSerifBold,
                fontSize:            fontSize,
                color:               color,
                outline:             true,
                outlineColor:        Color.black,
                width:               PanelWidth - 40f,
                height:              height,
                addContentSizeFitter: false
            ).GetComponent<Text>();
            label.alignment = TextAnchor.MiddleCenter;
            return label;
        }

        private Text CreateFieldLabel(string text, float y, float x = 0f, float width = FieldWidth)
        {
            Text label = GUIManager.Instance.CreateText(
                text:                text,
                parent:              m_panel.transform,
                anchorMin:           new Vector2(0.5f, 1f),
                anchorMax:           new Vector2(0.5f, 1f),
                position:            new Vector2(x, y),
                font:                GUIManager.Instance.AveriaSerifBold,
                fontSize:            GuiFieldBuilder.FieldFontSize,
                color:               GUIManager.Instance.ValheimBeige,
                outline:             true,
                outlineColor:        Color.black,
                width:               width,
                height:              20f,
                addContentSizeFitter: false
            ).GetComponent<Text>();
            label.alignment = TextAnchor.MiddleLeft;
            return label;
        }

        private Button CreateButton(float posX, Color textColor)
        {
            GameObject btnObj = GuiHelper.CreateButton(
                text:      "",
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
