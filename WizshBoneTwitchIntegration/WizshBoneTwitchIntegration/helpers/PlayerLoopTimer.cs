using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine.LowLevel;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>The columns a recording groups Unity's steps into.</summary>
    internal enum StepGroup
    {
        Physics,
        FixedScripts,
        UpdateScripts,
        LateScripts,
        Timers,
        Animation,
        Rendering,
        Waiting,
        Other,
    }

    /// <summary>One step of Unity's frame (physics, all Update methods, rendering, ...) and the time spent in it.</summary>
    internal class LoopStep
    {
        public string Name;
        public StepGroup Group;
        public long FrameTicks;
        public long RowTicks;
        public long TotalTicks;
        public int RowCalls;
    }

    /// <summary>
    /// Measures every step of Unity's own frame (PlayerLoop): a marker is put before the first step of each phase and
    /// after every step, and each marker adds the time since the previous one to the step that just ran. Main thread only.
    /// </summary>
    internal static class PlayerLoopTimer
    {
        // Only recognises our own markers, to take them out again.
        private struct StepMarker { }

        private static LoopStep s_running;
        private static long s_last;

        public static List<LoopStep> Steps { get; } = new List<LoopStep>();

        public static void Install()
        {
            Remove();
            Steps.Clear();
            s_running = null;

            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            PlayerLoopSystem[] phases = loop.subSystemList;

            if (phases == null)
                throw new InvalidOperationException("Unity's player loop is empty");

            for (int i = 0; i < phases.Length; i++)
            {
                PlayerLoopSystem[] steps = phases[i].subSystemList;

                if (steps == null || steps.Length == 0)
                    continue;

                string phaseName = NameOf(phases[i]);
                List<PlayerLoopSystem> withMarkers = new List<PlayerLoopSystem>(steps.Length * 2 + 1);

                foreach (PlayerLoopSystem step in steps)
                {
                    string stepName = NameOf(step);
                    LoopStep loopStep = new LoopStep { Name = $"{phaseName}.{stepName}", Group = GroupOf(stepName) };

                    Steps.Add(loopStep);
                    withMarkers.Add(Marker(loopStep));
                    withMarkers.Add(step);
                }

                withMarkers.Add(Marker(null));
                phases[i].subSystemList = withMarkers.ToArray();
            }

            loop.subSystemList = phases;
            PlayerLoop.SetPlayerLoop(loop);
        }

        /// <summary>Takes only our markers out of the loop as it is now, so what another mod changed meanwhile stays.</summary>
        public static void Remove()
        {
            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();

            if (WithoutMarkers(ref loop))
                PlayerLoop.SetPlayerLoop(loop);

            s_running = null;
        }

        /// <summary>Adds the time up to now to the step that is running. The recorder's own Update runs inside a step.</summary>
        public static void Flush(long now)
        {
            if (s_running != null)
                s_running.FrameTicks += now - s_last;

            s_last = now;
        }

        /// <summary>Continues measuring from now, leaving out the recorder's own work since the last Flush.</summary>
        public static void Resume(long now) => s_last = now;

        private static PlayerLoopSystem Marker(LoopStep next)
        {
            return new PlayerLoopSystem { type = typeof(StepMarker), updateDelegate = () => SwitchTo(next) };
        }

        private static void SwitchTo(LoopStep next)
        {
            Flush(Stopwatch.GetTimestamp());
            s_running = next;

            if (next != null)
                next.RowCalls++;
        }

        private static bool WithoutMarkers(ref PlayerLoopSystem system)
        {
            if (system.subSystemList == null)
                return false;

            bool changed = false;
            List<PlayerLoopSystem> kept = new List<PlayerLoopSystem>(system.subSystemList.Length);

            foreach (PlayerLoopSystem child in system.subSystemList)
            {
                if (child.type == typeof(StepMarker))
                {
                    changed = true;
                    continue;
                }

                PlayerLoopSystem copy = child;
                changed |= WithoutMarkers(ref copy);
                kept.Add(copy);
            }

            if (changed)
                system.subSystemList = kept.ToArray();

            return changed;
        }

        private static string NameOf(PlayerLoopSystem system) => system.type != null ? system.type.Name : "Unnamed";

        // By the names of Unity's steps (UnityEngine.PlayerLoop). What isn't listed goes to Other; the summary of a
        // recording lists every step by its own name.
        private static StepGroup GroupOf(string stepName)
        {
            switch (stepName)
            {
                case "ScriptRunBehaviourFixedUpdate":
                    return StepGroup.FixedScripts;
                case "ScriptRunBehaviourUpdate":
                    return StepGroup.UpdateScripts;
                case "ScriptRunBehaviourLateUpdate":
                    return StepGroup.LateScripts;
                case "TriggerEndOfFrameCallbacks":
                    return StepGroup.Timers;
                case "ConstraintManagerUpdate":
                case "LegacyAnimationUpdate":
                case "LegacyFixedAnimationUpdate":
                    return StepGroup.Animation;
                case "DirectorRenderImage":
                case "FinishFrameRendering":
                case "UpdateAllRenderers":
                case "UpdateAllSkinnedMeshes":
                case "PlayerUpdateCanvases":
                case "PlayerEmitCanvasGeometry":
                case "ParticleSystemBeginUpdateAll":
                case "ParticleSystemEndUpdateAll":
                case "EndGraphicsJobsAfterScriptUpdate":
                case "EndGraphicsJobsAfterScriptLateUpdate":
                    return StepGroup.Rendering;
                case "WaitForLastPresentationAndUpdateTime":
                case "PresentBeforeUpdate":
                case "PresentAfterDraw":
                    return StepGroup.Waiting;
            }

            // Coroutines and InvokeRepeating.
            if (stepName.StartsWith("ScriptRunDelayed", StringComparison.Ordinal))
                return StepGroup.Timers;

            if (stepName.StartsWith("Physics", StringComparison.Ordinal))
                return StepGroup.Physics;

            if (stepName.StartsWith("Director", StringComparison.Ordinal))
                return StepGroup.Animation;

            return StepGroup.Other;
        }
    }
}
