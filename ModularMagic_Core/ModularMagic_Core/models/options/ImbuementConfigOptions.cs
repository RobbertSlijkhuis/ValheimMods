namespace ModularMagic_Core.Models
{
    /// <summary>
    /// The options of the config of the rune values of a staff mod, see ImbuementConfig.
    /// </summary>
    public class ImbuementConfigOptions
    {
        public string sectionName = "Imbuement";

        // The default of the eitr the Eitr Cost rune saves per level. A staff uses a little eitr per attack, a weapon with a higher cost
        // (the charging hit of a scythe) gives a higher default
        public float eitrCost = 0.25f;

        // Which Attack Speed entries are bound. The rune speeds up the attack animation of a staff that fires one projectile per attack (Fire,
        // Lightning, the Forest Flinger, the scythes, see AttackSpeedHelper), and lowers the burst interval of a staff that fires bursts (Ice,
        // Earth 1-3). A mod binds the entry of every kind of staff it has, StaffDefinition.AddStaff reports a missing one
        public bool attackSpeedAnimation = false;
        public bool attackSpeedBurst = true;

        // The runes that give a secondary attack, for the description of the eitr reduction entry (for example "Nova and Rain")
        public string secondaryAttackRunes = "Nova and Rain";

        // The default of the metres of reach the Range rune adds per level, null for a mod without the Range rune (no entry is bound)
        public float? attackRange = null;

        // The default of the creatures the Legion rune adds to the summon limit per level, null for a mod without the Legion rune
        public int? summonLimit = null;
    }
}
