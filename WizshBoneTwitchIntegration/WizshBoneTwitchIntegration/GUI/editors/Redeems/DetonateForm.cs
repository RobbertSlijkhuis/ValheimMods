using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Step-2 form for Detonate. Only Announcement + Radius/Damage terrain (paired) and the Damage tab are shown for
    /// now - Type and Values are hidden entirely, which is safe to do with zero forcing code since
    /// <see cref="DetonateData"/>'s own class defaults already are <c>type = Fish</c> and
    /// <c>values = ["Fish"]</c>; with no UI left that can change <c>type</c> away from Fish, those
    /// defaults hold forever.
    /// </summary>
    internal class DetonateForm : IRedeemStep2Form, IAppliesDefaultsOnSelect
    {
        private const string DefaultAnnounceMessage = "{{user}} made things a bit more explosive!";
        private const float DefaultRadius = 40f;
        private const bool DefaultDamageTerrain = false;

        private RedeemData m_working;
        private readonly DamageTabForm m_damageTab = new DamageTabForm();

        private InputField m_announceMessage;
        private Toggle m_damageTerrain;
        private InputField m_radius;

        public void Build(GameObject parent)
        {
            Step2RowLayout layout = m_damageTab.BuildTabs(parent);

            m_announceMessage = layout.TextRow("Announcement message", $"Shown on screen when triggered. {Emphasis.Of("{{user}}")} is replaced with the redeemer's name.",
                "", "Optional announcement", v => m_working.detonateData.announceMessage = v, defaultValue: DefaultAnnounceMessage);
            layout.PairRow(
                () => m_radius = layout.FloatRow("Radius", "How far around the target to search for objects to detonate, in meters.",
                    DefaultRadius, v => m_working.detonateData.radius = v, defaultValue: DefaultRadius),
                () => m_damageTerrain = layout.ToggleRow("Damage terrain", "Whether the explosion is allowed to dig/scorch terrain. Disabling avoids the heightmap edit, which helps performance on large detonations.",
                    DefaultDamageTerrain, v => m_working.detonateData.damageTerrain = v, defaultValue: DefaultDamageTerrain));

            m_damageTab.Build(layout, CreateDefaultDamage(),
                HitData.DamageType.Blunt | HitData.DamageType.Fire, HitData.DamageType.Chop | HitData.DamageType.Pickaxe);
        }

        public void Populate(RedeemData working)
        {
            m_working = working;
            DetonateData data = working.detonateData;

            m_announceMessage.text = data.announceMessage ?? "";
            m_radius.text = data.radius.ToString("G");
            m_damageTerrain.isOn = data.damageTerrain;

            data.damageData ??= CreateDefaultDamage();
            m_damageTab.Populate(data.damageData);
        }

        // For a new redeem and for the reset buttons of the Damage tab: DetonateData's own, not the bare DamageData ones.
        private static DamageData CreateDefaultDamage()
        {
            return new DetonateData().damageData;
        }

        public void ApplyDefaults(RedeemData working)
        {
            working.detonateData.announceMessage = DefaultAnnounceMessage;
            working.detonateData.radius = DefaultRadius;
            working.detonateData.damageTerrain = DefaultDamageTerrain;
            working.detonateData.damageData = CreateDefaultDamage();
        }
    }
}
