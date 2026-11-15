using BepInEx.Configuration;
using ModularMagic_Core.Models;

namespace ModularMagic_Core.Configs
{
    /// <summary>
    /// The config of the values of the runes of a staff mod: how much each level of a rune changes. The attack speed rune has one of two
    /// entries, depending on whether it speeds up the attack animation or lowers the burst interval of the attack.
    /// </summary>
    public class ImbuementConfig
    {
        public string sectionName = "Imbuement";
        public ConfigEntry<float> EitrCost;
        public ConfigEntry<float> ProjectileAccuracy;
        // Only bound for a mod with staffs whose attack animation the Attack Speed rune speeds up (ImbuementConfigOptions.attackSpeedAnimation)
        public ConfigEntry<float> AttackSpeedAnimation;
        // Only bound for a mod with staffs whose burst interval the Attack Speed rune lowers (ImbuementConfigOptions.attackSpeedBurst)
        public ConfigEntry<float> AttackSpeed;
        public ConfigEntry<float> ProjectileSpeed;
        public ConfigEntry<float> SecondaryAttackEitr;
        // Only bound for a mod with the Range rune (ImbuementConfigOptions.attackRange)
        public ConfigEntry<float> AttackRange;
        // Only bound for a mod with the Legion rune (ImbuementConfigOptions.summonLimit)
        public ConfigEntry<int> SummonLimit;

        private int entryCount = 100;

        public void GenerateConfig(ConfigFile config, ImbuementConfigOptions options)
        {
            sectionName = options.sectionName;

            EitrCost = config.Bind(new ConfigDefinition(sectionName, "Eitr Cost Rune"), options.eitrCost,
                new ConfigDescription("The amount of eitr that is reduced per level with the Eitr Cost rune", null,
                new ConfigurationManagerAttributes { IsAdminOnly = true, Order = HandleOrder() }));

            ProjectileAccuracy = config.Bind(new ConfigDefinition(sectionName, "Accuracy Rune"), 0.125f,
                new ConfigDescription("The amount of accuracy improvement per level of the Accuracy rune", null,
                new ConfigurationManagerAttributes { IsAdminOnly = true, Order = HandleOrder() }));

            if (options.attackSpeedAnimation)
            {
                AttackSpeedAnimation = config.Bind(new ConfigDefinition(sectionName, "Attack Speed Rune Animation Speed"), 0.05f,
                    new ConfigDescription("The part the attack animation of the normal attack is faster per level of the Attack Speed rune (0.05 is 5%, so level 4 is 20% faster). Only used when the staff does not have the Cone rune",
                    new AcceptableValueRange<float>(0f, 0.25f),
                    new ConfigurationManagerAttributes { IsAdminOnly = true, Order = HandleOrder() }));
            }

            if (options.attackSpeedBurst)
            {
                AttackSpeed = config.Bind(new ConfigDefinition(sectionName, "Attack Speed Rune"), 0.0125f,
                    new ConfigDescription("The amount of attack speed improvement per level of the Attack Speed rune", null,
                    new ConfigurationManagerAttributes { IsAdminOnly = true, Order = HandleOrder() }));
            }

            ProjectileSpeed = config.Bind(new ConfigDefinition(sectionName, "Projectile Speed Rune"), 1f,
                new ConfigDescription("The amount of projectile speed improvement per level of the Projectile Speed rune", null,
                new ConfigurationManagerAttributes { IsAdminOnly = true, Order = HandleOrder() }));

            SecondaryAttackEitr = config.Bind(new ConfigDefinition(sectionName, "Secondary Attack Rune Eitr Reduction"), 0.125f,
                new ConfigDescription($"The part of the secondary attack eitr cost that is saved per level above 1 with the {options.secondaryAttackRunes} runes (0.125 is 12.5%, so level 3 costs 75%)",
                new AcceptableValueRange<float>(0f, 0.5f),
                new ConfigurationManagerAttributes { IsAdminOnly = true, Order = HandleOrder() }));

            if (options.attackRange != null)
            {
                AttackRange = config.Bind(new ConfigDefinition(sectionName, "Range Rune"), (float)options.attackRange,
                    new ConfigDescription("The metres of reach the Range rune adds to the attack per level", new AcceptableValueRange<float>(0f, 5f),
                    new ConfigurationManagerAttributes { IsAdminOnly = true, Order = HandleOrder() }));
            }

            if (options.summonLimit != null)
            {
                SummonLimit = config.Bind(new ConfigDefinition(sectionName, "Legion Rune"), (int)options.summonLimit,
                    new ConfigDescription("The number of creatures the Legion rune adds to the summon limit per level", new AcceptableValueRange<int>(0, 5),
                    new ConfigurationManagerAttributes { IsAdminOnly = true, Order = HandleOrder() }));
            }
        }

        private int HandleOrder()
        {
            entryCount = entryCount - 1;
            return entryCount < 0 ? 0 : entryCount;
        }
    }
}
