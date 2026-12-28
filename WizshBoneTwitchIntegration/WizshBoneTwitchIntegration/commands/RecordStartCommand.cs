using Jotunn.Entities;
using System;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class RecordStartCommand : ConsoleCommand
    {
        private const string LightOption = "light";

        public override string Name => "WBTIRecordStart";

        public override string Help => "Start a performance recording (same as F6). Usage: WBTIRecordStart [light] - light leaves out the timing of single methods";

        public override List<string> CommandOptionList() => new List<string> { LightOption };

        public override void Run(string[] args)
        {
            PerformanceRecorder.Start(light: args.Length > 0 && args[0].Equals(LightOption, StringComparison.OrdinalIgnoreCase));
        }
    }
}
