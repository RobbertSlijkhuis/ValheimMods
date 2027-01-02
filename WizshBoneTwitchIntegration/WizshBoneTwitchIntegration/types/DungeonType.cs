namespace WizshBoneTwitchIntegration.Types
{
    /// <summary>
    /// The prefab names of the game's locations that have a dungeon. Not the environment names: the burial
    /// chambers and the troll, bear and morgen caves all share the environment "Crypt".
    /// </summary>
    internal class DungeonType
    {
        // BLACK FOREST
        public const string BearCave = "BearCave";
        public const string BurialChamber1 = "Crypt2";
        public const string BurialChamber2 = "Crypt3";
        public const string BurialChamber3 = "Crypt4";
        public const string SmoulderingTomb = "Hildir_crypt";
        public const string TrollCave = "TrollCave02";

        // SWAMP
        public const string SunkenCrypt = "SunkenCrypt4";

        // MOUNTAIN
        public const string FrostCave = "MountainCave02";
        public const string HowlingCavern = "Hildir_cave";

        // MISTLANDS
        public const string InfestedMine1 = "Mistlands_DvergrTownEntrance1";
        public const string InfestedMine2 = "Mistlands_DvergrTownEntrance2";
        public const string Queen = "Mistlands_DvergrBossEntrance1";

        // ASHLANDS
        public const string MorgenCave1 = "MorgenHole1";
        public const string MorgenCave2 = "MorgenHole2";
        public const string MorgenCave3 = "MorgenHole3";
        public const string PlaceOfMystery = "PlaceofMystery3";

        // DEEP NORTH
        public const string DeepNorthBossRoom = "DN_Bossroom";
        public const string Morkhalla = "MorkBorg";
        public const string TheHollow1 = "TheHole01";
        public const string TheHollow2 = "TheDarkestHole";
    }
}
