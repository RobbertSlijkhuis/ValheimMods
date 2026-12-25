
namespace WizshBoneTwitchIntegration.Models
{
    internal class TimeStopData : CloneableData
    {
        // The radius limits, in meters, used by the editor and by the zone itself (TwitchTimeStopZone, also for zones
        // saved with another radius). The owner of a creature inside the zone must have the zone loaded to freeze it (the
        // AI only runs there). The zone is a distant object; with the lowest simulation distance setting a radius up to
        // ~150 m is still loaded by that owner (ZDOMan.FindSectorObjects, ZNetScene.PointInsideActiveArea).
        public const float MinRadius = 1f;
        public const float MaxRadius = 50f;

        public float duration = 30f;

        public bool freezeEnemies = true;

        public bool freezePlayer = false;

        public bool freezeProjectiles = true;

        public float radius = 10f;

        public string announceMessage = "";

        public TimeStopData() { }
    }
}
