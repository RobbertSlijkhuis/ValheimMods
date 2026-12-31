using System;
using System.Collections;
using Jotunn.Managers;
using UnityEngine;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// The "!fireworks" chat command: a viewer launches a few of the game's own firework rockets around the streamer.
    /// Visual only, no redeem.
    /// </summary>
    internal static class FireworksChatHelper
    {
        // The pattern numbers, as typed after WBTIFireworks. "!fireworks" picks one of the first four at random.
        private const int RandomPattern = 1;
        private const int CrossPattern = 2;
        private const int SpiralPattern = 3;
        private const int FanPattern = 4;
        private const int YearPattern = 5;

        // The number of rockets a show gets when none is given.
        private const int RandomRockets = 12;
        private const int CrossRockets = 20;
        private const int SpiralRockets = 12;
        private const int FanRockets = 9;

        // The most rockets one show fires; a higher number gets this many.
        private const int MaxRockets = 20;

        // The largest size and longest flight of a show, both the game's own; a higher number gets this. With a much longer
        // flight the sound, and then the rocket, would be removed before the explosion (TimedDestruction, 8 and 20 seconds).
        private const float MaxSize = 1f;
        private const float MaxFlightSeconds = 3f;

        private const int MaxShowsAtOnce = 5;
        private const float MinDistance = 8f;
        private const float MaxDistance = 18f;

        // The size a show gets when none is given. It is the size of everything about a rocket: the rocket, its trail, the burst, the glow and the light. 1 is the game's own
        // size (a burst of some 38 m in radius), 0.5 is half of it. Doesn't change how high a rocket flies.
        private const float DefaultSize = 0.3f;

        // The flight time, in seconds, a show gets when none is given. The rocket explodes at the end of it, and the sound
        // follows. It decides the height (calculated from the prefab's particle settings):
        //   seconds           0.55   0.8   1    1.2   1.5   2    3 (the game's own)
        //   random, meters    10     20    30   41    59    90   157
        //   cross, meters     5      11    18   25    37    59   109
        private const float RandomFlightSeconds = 0.5f;
        private const float CrossFlightSeconds = 0.8f;
        private const float SpiralFlightSeconds = 0.7f;
        private const float FanFlightSeconds = 0.7f;

        // How much each rocket of the random pattern differs from that, so they don't all explode at the same height.
        private const float FlightVariation = 0.03f;

        // The cross (pattern 2): a pair crosses at about 80% of the flight, then explodes past the crossing. The tilt is
        // measured from straight up: a higher number is flatter.
        private const float CrossPairInterval = 0.3f;
        private const float CrossPairSpacing = 5f;
        private const float CrossTiltAngle = 60f;

        // How far left and right a pair launches with a flight of 1 second. A longer flight goes further sideways, by about
        // this power of its seconds, so the launch distance grows with it to keep the crossing at the same moment.
        private const float CrossSideDistance = 12.5f;
        private const float CrossSideDistancePower = 1.6f;

        // The spiral (pattern 3): one rocket after another in a circle around the streamer, a full round every 360 / step
        // rockets. Each one leans the way the circle turns, so it looks like a spinning wheel.
        private const float SpiralDistance = 12f;
        private const float SpiralStepAngle = 30f;
        private const float SpiralTiltAngle = 25f;
        private const float SpiralInterval = 0.12f;

        // The fan (pattern 4): a row in front of the streamer that launches at once, from upright in the middle to leaning
        // outward at both ends.
        private const float FanDistance = 15f;
        private const float FanSpacing = 1.5f;
        private const float FanTiltAngle = 55f;

        // How long a fan counts as a running show (MaxShowsAtOnce): it launches at once, so without this it would never count.
        // About until its sparks are gone.
        private const float FanShowSeconds = 7f;

        // The year (pattern 5): digits made of dots in front of the streamer, one rocket per dot, that all explode at the same
        // moment. The size is that of a dot (a burst of some 2 m in radius), the flight is that of the bottom row.
        private const float YearSize = 0.05f;
        private const float YearFlightSeconds = 0.55f;
        private const float YearMaxFlightSeconds = 2.5f;

        // The number is launched this many times in the same spot, so it stays up longer. The sparks of a burst live 3 to 6
        // seconds and fade after 45% of that, so most still shine when the next burst comes. Longer than a launch, from top to bottom row.
        private const int YearSalvos = 4;
        private const float YearSalvoInterval = 1.5f;

        private const float YearDistance = 50f;
        private const float YearDotSpacing = 4f;
        private const string YearRocketPrefab = "vfx_Firework_Rocket_Yellow";

        // From the top row to the bottom one, as the streamer sees it.
        private static readonly string[] YearDots =
        {
            "### ### ### ###",
            "  # # #   #   #",
            "### # # ###   #",
            "#   # # #     #",
            "### ### ###   #",
        };

        // How high a rocket that goes straight up explodes, in meters, per flight time in seconds.
        private static readonly float[] FlightTimes = { 0.4f, 0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 1f, 1.1f, 1.2f, 1.3f, 1.5f, 1.75f, 2f, 2.5f, 3f };
        private static readonly float[] FlightHeights = { 5.1f, 8f, 11.5f, 15.4f, 19.8f, 24.6f, 29.7f, 35f, 40.7f, 46.4f, 58.5f, 74.2f, 90.4f, 123.5f, 157.3f };

        // The launch and explosion sounds the campfire plays with each rocket.
        private const string SoundPrefab = "sfx_firework_explode";

        // The rockets a campfire launches (Fireplace.m_fireworkItemList), one per color.
        private static readonly string[] RocketPrefabs =
        {
            "vfx_Firework_Rocket",
            "vfx_Firework_Rocket_Blue",
            "vfx_Firework_Rocket_Cyan",
            "vfx_Firework_Rocket_Green",
            "vfx_Firework_Rocket_Purple",
            "vfx_Firework_Rocket_Red",
            "vfx_Firework_Rocket_Yellow",
        };

        private static readonly ChatCooldown Cooldown = new ChatCooldown(10f);

        private static int s_runningShows;

        /// <summary>
        /// Whether viewers can use "!fireworks" (WBTIToggleFireworks). Off, the command does nothing and gets no reply. Not
        /// saved: off again after a restart of the game.
        /// </summary>
        public static bool ChatEnabled { get; set; }

        /// <summary>Whether the chat message is "!fireworks", or "!firework" or the short "!fw".</summary>
        public static bool IsCommand(string chatMessage)
        {
            string trimmed = chatMessage.Trim();

            return trimmed.Equals("!fireworks", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("!firework", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("!fw", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>One of the patterns 1 to 4, at random. The year (5) is only launched by its number.</summary>
        public static int PickPattern()
        {
            return UnityEngine.Random.Range(RandomPattern, FanPattern + 1);
        }

        /// <summary>Reads a pattern number. False when it isn't one of the patterns.</summary>
        public static bool TryParsePattern(string text, out int pattern)
        {
            return int.TryParse(text, out pattern) && pattern >= RandomPattern && pattern <= YearPattern;
        }

        /// <summary>
        /// Starts a show with a random pattern for the viewer (their Twitch ID and login). Ignored without a reply when the command is off, the streamer isn't in a
        /// world, enough shows are running, or the viewer is on cooldown. <paramref name="now"/> is Time.realtimeSinceStartup.
        /// </summary>
        public static void Launch(string userId, string userName, float now)
        {
            if (!ChatEnabled || Player.m_localPlayer == null || s_runningShows >= MaxShowsAtOnce)
                return;

            if (!Cooldown.TryUse(string.IsNullOrEmpty(userId) ? userName : userId, now))
                return;

            StartShow(PickPattern());
        }

        /// <summary>
        /// Starts a show around the streamer, whatever the cooldown and the number of running shows. <paramref name="size"/>
        /// (above 0) scales everything about the rockets, see <see cref="DefaultSize"/>. <paramref name="flightSeconds"/>
        /// (above 0) decides how high they explode, <paramref name="rockets"/> how many there are: more rockets make the random
        /// pattern and the spiral last longer, give the cross more rows, further away, and make the fan wider and fuller. At most <see cref="MaxRockets"/>. The year always has 4 salvos of
        /// one rocket per dot. Size and flight at most
        /// <see cref="MaxSize"/> and <see cref="MaxFlightSeconds"/>. Null: the pattern's own value.
        /// </summary>
        public static void StartShow(int pattern, int? rockets = null, float? size = null, float? flightSeconds = null)
        {
            if (rockets > MaxRockets)
                rockets = MaxRockets;

            if (size.HasValue)
                size = Mathf.Min(size.Value, MaxSize);

            if (flightSeconds.HasValue)
                flightSeconds = Mathf.Min(flightSeconds.Value, MaxFlightSeconds);

            WizshBoneTwitchIntegration.Instance.StartCoroutine(Show(pattern, size, flightSeconds, rockets));
        }

        private static IEnumerator Show(int pattern, float? size, float? flightSeconds, int? rockets)
        {
            s_runningShows++;

            try
            {
                IEnumerator show = GetShow(pattern, size, flightSeconds, rockets);

                // Stepped here instead of yielded as a whole, so an error in it still reaches the finally.
                while (show.MoveNext())
                    yield return show.Current;
            }
            finally
            {
                s_runningShows--;
            }
        }

        private static IEnumerator GetShow(int pattern, float? size, float? flightSeconds, int? rockets)
        {
            switch (pattern)
            {
                case CrossPattern: return ShowCross(size ?? DefaultSize, flightSeconds ?? CrossFlightSeconds, rockets ?? CrossRockets);
                case SpiralPattern: return ShowSpiral(size ?? DefaultSize, flightSeconds ?? SpiralFlightSeconds, rockets ?? SpiralRockets);
                case FanPattern: return ShowFan(size ?? DefaultSize, flightSeconds ?? FanFlightSeconds, rockets ?? FanRockets);
                case YearPattern: return ShowYear(size ?? YearSize, flightSeconds ?? YearFlightSeconds);
                default: return ShowRandom(size ?? DefaultSize, flightSeconds ?? RandomFlightSeconds, rockets ?? RandomRockets);
            }
        }

        // Pattern 1: rockets one by one, at random spots around the streamer.
        private static IEnumerator ShowRandom(float size, float flightSeconds, int rockets)
        {
            for (int i = 0; i < rockets; i++)
            {
                Player player = Player.m_localPlayer;

                // Logged out, or dead and not respawned yet.
                if (player == null)
                    yield break;

                Vector3 center = player.transform.position;
                float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                float distance = UnityEngine.Random.Range(MinDistance, MaxDistance);
                Vector3 position = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
                position.y = GetLaunchHeight(player, position);

                // Slightly tilted, like the campfire does (Fireplace.m_fireworksMaxRandomAngle, 5 degrees).
                Quaternion rotation = Quaternion.Euler(UnityEngine.Random.Range(-5f, 5f), 0f, UnityEngine.Random.Range(-5f, 5f));

                LaunchRocket(position, rotation, flightSeconds * UnityEngine.Random.Range(1f - FlightVariation, 1f + FlightVariation), size);

                yield return new WaitForSeconds(UnityEngine.Random.Range(0.3f, 0.9f));
            }
        }

        // Pattern 2: pairs of rockets, one left and one right of the streamer, that fly inward, cross and explode on the
        // other side. The nearest pair goes first. The place and direction are those at the start of the show.
        private static IEnumerator ShowCross(float size, float flightSeconds, int rockets)
        {
            if (Player.m_localPlayer == null)
                yield break;

            Vector3 center = Player.m_localPlayer.transform.position;
            Vector3 forward = GetLookDirection(Player.m_localPlayer);
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            float sideDistance = CrossSideDistance * Mathf.Pow(flightSeconds, CrossSideDistancePower);
            // Two rockets per row; an odd number is rounded up to a full row.
            int rows = (rockets + 1) / 2;

            for (int i = 0; i < rows; i++)
            {
                Player player = Player.m_localPlayer;

                if (player == null)
                    yield break;

                Vector3 middle = center + forward * CrossPairSpacing * (i + 1);
                Vector3 leftPosition = middle - right * sideDistance;
                Vector3 rightPosition = middle + right * sideDistance;

                // The same height for both, so they also cross on a slope.
                float height = Mathf.Max(GetLaunchHeight(player, leftPosition), GetLaunchHeight(player, rightPosition));
                leftPosition.y = height;
                rightPosition.y = height;

                LaunchRocket(leftPosition, Lean(right, CrossTiltAngle), flightSeconds, size);
                LaunchRocket(rightPosition, Lean(right, -CrossTiltAngle), flightSeconds, size);

                yield return new WaitForSeconds(CrossPairInterval);
            }
        }

        // Pattern 3. The place and the starting direction are those at the start of the show.
        private static IEnumerator ShowSpiral(float size, float flightSeconds, int rockets)
        {
            if (Player.m_localPlayer == null)
                yield break;

            Vector3 center = Player.m_localPlayer.transform.position;
            Vector3 forward = GetLookDirection(Player.m_localPlayer);

            for (int i = 0; i < rockets; i++)
            {
                Player player = Player.m_localPlayer;

                if (player == null)
                    yield break;

                Vector3 outward = Quaternion.AngleAxis(SpiralStepAngle * i, Vector3.up) * forward;
                Vector3 position = center + outward * SpiralDistance;
                position.y = GetLaunchHeight(player, position);

                // To the next rocket's spot.
                Vector3 turning = Vector3.Cross(Vector3.up, outward);

                LaunchRocket(position, Lean(turning, SpiralTiltAngle), flightSeconds, size);

                yield return new WaitForSeconds(SpiralInterval);
            }
        }

        // Pattern 4. All rockets at once.
        private static IEnumerator ShowFan(float size, float flightSeconds, int rockets)
        {
            Player player = Player.m_localPlayer;

            if (player == null)
                yield break;

            Vector3 forward = GetLookDirection(player);
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Vector3 middle = player.transform.position + forward * FanDistance;

            for (int i = 0; i < rockets; i++)
            {
                // From -1 (left end) to 1 (right end); a single rocket goes straight up.
                float side = rockets > 1 ? 2f * i / (rockets - 1) - 1f : 0f;

                Vector3 position = middle + right * side * FanSpacing * (rockets - 1) / 2f;
                position.y = GetLaunchHeight(player, position);

                LaunchRocket(position, Lean(right, FanTiltAngle * side), flightSeconds, size);
            }

            yield return new WaitForSeconds(FanShowSeconds);
        }

        // Pattern 5. In each salvo the top row flies longest, so it goes first and the lower rows follow.
        private static IEnumerator ShowYear(float size, float flightSeconds)
        {
            Player player = Player.m_localPlayer;

            if (player == null)
                yield break;

            int columns = YearDots[0].Length;
            Vector3 forward = GetLookDirection(player);
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Vector3 left = player.transform.position + forward * YearDistance - right * YearDotSpacing * (columns - 1) / 2f;

            // The same launch height everywhere, so the digits are level on a slope.
            // The terrain only: a tower or a rock under one dot would lift the whole number. Rockets fly through both.
            float launchHeight = player.transform.position.y;

            for (int column = 0; column < columns; column++)
            {
                if (ZoneSystem.instance.GetGroundHeight(left + right * YearDotSpacing * column, out float ground))
                    launchHeight = Mathf.Max(launchHeight, ground);
            }

            left.y = launchHeight;

            float bottomHeight = Interpolate(FlightTimes, FlightHeights, Mathf.Min(flightSeconds, YearMaxFlightSeconds));
            float topFlight = Interpolate(FlightHeights, FlightTimes, bottomHeight + YearDotSpacing * (YearDots.Length - 1));
            float previousLaunch = 0f;

            for (int salvo = 0; salvo < YearSalvos; salvo++)
            {
                for (int row = 0; row < YearDots.Length; row++)
                {
                    float height = bottomHeight + YearDotSpacing * (YearDots.Length - 1 - row);
                    float flight = Interpolate(FlightHeights, FlightTimes, height);

                    // Seconds since the start of the show.
                    float launch = salvo * YearSalvoInterval + topFlight - flight;

                    if (launch > previousLaunch)
                        yield return new WaitForSeconds(launch - previousLaunch);

                    // Logged out while waiting.
                    if (Player.m_localPlayer == null)
                        yield break;

                    previousLaunch = launch;

                    for (int column = 0; column < columns; column++)
                    {
                        if (YearDots[row][column] != '#')
                            continue;

                        // The first salvo has one sound per digit, in the middle of its top row, the others one in all: a sound
                        // for every dot is too loud.
                        bool sound = row == 0 && (salvo == 0 ? column % 4 == 1 : column == 5);

                        LaunchRocket(left + right * YearDotSpacing * column, Quaternion.identity, flight, size, YearRocketPrefab, sound);
                    }
                }
            }
        }

        // The y that goes with x on the line through these points; past either end, that end's y.
        private static float Interpolate(float[] xs, float[] ys, float x)
        {
            for (int i = 1; i < xs.Length; i++)
            {
                if (x <= xs[i])
                    return Mathf.Lerp(ys[i - 1], ys[i], Mathf.InverseLerp(xs[i - 1], xs[i], x));
            }

            return ys[ys.Length - 1];
        }

        // The direction the player looks in, level with the ground.
        private static Vector3 GetLookDirection(Player player)
        {
            Vector3 forward = Vector3.ProjectOnPlane(player.GetLookDir(), Vector3.up);

            // Looking straight up or down.
            if (forward.sqrMagnitude < 0.01f)
                forward = player.transform.forward;

            return forward.normalized;
        }

        // The rotation of a rocket that leans this many degrees from upright to the (level) direction; negative: away from it.
        private static Quaternion Lean(Vector3 direction, float angle)
        {
            float radians = angle * Mathf.Deg2Rad;

            return Quaternion.FromToRotation(Vector3.up, Vector3.up * Mathf.Cos(radians) + direction * Mathf.Sin(radians));
        }

        // The ground there, but never below the player, so rockets don't start under water while sailing.
        private static float GetLaunchHeight(Player player, Vector3 position)
        {
            float playerHeight = player.transform.position.y;

            return TransformHelper.TryGetGroundHeight(position, playerHeight, player.InInterior(), out float height)
                ? Mathf.Max(height, playerHeight)
                : playerHeight;
        }

        private static void LaunchRocket(Vector3 position, Quaternion rotation, float flightSeconds, float size, string prefabName = null, bool sound = true)
        {
            prefabName ??= RocketPrefabs[UnityEngine.Random.Range(0, RocketPrefabs.Length)];
            GameObject prefab = PrefabManager.Instance.GetPrefab(prefabName);

            if (prefab == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not find firework prefab '{prefabName}'");
                return;
            }

            SetUpRocket(ZNetViewHelper.Instantiate(prefab, position, rotation), flightSeconds, size);

            if (sound)
                PlaySound(position, flightSeconds);
        }

        // Both changes need the rocket's particle systems stopped, before their first particle. Only on this game: other
        // players see the normal, high and full-size flight.
        private static void SetUpRocket(GameObject rocket, float flightSeconds, float size)
        {
            ParticleSystem flight = rocket.GetComponent<ParticleSystem>();

            if (flight == null)
                return;

            flight.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            // The rocket is the one particle of the root system, and explodes when that particle dies.
            ParticleSystem.MainModule main = flight.main;
            main.startLifetime = flightSeconds;
            main.startSize = Scale(main.startSize, size);

            foreach (ParticleSystem part in rocket.GetComponentsInChildren<ParticleSystem>())
            {
                if (part != flight)
                    ScalePart(part, size);
            }

            flight.Play(true);
        }

        // The rocket's trail, burst or glow. The parts ignore the scale of their parents, so each one is scaled through its
        // own values. Speed and gravity go down and drag goes up by the same factor: together that scales the distance the
        // sparks travel, without changing how long it takes.
        private static void ScalePart(ParticleSystem part, float size)
        {
            ParticleSystem.MainModule main = part.main;
            main.startSize = Scale(main.startSize, size);
            main.startSpeed = Scale(main.startSpeed, size);
            main.gravityModifier = Scale(main.gravityModifier, size);

            ParticleSystem.LimitVelocityOverLifetimeModule limitVelocity = part.limitVelocityOverLifetime;
            if (limitVelocity.enabled)
                limitVelocity.drag = Scale(limitVelocity.drag, 1f / size);

            ParticleSystem.NoiseModule noise = part.noise;
            if (noise.enabled)
                noise.strength = Scale(noise.strength, size);

            ParticleSystem.TrailModule trails = part.trails;
            if (trails.enabled)
                trails.widthOverTrail = Scale(trails.widthOverTrail, size);

            ParticleSystem.LightsModule lights = part.lights;
            if (lights.enabled)
            {
                lights.range = Scale(lights.range, size);
                lights.intensity = Scale(lights.intensity, size);
            }
        }

        // Every mode of the curve: a constant, two constants or a curve.
        private static ParticleSystem.MinMaxCurve Scale(ParticleSystem.MinMaxCurve curve, float factor)
        {
            curve.constantMin *= factor;
            curve.constantMax *= factor;
            curve.curveMultiplier *= factor;
            return curve;
        }

        private static void PlaySound(Vector3 position, float flightSeconds)
        {
            GameObject prefab = PrefabManager.Instance.GetPrefab(SoundPrefab);

            if (prefab == null)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not find firework sound '{SoundPrefab}'");
                return;
            }

            GameObject sound = ZNetViewHelper.Instantiate(prefab, position, Quaternion.identity);

            foreach (ZSFX sfx in sound.GetComponentsInChildren<ZSFX>())
            {
                // The launch sound has no delay. The explosion waits 3 seconds, the normal flight: played by hand instead.
                if (sfx.m_minDelay <= 0f)
                    continue;

                sfx.m_playOnAwake = false;
                WizshBoneTwitchIntegration.Instance.StartCoroutine(PlayDelayed(sfx, flightSeconds));
            }
        }

        private static IEnumerator PlayDelayed(ZSFX sfx, float seconds)
        {
            yield return new WaitForSeconds(seconds);

            // Gone when the player logged out meanwhile.
            if (sfx != null)
                sfx.Play();
        }
    }
}
