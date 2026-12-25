using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal class WeatherHelper
    {
        // A new zone replaces older ones by itself, on every game (see TwitchWeatherZone): the newest always wins.
        public static void SpawnWeather(WeatherData weatherData, CustomRewardEvent customRewardEvent)
        {
            // A local list, so "Clear" is never written into the redeem.
            List<string> items = weatherData.items;

            if (items.Count == 0)
            {
                items = new List<string> { "Clear" };
                Jotunn.Logger.LogWarning("Could not find any weather in the list, using clear!");
            }

            if (Player.m_localPlayer == null)
            {
                Jotunn.Logger.LogWarning("Could not find local player, cannot spawn weather zone.");
                return;
            }

            string weather = weatherData.cycle ? items[0] : items[Random.Range(0, items.Count)];

            GameObject gameObject = ZNetViewHelper.Instantiate(WizshBoneTwitchIntegration.Instance.prefabs.EnvZone, Player.m_localPlayer.transform.position, Player.m_localPlayer.transform.rotation);

            // A freezing death inside this zone is credited to whoever redeemed it (DeathCreditHelper).
            RedeemerTagHelper.Apply(gameObject, customRewardEvent);

            TwitchPersistentDestruction persistentDestruction = gameObject.GetComponent<TwitchPersistentDestruction>();

            // The zone's weather, force flag and size live in its ZDO (see TwitchWeatherZone), so every
            // client's copy of it is configured the same way, not just this one.
            string[] weathers = weatherData.cycle ? items.ToArray() : new[] { weather };
            ZDOID followTarget = weatherData.followPlayer ? Player.m_localPlayer.GetComponent<ZNetView>().GetZDO().m_uid : ZDOID.None;
            gameObject.GetComponent<TwitchWeatherZone>().Initialize(weathers, weatherData.cycleInterval, weatherData.force, weatherData.height, weatherData.radius, followTarget, weatherData.frostResist);

            // The weather name is left out while cycling, since it changes every few seconds.
            if (weatherData.announceMessage != null)
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, MessageHelper.ParseVariables("{{user}}", customRewardEvent.RedeemerName, weatherData.announceMessage) + (weatherData.cycle ? "" : $" \n{weather}"), 3000);

            // duration == 0 means indefinite/never auto-cleanup - don't start the destruction timer,
            // since SetStarted(0) would end it at once instead of leaving the zone in place.
            if (weatherData.duration > 0)
                persistentDestruction.SetStarted(weatherData.duration);
        }
    }
}
