using Jotunn.Entities;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class RecordStopCommand : ConsoleCommand
    {
        public override string Name => "WBTIRecordStop";

        public override string Help => "Stop the performance recording and write its summary (same as F7)";

        public override void Run(string[] args) => PerformanceRecorder.Stop("stopped by the player");
    }
}
