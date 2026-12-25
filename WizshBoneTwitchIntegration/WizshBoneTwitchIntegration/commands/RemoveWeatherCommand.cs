using Jotunn.Entities;
using System;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    internal class RemoveWeatherCommand : ConsoleCommand
    {
        public override string Name => "WBTIRemoveWeather";

        public override string Help => "Remove weather zones spawned in by Twitch integration and restore the normal weather";

        public override void Run(string[] args)
        {
            try
            {
                foreach (GameObject zone in RedeemSpawnHelper.Find(
                    (zdo, go) => TwitchBasePersistentData.HasRedeemSpawnMark(zdo) && go.GetComponent<EnvZone>() != null))
                {
                    ZNetViewHelper.Destroy(zone);
                }

                // Destroying a zone doesn't fire OnTriggerExit, so a forced weather would otherwise
                // stay on until the player walks somewhere else.
                if (EnvMan.instance != null)
                    EnvMan.instance.SetForceEnvironment("");
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {Name}: {e}");
            }
        }
    }
}
