using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// The Damage tab shared by Detonate and 7 of the SpawnAbilityFamily types (Windmill/Smite/
    /// Meteor/Trap/LogRain/BoatRain/Door), each passing in its own <see cref="DamageData"/> instance.
    /// Each also says which damage types are relevant to it: only those get a row. A type without a row
    /// keeps its value (only a profile.yaml edited by hand can have one) and is still dealt.
    ///
    /// Owns the form's General/Damage tabs (<see cref="GeneralDamageTabSwitcher"/>) too. The form calls
    /// <see cref="BuildTabs"/>, adds its own rows to the General tab, then calls <see cref="Build"/>.
    /// </summary>
    internal class DamageTabForm
    {
        private readonly GeneralDamageTabSwitcher m_tabs = new GeneralDamageTabSwitcher();
        private DamageData m_data;
        private HitData.DamageType[] m_damageRows;

        /// <summary>
        /// The defaults every reset button on this tab writes back to - retained from whatever
        /// <see cref="DamageData"/> instance <see cref="Build"/> was first given. Every caller
        /// already constructs a fresh, never-persisted instance there purely to render the initial
        /// placeholder rows before <see cref="Populate"/> overwrites them with the live value, so
        /// that same instance doubles as the reset source for free - as long as the caller passes
        /// its *actual* type-specific defaults there (see DetonateForm, whose DetonateData.damageData
        /// field initializer tunes this away from DamageData's own bare defaults).
        /// </summary>
        private DamageData m_defaults;

        /// <summary>Y the last row ended at - lets the caller size a scroll container if needed.</summary>
        public float ContentBottomY { get; private set; }

        /// <summary>Builds the two tabs. Returns the layout of the General tab, for the form's own rows.</summary>
        public Step2RowLayout BuildTabs(GameObject parent)
        {
            m_tabs.Build(parent);
            return new Step2RowLayout(m_tabs.GeneralRoot, m_tabs.ContentTopY);
        }

        /// <summary>
        /// Builds this tab's rows, once the form has added its own to <paramref name="generalLayout"/> (from
        /// <see cref="BuildTabs"/>). <paramref name="damageRows"/> are the damage rows from top to bottom: one damage type,
        /// or two (e.g. <c>Chop | Pickaxe</c>) to put them side by side. Call again via <see cref="Populate"/> to resync
        /// from a (possibly different) DamageData instance.
        /// </summary>
        public void Build(Step2RowLayout generalLayout, DamageData damageData, params HitData.DamageType[] damageRows)
        {
            m_tabs.SetGeneralContentHeight(generalLayout.CurrentY);
            m_damageRows = damageRows;
            m_data = damageData;
            m_defaults = damageData;
            RebuildRows();
        }

        /// <summary>
        /// Re-reads every row from <paramref name="damageData"/> - safe to call repeatedly (e.g.
        /// every time step 2 is entered), mirroring the write-on-change/
        /// re-read-on-entry contract <c>RedeemWizard.PopulateStep3Fields</c> already uses. Shows the General
        /// tab: the forms are built once, so the tab last used for another redeem would still be open.
        /// </summary>
        public void Populate(DamageData damageData)
        {
            m_data = damageData;
            RebuildRows();
            m_tabs.ShowGeneral();
        }

        /// <summary>
        /// For the types whose redeem deals no damage without a damage block (SpawnAbilityNormalizer): that is
        /// what is shown then.
        /// </summary>
        public void Populate(SpawnAbilityData data)
        {
            data.damage ??= new DamageData();
            Populate(data.damage);
        }

        /// <inheritdoc cref="GeneralDamageTabSwitcher.SetDamageEnabled"/>
        public void SetDamageEnabled(bool enabled) => m_tabs.SetDamageEnabled(enabled);

        // Every damage type that has a field (see AddDamageField; only the ones a form uses), in the order two of them on
        // one row are shown, left to right.
        private static readonly HitData.DamageType[] s_fieldTypes =
        {
            HitData.DamageType.Blunt, HitData.DamageType.Slash, HitData.DamageType.Pierce,
            HitData.DamageType.Chop, HitData.DamageType.Pickaxe,
            HitData.DamageType.Fire, HitData.DamageType.Lightning,
        };

        private void AddDamageRow(Step2RowLayout layout, HitData.DamageType row)
        {
            HitData.DamageType[] types = Array.FindAll(s_fieldTypes, type => (row & type) != 0);

            if (types.Length == 2)
            {
                layout.PairRow(() => AddDamageField(layout, types[0]), () => AddDamageField(layout, types[1]));
                return;
            }

            foreach (HitData.DamageType type in types)
                AddDamageField(layout, type);
        }

        private void AddDamageField(Step2RowLayout layout, HitData.DamageType type)
        {
            switch (type)
            {
                case HitData.DamageType.Blunt:
                    layout.FloatRow("Blunt damage", null, m_data.blunt ?? 0f, v => m_data.blunt = v, m_defaults.blunt ?? 0f, min: 0f);
                    break;
                case HitData.DamageType.Slash:
                    layout.FloatRow("Slash damage", null, m_data.slash ?? 0f, v => m_data.slash = v, m_defaults.slash ?? 0f, min: 0f);
                    break;
                case HitData.DamageType.Pierce:
                    layout.FloatRow("Pierce damage", null, m_data.pierce ?? 0f, v => m_data.pierce = v, m_defaults.pierce ?? 0f, min: 0f);
                    break;
                case HitData.DamageType.Chop:
                    layout.FloatRow("Chop damage", "This damage is only applied to trees and structures.", m_data.chop ?? 0f, v => m_data.chop = v, m_defaults.chop ?? 0f, min: 0f);
                    break;
                case HitData.DamageType.Pickaxe:
                    layout.FloatRow("Pickaxe damage", "This damage is only applied to minable objects, like stone, ore etc. (StoneGolem too).", m_data.pickaxe ?? 0f, v => m_data.pickaxe = v, m_defaults.pickaxe ?? 0f, min: 0f);
                    break;
                case HitData.DamageType.Fire:
                    layout.FloatRow("Fire damage", null, m_data.fire ?? 0f, v => m_data.fire = v, m_defaults.fire ?? 0f, min: 0f);
                    break;
                case HitData.DamageType.Lightning:
                    layout.FloatRow("Lightning damage", null, m_data.lightning ?? 0f, v => m_data.lightning = v, m_defaults.lightning ?? 0f, min: 0f);
                    break;
            }
        }

        // DamageData keeps a percentage as a fraction (0.4); the field shows and takes 40. Rounded, so a float like 0.35
        // doesn't show as 34.99999.
        private static void AddPercentageRow(Step2RowLayout layout, string label, string description, float fraction, Action<float> onChanged, float defaultFraction)
        {
            layout.FloatRow(label, description, ToPercentage(fraction), v => onChanged(v / 100f), ToPercentage(defaultFraction), min: 0f);
        }

        private static float ToPercentage(float fraction) => (float)Math.Round(fraction * 100f, 2);

        // Full clear+rebuild rather than in-place reflow - needed because
        // basedOnMaxHealthAndArmor gates whether the row with the two percentages exists at all, and this
        // project's convention (see Step2RowLayout's consumers) is to rebuild a form's content on
        // any gating change rather than invent an in-place row-reflow mechanism. Safe to destroy
        // the toggle mid-callback since Unity's GameObject.Destroy is deferred to end of frame.
        private void RebuildRows()
        {
            GuiHelper.ClearContainer(m_tabs.DamageRoot);
            var layout = new Step2RowLayout(m_tabs.DamageRoot, m_tabs.ContentTopY);

            foreach (HitData.DamageType row in m_damageRows)
                AddDamageRow(layout, row);

            layout.ToggleRow(
                "Scale from the streamer's max health & armor",
                $"If enabled, the total damage is calculated from the streamer's max health and armor at the moment of spawning. The amounts above then only set the mix of damage types ({Emphasis.Of("Chop")}/{Emphasis.Of("Pickaxe")} still apply as typed).",
                m_data.basedOnMaxHealthAndArmor,
                v =>
                {
                    m_data.basedOnMaxHealthAndArmor = v;
                    RebuildRows();
                },
                m_defaults.basedOnMaxHealthAndArmor);

            if (m_data.basedOnMaxHealthAndArmor)
            {
                layout.PairRow(
                    () => AddPercentageRow(layout, "Armor percentage", "Percentage of the streamer's armor to use for damage calculation.", m_data.armorPercentage, v => m_data.armorPercentage = v, m_defaults.armorPercentage),
                    () => AddPercentageRow(layout, "Max health percentage", "Percentage of the streamer's max health to use for damage calculation.", m_data.maxHealthPercentage, v => m_data.maxHealthPercentage = v, m_defaults.maxHealthPercentage));
            }

            layout.PairRow(
                () => layout.ToggleRow("Damage bosses", null, m_data.damageBosses, v => m_data.damageBosses = v, m_defaults.damageBosses),
                () => layout.ToggleRow("Damage ships", null, m_data.damageShips, v => m_data.damageShips = v, m_defaults.damageShips));
            layout.ToggleRow("Damage structures", null, m_data.damageStructures, v => m_data.damageStructures = v, m_defaults.damageStructures);

            ContentBottomY = layout.CurrentY;
            m_tabs.SetDamageContentHeight(ContentBottomY);
        }
    }
}
