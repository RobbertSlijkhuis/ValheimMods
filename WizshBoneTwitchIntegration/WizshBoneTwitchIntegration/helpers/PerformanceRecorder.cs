using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Harmony;
using static System.FormattableString;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// Calls to and time spent in one method, or in one of the game's update lists. Includes everything the method calls,
    /// our own patches on it too. A method that ends up in itself again only counts the outer call's time.
    /// </summary>
    internal class PerformanceProbe
    {
        public readonly string Name;
        public readonly bool IsList;

        // The size of the list at its last run. Only for a list.
        public int Instances;

        public long RowCalls;
        public long RowTicks;
        public long TotalCalls;
        public long TotalTicks;

        private int m_depth;
        private long m_start;

        public PerformanceProbe(string name, bool isList = false)
        {
            Name = name;
            IsList = isList;
        }

        public void Enter()
        {
            RowCalls++;

            if (m_depth++ == 0)
                m_start = Stopwatch.GetTimestamp();
        }

        public void Exit()
        {
            if (m_depth > 0 && --m_depth == 0)
                RowTicks += Stopwatch.GetTimestamp() - m_start;
        }

        public void EndRow()
        {
            TotalCalls += RowCalls;
            TotalTicks += RowTicks;
            RowCalls = 0;
            RowTicks = 0;
        }

        public void Reset()
        {
            RowCalls = RowTicks = TotalCalls = TotalTicks = 0;
            Instances = 0;
            m_depth = 0;
        }
    }

    /// <summary>
    /// Records where the time of each frame goes, from F6 to F7 (PerformanceRecorderInput), whatever happens in between.
    /// Writes one block per second to a text file in the config folder's "recordings", and a summary at the end. Unity's own
    /// steps come from <see cref="PlayerLoopTimer"/>, single methods from PerformanceRecorderPatchesWBTI.
    /// </summary>
    internal static class PerformanceRecorder
    {
        public static readonly PerformanceProbe TriggerDamage = new PerformanceProbe("Aoe.CauseTriggerDamage");
        public static readonly PerformanceProbe Impact = new PerformanceProbe("ImpactEffect.OnCollisionEnter");
        public static readonly PerformanceProbe Effects = new PerformanceProbe("EffectList.Create");
        public static readonly PerformanceProbe Fragments = new PerformanceProbe("Destructible.CreateFragments");
        public static readonly PerformanceProbe DoorState = new PerformanceProbe("Door.UpdateState");
        public static readonly PerformanceProbe Wear = new PerformanceProbe("WearNTearUpdater.UpdateWearNTear");
        public static readonly PerformanceProbe Support = new PerformanceProbe("WearNTear.UpdateSupport");
        public static readonly PerformanceProbe SendZdos = new PerformanceProbe("ZDOMan.SendZDOToPeers2");
        public static readonly PerformanceProbe LoadObjects = new PerformanceProbe("ZNetScene.CreateDestroyObjects");
        public static readonly PerformanceProbe Spawn = new PerformanceProbe("ZNetViewHelper.Instantiate");
        public static readonly PerformanceProbe WindmillUpdate = new PerformanceProbe("TwitchWindmillPersistentData.LateUpdate");
        public static readonly PerformanceProbe TimerTick = new PerformanceProbe("TwitchPersistentDestruction.Tick");

        private static readonly PerformanceProbe[] s_methodProbes =
        {
            TriggerDamage, Impact, Effects, Fragments, DoorState, Wear, Support, SendZdos, LoadObjects, Spawn, WindmillUpdate, TimerTick,
        };

        // The game's update lists, by the name the game gives them.
        private static readonly Dictionary<string, PerformanceProbe> s_listProbes = new Dictionary<string, PerformanceProbe>();

        private class RecordedSecond
        {
            public int Second;
            public double AverageMs;
            public double WorstMs;
            public string WorstStep;
            public string Objects;
        }

        // Adding the patches causes a hitch, which shouldn't end up in the recording.
        private const float WarmUpSeconds = 2f;

        private const int WorstSecondsShown = 10;
        private const int LargestStepsShown = 5;

        private static readonly HarmonyLib.Harmony s_harmony = new HarmonyLib.Harmony(WizshBoneTwitchIntegration.PluginGUID + ".PerformanceRecorder");

        private static StreamWriter s_writer;
        private static string s_path;
        private static bool s_light;
        private static bool s_measuring;
        private static long s_measureFrom;

        private static readonly List<double> s_frameTimes = new List<double>();
        private static readonly List<RecordedSecond> s_seconds = new List<RecordedSecond>();

        private static long s_frameStart;
        private static long s_rowStart;
        private static int s_rowFrames;
        private static double s_rowMs;
        private static double s_rowWorstMs;
        private static string s_rowWorstStep;
        private static int s_rowCollections;

        // What writing the previous second took, the counting of the objects included.
        private static double s_recorderMs;

        // Graphics card timing, only when the game was built with it.
        private static bool s_hasFrameTiming;
        private static readonly FrameTiming[] s_frameTiming = new FrameTiming[1];
        private static double s_rowGpuMs;
        private static int s_rowGpuFrames;

        public static bool IsRecording => s_writer != null;

        public static PerformanceProbe ListProbe(string profileScope)
        {
            if (!s_listProbes.TryGetValue(profileScope, out PerformanceProbe probe))
            {
                probe = new PerformanceProbe(profileScope, isList: true);
                s_listProbes[profileScope] = probe;
            }

            return probe;
        }

        private static IEnumerable<PerformanceProbe> AllProbes => s_methodProbes.Concat(s_listProbes.Values);

        // ── start and stop ───────────────────────────────────────────────────

        public static void Start(bool light)
        {
            if (IsRecording)
            {
                Tell("Already recording");
                return;
            }

            if (ZNetScene.instance == null || Player.m_localPlayer == null)
            {
                Jotunn.Logger.LogWarning("[WBTI] A performance recording can only start in a world.");
                return;
            }

            try
            {
                s_light = light;
                s_measuring = false;
                s_frameTimes.Clear();
                s_seconds.Clear();
                s_listProbes.Clear();
                s_hasFrameTiming = FrameTimingManager.IsFeatureEnabled();
                s_recorderMs = 0;

                string folder = Path.Combine(ConfigPathHelper.GetEffectiveRoot(), "recordings");
                Directory.CreateDirectory(folder);
                s_path = Path.Combine(folder, Invariant($"{DateTime.Now:yyyy-MM-dd HH.mm.ss}.txt"));

                // Written through every second, so a crash or freeze keeps what was recorded before it.
                s_writer = new StreamWriter(s_path, append: false, new UTF8Encoding(false)) { AutoFlush = false };
                WriteHeader();

                if (!light)
                    AddPatches();

                PlayerLoopTimer.Install();
                s_measureFrom = Stopwatch.GetTimestamp() + (long)(WarmUpSeconds * Stopwatch.Frequency);
                Tell(light ? "Recording performance (light)" : "Recording performance");
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Could not start the performance recording: " + e);
                Close();
            }
        }

        public static void Stop(string reason)
        {
            if (!IsRecording)
            {
                Tell("Not recording");
                return;
            }

            try
            {
                if (s_measuring && s_rowFrames > 0)
                    WriteSecond();

                WriteSummary(reason);
                Tell("Performance recording saved");
                Jotunn.Logger.LogWarning($"[WBTI] Performance recording saved to '{s_path}'");
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Could not finish the performance recording: " + e);
            }
            finally
            {
                Close();
            }
        }

        // Each part on its own: one that fails must not leave the others behind.
        private static void Close()
        {
            Try(() => s_writer?.Dispose());
            s_writer = null;
            s_measuring = false;

            Try(PlayerLoopTimer.Remove);
            Try(s_harmony.UnpatchSelf);
        }

        private static void Try(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Could not clean up after the performance recording: " + e);
            }
        }

        private static void Tell(string message)
        {
            if (Player.m_localPlayer != null)
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, message);
        }

        // ── patches ──────────────────────────────────────────────────────────

        private static void AddPatches()
        {
            foreach (string list in new[] { "CustomUpdate", "CustomFixedUpdate", "CustomLateUpdate", "UpdateAI" })
                AddPatch(typeof(MonoUpdatersExtra), list, "UpdateList");

            AddPatch(typeof(Aoe), "CauseTriggerDamage", "TriggerDamage");
            AddPatch(typeof(ImpactEffect), "OnCollisionEnter", "Impact");
            AddPatch(typeof(EffectList), "Create", "Effects");
            AddPatch(typeof(Destructible), "CreateFragments", "Fragments");
            AddPatch(typeof(Door), "UpdateState", "DoorState");
            AddPatch(typeof(WearNTearUpdater), "UpdateWearNTear", "Wear");
            AddPatch(typeof(WearNTear), "UpdateSupport", "Support");
            AddPatch(typeof(ZDOMan), "SendZDOToPeers2", "SendZdos");
            AddPatch(typeof(ZNetScene), "CreateDestroyObjects", "LoadObjects");
            AddPatch(typeof(ZNetViewHelper), nameof(ZNetViewHelper.Instantiate), "Spawn");
            AddPatch(typeof(TwitchWindmillPersistentData), "LateUpdate", "WindmillUpdate");
            AddPatch(typeof(TwitchPersistentDestruction), "Tick", "TimerTick");
        }

        // The prefix before all others and the finalizer after all others, so our own patches on the method are measured
        // too. A finalizer also runs when the method throws or another patch skips it.
        private static void AddPatch(Type type, string methodName, string patchName)
        {
            try
            {
                MethodInfo method = AccessTools.Method(type, methodName);

                if (method == null)
                    throw new MissingMethodException(type.Name, methodName);

                Type patches = typeof(PerformanceRecorderPatchesWBTI);

                s_harmony.Patch(method,
                    prefix: new HarmonyMethod(AccessTools.Method(patches, patchName + "_Prefix"), Priority.First + 2),
                    finalizer: new HarmonyMethod(AccessTools.Method(patches, patchName + "_Finalizer"), Priority.Last));
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] {type.Name}.{methodName} is not measured in this recording: {e.Message}");
                s_writer.WriteLine($"NOT MEASURED: {type.Name}.{methodName} ({e.Message})");
            }
        }

        // ── every frame ──────────────────────────────────────────────────────

        /// <summary>Once per frame, always from the same place, so the time between two calls is one frame.</summary>
        public static void OnFrame()
        {
            if (!IsRecording)
                return;

            try
            {
                long now = Stopwatch.GetTimestamp();
                PlayerLoopTimer.Flush(now);

                if (s_measuring)
                {
                    AddFrame(ToMs(now - s_frameStart));

                    if (now - s_rowStart >= Stopwatch.Frequency)
                    {
                        WriteSecond();
                        StartRow();
                        s_recorderMs = ToMs(Stopwatch.GetTimestamp() - now);
                    }
                }
                else if (now >= s_measureFrom)
                    StartMeasuring();

                // What the recorder itself did above is left out of the frame and of the step it ran in.
                long resumed = Stopwatch.GetTimestamp();
                s_frameStart = resumed;
                PlayerLoopTimer.Resume(resumed);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] The performance recording failed and was stopped: " + e);
                Close();
            }
        }

        private static void StartMeasuring()
        {
            foreach (LoopStep step in PlayerLoopTimer.Steps)
            {
                step.FrameTicks = 0;
                step.RowTicks = 0;
                step.TotalTicks = 0;
            }

            foreach (PerformanceProbe probe in AllProbes)
                probe.Reset();

            s_measuring = true;
            s_measureFrom = Stopwatch.GetTimestamp();
            StartRow();
        }

        private static void StartRow()
        {
            foreach (LoopStep step in PlayerLoopTimer.Steps)
                step.RowCalls = 0;

            s_rowFrames = 0;
            s_rowMs = 0;
            s_rowWorstMs = 0;
            s_rowWorstStep = "";
            s_rowGpuMs = 0;
            s_rowGpuFrames = 0;
            s_rowCollections = GC.CollectionCount(0);
            s_rowStart = Stopwatch.GetTimestamp();
        }

        private static void AddFrame(double frameMs)
        {
            LoopStep largest = null;
            long largestTicks = 0;

            foreach (LoopStep step in PlayerLoopTimer.Steps)
            {
                if (step.FrameTicks > largestTicks)
                {
                    largest = step;
                    largestTicks = step.FrameTicks;
                }

                step.RowTicks += step.FrameTicks;
                step.FrameTicks = 0;
            }

            s_rowFrames++;
            s_rowMs += frameMs;
            s_frameTimes.Add(frameMs);

            if (frameMs > s_rowWorstMs)
            {
                s_rowWorstMs = frameMs;
                s_rowWorstStep = largest != null ? Invariant($"{largest.Name} {ToMs(largestTicks):0.0} ms") : "";
            }

            if (!s_hasFrameTiming)
                return;

            FrameTimingManager.CaptureFrameTimings();

            if (FrameTimingManager.GetLatestTimings(1, s_frameTiming) > 0 && s_frameTiming[0].gpuFrameTime > 0)
            {
                s_rowGpuMs += s_frameTiming[0].gpuFrameTime;
                s_rowGpuFrames++;
            }
        }

        // ── events ───────────────────────────────────────────────────────────

        public static void OnRedeemReceived(string title) => WriteEvent($"Redeem received: {title}");

        public static void OnRedeemRejected(string title, string reason) => WriteEvent($"Redeem rejected: {title}, {reason}");

        private static void WriteEvent(string text)
        {
            if (!IsRecording)
                return;

            try
            {
                double seconds = s_measuring ? ToMs(Stopwatch.GetTimestamp() - s_measureFrom) / 1000.0 : 0.0;
                s_writer.WriteLine(Invariant($">>> {seconds:0.0} s: ") + text);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("[WBTI] Could not write to the performance recording: " + e);
            }
        }

        // ── the file ─────────────────────────────────────────────────────────

        private static void WriteHeader()
        {
            string role = ZNet.IsSinglePlayer ? "single player" : ZNet.instance.IsServer() ? "host" : "client";

            s_writer.WriteLine(Invariant($"WBTI performance recording {DateTime.Now:yyyy-MM-dd HH:mm:ss}, mod {WizshBoneTwitchIntegration.PluginVersion}, {(s_light ? "light (no method timing)" : "full")}"));
            s_writer.WriteLine($"Profile: {ProfileManager.ActiveProfile}");
            s_writer.WriteLine($"Game: {role}, {ZNet.instance.GetNrOfPlayers()} player(s), biome {Player.m_localPlayer.GetCurrentBiome()}");
            s_writer.WriteLine($"VSync {QualitySettings.vSyncCount}, FPS limit {Application.targetFrameRate} (-1 is none)");
            s_writer.WriteLine();
            s_writer.WriteLine("One block per second. Steps are in ms per frame. Rendering includes particles and canvases, timers are coroutines");
            s_writer.WriteLine("and InvokeRepeating, waiting is for VSync, the FPS limit or the graphics card, other is everything else.");
            s_writer.WriteLine("Largest steps leaves out the scripts and waiting: each of those already has its own number above it.");
            s_writer.WriteLine("Methods are calls and ms in that second. They overlap: an effect created in a collision counts for both, and both");
            s_writer.WriteLine("are part of physics. The game's update lists show the number of objects in them instead of calls.");
            s_writer.WriteLine("More than about 50 physics steps in a second means physics is catching up after slow frames.");
            s_writer.WriteLine();
            s_writer.Flush();
        }

        private static void WriteSecond()
        {
            int second = s_seconds.Count + 1;
            double averageMs = s_rowMs / s_rowFrames;
            double[] groups = new double[Enum.GetValues(typeof(StepGroup)).Length];
            int physicsSteps = 0;
            string largestSteps = DescribeLargestSteps(); // Before RowTicks is cleared below.

            foreach (LoopStep step in PlayerLoopTimer.Steps)
            {
                groups[(int)step.Group] += ToMs(step.RowTicks) / s_rowFrames;
                step.TotalTicks += step.RowTicks;
                step.RowTicks = 0;

                if (step.Name == "FixedUpdate.PhysicsFixedUpdate")
                    physicsSteps = step.RowCalls;
            }

            // Everything not in a named group, the time between the steps included.
            double other = averageMs;

            for (int i = 0; i < groups.Length; i++)
            {
                if (i != (int)StepGroup.Other)
                    other -= groups[i];
            }

            string objects = DescribeObjects();
            string gpu = s_rowGpuFrames > 0 ? Invariant($"{s_rowGpuMs / s_rowGpuFrames:0.0} ms") : "n/a";
            int sent = ZDOMan.instance != null ? ZDOMan.instance.GetSentZDOs() : 0;
            int received = ZDOMan.instance != null ? ZDOMan.instance.GetRecvZDOs() : 0;

            s_writer.WriteLine(Invariant($"[{second} s] {s_rowFrames} frames, average {averageMs:0.0} ms, worst {s_rowWorstMs:0.0} ms ({s_rowWorstStep})"));
            s_writer.WriteLine(Invariant($"  steps: physics {groups[(int)StepGroup.Physics]:0.00} | fixed scripts {groups[(int)StepGroup.FixedScripts]:0.00} | update scripts {groups[(int)StepGroup.UpdateScripts]:0.00} | late scripts {groups[(int)StepGroup.LateScripts]:0.00} | timers {groups[(int)StepGroup.Timers]:0.00} | animation {groups[(int)StepGroup.Animation]:0.00} | rendering {groups[(int)StepGroup.Rendering]:0.00} | waiting {groups[(int)StepGroup.Waiting]:0.00} | other {other:0.00}"));
            s_writer.WriteLine("  largest steps: " + largestSteps);
            s_writer.WriteLine(Invariant($"  {physicsSteps} physics steps, {GC.CollectionCount(0) - s_rowCollections} garbage collections, ZDOs {sent} sent {received} received, graphics card {gpu}, recorder {s_recorderMs:0.0} ms (for the previous second, not counted)"));
            s_writer.WriteLine("  redeem objects: " + objects);

            if (!s_light)
                s_writer.WriteLine("  methods: " + DescribeMethods());

            foreach (PerformanceProbe probe in AllProbes)
                probe.EndRow();

            s_seconds.Add(new RecordedSecond { Second = second, AverageMs = averageMs, WorstMs = s_rowWorstMs, WorstStep = s_rowWorstStep, Objects = objects });
            s_writer.Flush();
        }

        private static string DescribeObjects()
        {
            List<GameObject> found = RedeemSpawnHelper.Find((zdo, gameObject) =>
                TwitchBasePersistentData.HasRedeemSpawnMark(zdo) || TwitchBasePersistentData.HasRedeemId(zdo));

            if (found.Count == 0)
                return "none";

            IEnumerable<string> prefabs = found
                .GroupBy(item => Utils.GetPrefabName(item))
                .OrderByDescending(group => group.Count())
                .Select(group => $"{group.Key} {group.Count()} ({group.Count(IsOwned)} own, {group.Count(IsMoving)} moving)");

            return string.Join("; ", prefabs);
        }

        private static bool IsOwned(GameObject gameObject) => gameObject.GetComponent<ZNetView>().IsOwner();

        private static bool IsMoving(GameObject gameObject)
        {
            Rigidbody body = gameObject.GetComponent<Rigidbody>();
            return body != null && !body.isKinematic && !body.IsSleeping();
        }

        // Splits up the groups that hold several steps (rendering, timers, other, ...).
        private static string DescribeLargestSteps()
        {
            IEnumerable<string> steps = PlayerLoopTimer.Steps
                .Where(step => step.RowTicks > 0 && step.Group != StepGroup.FixedScripts && step.Group != StepGroup.UpdateScripts
                    && step.Group != StepGroup.LateScripts && step.Group != StepGroup.Waiting)
                .OrderByDescending(step => step.RowTicks)
                .Take(LargestStepsShown)
                .Select(step => Invariant($"{step.Name} {ToMs(step.RowTicks) / s_rowFrames:0.00}"));

            return string.Join(" | ", steps);
        }

        private static string DescribeMethods()
        {
            IEnumerable<string> methods = AllProbes
                .Where(probe => probe.RowCalls > 0 && (!probe.IsList || probe.Instances > 0))
                .OrderByDescending(probe => probe.RowTicks)
                .Select(probe => probe.IsList
                    ? Invariant($"{probe.Name} [{probe.Instances}] {ToMs(probe.RowTicks):0.0} ms")
                    : Invariant($"{probe.Name} {probe.RowCalls}x {ToMs(probe.RowTicks):0.0} ms"));

            return string.Join("; ", methods);
        }

        private static void WriteSummary(string reason)
        {
            s_writer.WriteLine();
            s_writer.WriteLine($"=== SUMMARY ({reason}) ===");

            if (s_frameTimes.Count == 0)
            {
                s_writer.WriteLine("Nothing recorded: stopped within the first seconds.");
                return;
            }

            int frames = s_frameTimes.Count;
            List<double> slowestFirst = s_frameTimes.OrderByDescending(ms => ms).ToList();
            double averageMs = s_frameTimes.Average();
            double slowestMs = slowestFirst.Take(Math.Max(1, frames / 20)).Average();

            s_writer.WriteLine(Invariant($"{s_seconds.Count} rows, {frames} frames. Average {averageMs:0.0} ms ({1000.0 / averageMs:0} FPS), slowest 5% {slowestMs:0.0} ms, worst {slowestFirst[0]:0.0} ms"));

            s_writer.WriteLine();
            s_writer.WriteLine("Worst seconds, by average frame time:");

            foreach (RecordedSecond second in s_seconds.OrderByDescending(item => item.AverageMs).Take(WorstSecondsShown))
                s_writer.WriteLine(Invariant($"  [{second.Second} s] average {second.AverageMs:0.0} ms, worst {second.WorstMs:0.0} ms ({second.WorstStep}), {second.Objects}"));

            s_writer.WriteLine();
            s_writer.WriteLine("Steps, ms per frame over the whole recording:");

            foreach (LoopStep step in PlayerLoopTimer.Steps.Where(item => item.TotalTicks > 0).OrderByDescending(item => item.TotalTicks))
                s_writer.WriteLine(Invariant($"  {ToMs(step.TotalTicks) / frames,9:0.000}  {step.Name} ({step.Group})"));

            if (s_light)
                return;

            s_writer.WriteLine();
            s_writer.WriteLine("Methods, ms per frame over the whole recording (calls, total ms, microseconds per call):");

            foreach (PerformanceProbe probe in AllProbes.Where(item => item.TotalCalls > 0).OrderByDescending(item => item.TotalTicks))
            {
                double totalMs = ToMs(probe.TotalTicks);
                s_writer.WriteLine(Invariant($"  {totalMs / frames,9:0.000}  {probe.Name} ({probe.TotalCalls}x, {totalMs:0} ms, {totalMs * 1000.0 / probe.TotalCalls:0.0} us)"));
            }
        }

        private static double ToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    }
}
