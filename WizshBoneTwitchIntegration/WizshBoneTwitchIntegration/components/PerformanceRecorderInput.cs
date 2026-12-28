using UnityEngine;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Components
{
    /// <summary>On the plugin object: F6 starts a performance recording, F7 stops it. Also its frame clock.</summary>
    internal class PerformanceRecorderInput : MonoBehaviour
    {
        // Raw Unity input, so the keys also work while a window or the console is open.
        public void Update()
        {
            if (PerformanceRecorder.IsRecording && ZNetScene.instance == null)
                PerformanceRecorder.Stop("left the world");

            PerformanceRecorder.OnFrame();

            if (Input.GetKeyDown(KeyCode.F6))
                PerformanceRecorder.Start(light: false);
            else if (Input.GetKeyDown(KeyCode.F7))
                PerformanceRecorder.Stop("stopped by the player");
        }

        public void OnApplicationQuit()
        {
            if (PerformanceRecorder.IsRecording)
                PerformanceRecorder.Stop("the game closed");
        }
    }
}
