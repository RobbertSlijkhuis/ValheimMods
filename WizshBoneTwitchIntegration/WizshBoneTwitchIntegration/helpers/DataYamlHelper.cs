using System;
using WizshBoneTwitchIntegration.Models;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// The YAML text an object from a redeem keeps of its own settings in its ZDO, so it works the same for everyone
    /// with the mod, whatever redeems they have. Only settings that differ from their default are written, by name,
    /// so adding a setting later doesn't break objects that were saved before it.
    /// </summary>
    internal static class DataYamlHelper
    {
        private static readonly ISerializer s_serializer = new SerializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .WithQuotingNecessaryStrings() // a name or chat message like "null" or "true" must stay text
            .DisableAliases()              // the same loot picked twice is written twice, not as a reference
            .Build();

        private static readonly IDeserializer s_deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();

        public static string ToYaml(CloneableData data)
        {
            return s_serializer.Serialize(RedeemData.MinimalDictionary(data));
        }

        /// <summary>Returns null, with a warning in the log, when the text can't be read.</summary>
        public static T FromYaml<T>(string yaml) where T : CloneableData
        {
            try
            {
                return s_deserializer.Deserialize<T>(yaml);
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"[WBTI] Could not read the saved {typeof(T).Name} of an object: {e.Message}");
                return null;
            }
        }
    }
}
