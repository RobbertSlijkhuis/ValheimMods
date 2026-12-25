using System.Globalization;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal static class NumberHelper
    {
        /// <summary>
        /// Reads a number someone typed. Both 1.5 and 1,5 are one and a half, whatever the PC's language: with a Dutch
        /// one, for example, a plain float.Parse reads the dot as a thousands separator and returns 15. No single culture
        /// accepts both, so the comma is replaced first. Thousands separators are not supported (1,000 reads as 1).
        /// </summary>
        public static bool TryParseFloat(string text, out float result)
        {
            result = 0f;

            if (text == null)
                return false;

            return float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out result);
        }
    }
}
