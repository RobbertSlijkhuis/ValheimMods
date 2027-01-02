using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Step-2 form for StatusEffect - full multi-entry list support via
    /// <see cref="EntryListEditor{TEntry}"/>. The 7 <c>playerScale</c> sub-fields (shown only for
    /// PlayerShrink/PlayerGrow in the old form) are now hidden always, regardless of Name - each
    /// one's class-level default in <c>SE_PlayerScaleData</c> already matches the old form's
    /// defaults, so this is transparent. Persists through death+Renew are paired. A fresh list
    /// starts with one default entry, and a list row's label follows the entry's name as it's edited.
    /// </summary>
    internal class StatusEffectForm : IRedeemStep2Form
    {
        private readonly EntryListEditor<StatusEffectEntry> m_list;

        public StatusEffectForm(ConfirmDialog confirmDialog)
        {
            m_list = new EntryListEditor<StatusEffectEntry>(confirmDialog);
        }

        public void Build(GameObject parent)
        {
            m_list.Build(parent, RedeemWizard.BodyTopY, ItemLabel, BuildEntryFields);
        }

        private static string ItemLabel(StatusEffectEntry entry)
        {
            return string.IsNullOrEmpty(entry.name) ? "New status effect" : RedeemPrefabCatalog.GetStatusEffectDisplayName(entry.name);
        }

        private static bool IsPlayerScaleEffect(string name)
        {
            return name == "PlayerShrink" || name == "PlayerGrow";
        }

        // A newly picked effect starts with its own duration.
        private static void SetEffect(StatusEffectEntry entry, string name)
        {
            entry.name = name;
            entry.duration = RedeemPrefabCatalog.LookupStatusEffectTTL(name);
        }

        private void BuildEntryFields(GameObject cardRoot, StatusEffectEntry entry)
        {
            GuiHelper.ClearContainer(cardRoot);
            var layout = new Step2RowLayout(cardRoot, m_list.CardContentTopY, m_list.CardContentWidth);
            EntrySettingRows<StatusEffectEntry> rows = m_list.Rows(layout, entry, other => other);

            string firstEffect = RedeemPrefabCatalog.StatusEffects.Count > 0 ? RedeemPrefabCatalog.StatusEffects[0].Value : null;

            // The dropdown shows its first option when no effect is saved, so save that option too - otherwise it would
            // display an effect that was never actually stored.
            if (string.IsNullOrEmpty(entry.name) && firstEffect != null)
            {
                SetEffect(entry, firstEffect);
                m_list.RefreshListLabels();
            }

            List<DropdownOption> nameOptions = RedeemPrefabCatalog.EnsureIncludesCurrentValue(RedeemPrefabCatalog.StatusEffects, entry.name);
            // No All button: it would make every entry the same effect.
            layout.DropdownRow("Name", "The status effect to apply.", nameOptions, entry.name, v =>
            {
                // Picking the same effect again keeps the duration.
                if (v == entry.name)
                    return;

                SetEffect(entry, v);
                m_list.RefreshListLabels();
                BuildEntryFields(cardRoot, entry);
            },
            defaultValue: firstEffect);

            bool isPlayerScale = IsPlayerScaleEffect(entry.name);
            rows.FloatRow("Duration",
                isPlayerScale
                    ? "How long the scale/speed change lasts, in seconds. Unlike other effects, both -1 and 0 fall back to a fixed 30 seconds."
                    : "How long the effect lasts, in seconds. Use -1 for the effect's own default duration and 0 for infinite.",
                e => ref e.duration, defaultValue: -1f);
            layout.PairRow(
                () => rows.ToggleRow("Persists through death", "Whether this status effect survives the player dying.",
                    e => ref e.persistsThroughDeath, defaultValue: false),
                () => rows.ToggleRow("Renew", $"Whether re-applying this redeem while already active resets its {Emphasis.Of("Duration")}.",
                    e => ref e.renew, defaultValue: false));

            // Runs on every (re)build of this card, including the Name-dropdown-triggered rebuild
            // above, so the card and page scroll range always match the currently rendered rows.
            m_list.SetCardContentHeight(Mathf.Abs(layout.CurrentY));
        }

        public void Populate(RedeemData working)
        {
            StatusEffectData data = working.statusEffectData;

            // A redeem with no status effects does nothing, so a fresh (or emptied) list starts
            // with one default entry - same as SpawnCreatureForm.
            if (data.list.Count == 0)
                data.list.Add(new StatusEffectEntry());

            m_list.Populate(data.list, () => data.random, v => data.random = v);
        }
    }
}
