using System.Collections;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Harmony
{
    // No [HarmonyPatch] on purpose: PatchAll at startup skips this class. PerformanceRecorder adds these patches when a
    // recording starts and removes them when it stops, so they cost nothing in normal play.
    internal static class PerformanceRecorderPatchesWBTI
    {
        // MonoUpdatersExtra.CustomUpdate/CustomFixedUpdate/CustomLateUpdate/UpdateAI: a whole list at once (all ships, all
        // Aoes, ...). profileScope is the game's own name for the list.
        public static void UpdateList_Prefix(ICollection source, string profileScope, out PerformanceProbe __state)
        {
            __state = PerformanceRecorder.ListProbe(profileScope);
            __state.Instances = source.Count;
            __state.Enter();
        }

        public static void UpdateList_Finalizer(PerformanceProbe __state) => __state?.Exit();

        public static void TriggerDamage_Prefix() => PerformanceRecorder.TriggerDamage.Enter();
        public static void TriggerDamage_Finalizer() => PerformanceRecorder.TriggerDamage.Exit();

        public static void Impact_Prefix() => PerformanceRecorder.Impact.Enter();
        public static void Impact_Finalizer() => PerformanceRecorder.Impact.Exit();

        public static void Effects_Prefix() => PerformanceRecorder.Effects.Enter();
        public static void Effects_Finalizer() => PerformanceRecorder.Effects.Exit();

        public static void Fragments_Prefix() => PerformanceRecorder.Fragments.Enter();
        public static void Fragments_Finalizer() => PerformanceRecorder.Fragments.Exit();

        public static void DoorState_Prefix() => PerformanceRecorder.DoorState.Enter();
        public static void DoorState_Finalizer() => PerformanceRecorder.DoorState.Exit();

        public static void Wear_Prefix() => PerformanceRecorder.Wear.Enter();
        public static void Wear_Finalizer() => PerformanceRecorder.Wear.Exit();

        public static void Support_Prefix() => PerformanceRecorder.Support.Enter();
        public static void Support_Finalizer() => PerformanceRecorder.Support.Exit();

        public static void SendZdos_Prefix() => PerformanceRecorder.SendZdos.Enter();
        public static void SendZdos_Finalizer() => PerformanceRecorder.SendZdos.Exit();

        public static void LoadObjects_Prefix() => PerformanceRecorder.LoadObjects.Enter();
        public static void LoadObjects_Finalizer() => PerformanceRecorder.LoadObjects.Exit();

        public static void Spawn_Prefix() => PerformanceRecorder.Spawn.Enter();
        public static void Spawn_Finalizer() => PerformanceRecorder.Spawn.Exit();

        public static void WindmillUpdate_Prefix() => PerformanceRecorder.WindmillUpdate.Enter();
        public static void WindmillUpdate_Finalizer() => PerformanceRecorder.WindmillUpdate.Exit();

        public static void TimerTick_Prefix() => PerformanceRecorder.TimerTick.Enter();
        public static void TimerTick_Finalizer() => PerformanceRecorder.TimerTick.Exit();
    }
}
