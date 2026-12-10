using Jotunn.Managers;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Lists a profile's backups (<see cref="ProfileBackupHelper"/>, at most <see cref="ProfileBackupHelper.MaxBackups"/>),
    /// newest first: when, what replaced it (a sync from a player or an import of a file) and how many redeems it had,
    /// each with a Restore button. Restoring is left to the caller, which may have to turn redeems off first.
    /// </summary>
    internal class ProfileBackupsDialog
    {
        private GameObject m_panel;
        private Text       m_titleText;
        private Text       m_emptyText;
        private readonly List<(Text Label, Button Restore)> m_rows = new List<(Text, Button)>();
        private bool       m_blockingInput;

        private const float PanelWidth  = 620f;
        private const float RowsTopY    = -90f;
        private const float RowHeight   = 44f;
        private const float LabelX      = -70f;
        private const float LabelWidth  = 440f;
        private const float RestoreX    = 220f;
        private const float RestoreWidth = 110f;
        private const float CloseBtnY   = 40f;
        private const float BtnHeight   = 50f;

        private static float PanelHeight => -RowsTopY + ProfileBackupHelper.MaxBackups * RowHeight + 110f;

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

            m_titleText = CreateText("", new Vector2(0f, -40f), PanelWidth - 40f, 18, GUIManager.Instance.ValheimOrange, TextAnchor.MiddleCenter);
            m_emptyText = CreateText("This profile has no backups.", new Vector2(0f, RowsTopY), PanelWidth - 40f,
                GuiFieldBuilder.FieldFontSize + 1, GUIManager.Instance.ValheimBeige, TextAnchor.MiddleCenter);

            for (int i = 0; i < ProfileBackupHelper.MaxBackups; i++)
            {
                float y = RowsTopY - i * RowHeight;
                Text label = CreateText("", new Vector2(LabelX, y), LabelWidth, GuiFieldBuilder.FieldFontSize + 1,
                    GUIManager.Instance.ValheimBeige, TextAnchor.MiddleLeft);
                Button restore = CreateButton("Restore", new Vector2(0.5f, 1f), new Vector2(RestoreX, y), RestoreWidth, 36f, GUIManager.Instance.ValheimOrange);
                m_rows.Add((label, restore));
            }

            Button close = CreateButton("Close", new Vector2(0.5f, 0f), new Vector2(0f, CloseBtnY), 160f, BtnHeight, GUIManager.Instance.ValheimBeige);
            close.onClick.AddListener(Hide);

            m_panel.SetActive(false);
        }

        /// <summary>
        /// Shows the backups of <paramref name="profileName"/>. <paramref name="onRestore"/> gets the backup the clicked row
        /// shows, not its place in the list (the list can change while the dialog is open); the dialog closes first.
        /// </summary>
        public void Show(string profileName, Action<ProfileBackupEntry> onRestore)
        {
            if (m_panel == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] ProfileBackupsDialog.Show called before Init().");
                return;
            }

            List<ProfileBackupEntry> backups = ProfileBackupHelper.Read(profileName);

            m_titleText.text = $"Backups of '{profileName}'";
            m_emptyText.gameObject.SetActive(backups.Count == 0);

            for (int i = 0; i < m_rows.Count; i++)
            {
                bool used = i < backups.Count;
                m_rows[i].Label.gameObject.SetActive(used);
                m_rows[i].Restore.gameObject.SetActive(used);

                if (!used)
                    continue;

                m_rows[i].Label.text = Describe(backups[i]);

                ProfileBackupEntry backup = backups[i];
                m_rows[i].Restore.onClick.RemoveAllListeners();
                m_rows[i].Restore.onClick.AddListener(() =>
                {
                    Hide();
                    onRestore?.Invoke(backup);
                });
            }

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

        // e.g. "2026-12-09 14:30 - before a sync from Bob - 12 redeems"
        private static string Describe(ProfileBackupEntry backup)
        {
            string what = backup.source == ProfileBackupHelper.SourceImport
                ? $"before importing {backup.from}"
                : $"before a sync from {backup.from}";

            return $"{backup.date} - {what} - {backup.redeemCount} redeems";
        }

        private Text CreateText(string text, Vector2 position, float width, int fontSize, Color color, TextAnchor alignment)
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
            return label;
        }

        private Button CreateButton(string text, Vector2 anchor, Vector2 position, float width, float height, Color textColor)
        {
            GameObject btnObj = GuiHelper.CreateButton(
                text:      text,
                parent:    m_panel.transform,
                anchorMin: anchor,
                anchorMax: anchor,
                position:  position,
                width:     width,
                height:    height
            );
            btnObj.SetActive(true);
            btnObj.GetComponentInChildren<Text>().color = textColor;
            return btnObj.GetComponent<Button>();
        }
    }
}
