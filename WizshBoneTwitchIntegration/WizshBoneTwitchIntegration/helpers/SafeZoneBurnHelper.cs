using UnityEngine;

namespace WizshBoneTwitchIntegration.Helpers
{
    // What the ward's burn does to a creature. When it burns, and on which game, is TwitchWardBurn's.
    internal static class SafeZoneBurnHelper
    {
        // A creature with full health dies in about this many ticks, one per second. One that regenerated some health
        // needs one more: the burn only ends when it is dead.
        private const int TicksToKill = 10;

        // Owner only. The generic damage type: resistances, armor and the game's scaling per nearby player skip it
        // (HitData.ApplyResistance, HitData.ApplyArmor, HitData.ApplyModifier).
        public static void DealTick(Character character)
        {
            HitData hit = new HitData();
            hit.m_damage.m_damage = Mathf.Ceil(character.GetMaxHealth() / TicksToKill);
            hit.m_point = character.GetTopPoint();
            hit.m_hitType = HitData.HitType.Burning;
            character.Damage(hit);
        }

        // The flames of the Burning_WBTI status effect, for this game only: every game shows its own. Without a ZNetView
        // they are harmless as a child, and go along when the creature is removed.
        // The flag is global: every ZNetView that wakes while it is set stays local, so it is set only for this one
        // Create call, and always cleared again.
        public static void ShowFlames(Character character)
        {
            ZNetView.m_forceDisableInit = true;
            try
            {
                WizshBoneTwitchIntegration.Instance.effects.Burning.m_startEffects.Create(
                    character.GetCenterPoint(), character.transform.rotation, character.transform, character.GetRadius() * 2f);
            }
            finally
            {
                ZNetView.m_forceDisableInit = false;
            }
        }
    }
}
