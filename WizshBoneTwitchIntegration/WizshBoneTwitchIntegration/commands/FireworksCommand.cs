using Jotunn.Entities;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class FireworksCommand : ConsoleCommand
    {
        public override string Name => "WBTIFireworks";
        public override string Help => "Launches the \"!fireworks\" show around you, without Twitch and without the per-viewer cooldown. Usage: WBTIFireworks [pattern] [rockets] [size] [flight seconds]. Pattern: 1 = random spots around you, 2 = crossing pairs, 3 = spiral around you, 4 = fan in front of you, 5 = 2027, default a random one of 1 to 4. Rockets: at most 20, default 12, 20 (10 rows), 12 (a full circle) and 9 for patterns 1 to 4; 5 always has 4 salvos of 41. Size: at most 1 (the game's own size), default 0.3, and 0.05 for pattern 5. Flight: longer is higher, at most 3 (the game's own), default 0.5, 0.8, 0.7 and 0.7 for patterns 1 to 4, 0.55 for pattern 5 (its bottom row).";

        public override void Run(string[] args)
        {
            if (Player.m_localPlayer == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] No local player, cannot launch fireworks.");
                return;
            }

            int pattern = FireworksChatHelper.PickPattern();

            if (args.Length > 0 && !FireworksChatHelper.TryParsePattern(args[0], out pattern))
            {
                Jotunn.Logger.LogWarning($"[WBTI] There is no fireworks pattern '{args[0]}'.");
                return;
            }

            int? rockets = null;

            if (args.Length > 1)
            {
                if (!int.TryParse(args[1], out int parsedRockets) || parsedRockets <= 0)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] '{args[1]}' is not a number of rockets, use a whole number above 0.");
                    return;
                }

                rockets = parsedRockets;
            }

            float? size = null;

            if (args.Length > 2)
            {
                if (!NumberHelper.TryParseFloat(args[2], out float parsedSize) || parsedSize <= 0f)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] '{args[2]}' is not a fireworks size, use a number above 0.");
                    return;
                }

                size = parsedSize;
            }

            float? flightSeconds = null;

            if (args.Length > 3)
            {
                if (!NumberHelper.TryParseFloat(args[3], out float parsedSeconds) || parsedSeconds <= 0f)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] '{args[3]}' is not a flight time, use a number of seconds above 0.");
                    return;
                }

                flightSeconds = parsedSeconds;
            }

            FireworksChatHelper.StartShow(pattern, rockets, size, flightSeconds);
        }
    }
}
