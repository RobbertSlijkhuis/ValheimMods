using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Models
{
    /// <summary>
    /// A viewer's colors as the viewers file of the game that spawned or claimed a creature had them. Saved on the
    /// creature (its spawner settings or its claim) and its ragdoll, so every game shows the same colors. Looked up once,
    /// at that moment. Read gives null for a save made before they were saved: that one keeps using the viewers file of
    /// the game that shows it (<see cref="Lookup"/>).
    /// </summary>
    internal class ViewerColors
    {
        // Empty: no colors (the viewer wasn't in that viewers file).
        public string color = "";
        public string emissionColor = "";

        public bool HasColors => !string.IsNullOrEmpty(color);

        /// <summary>
        /// The viewer's colors in this game's viewers file, by their Twitch ID, or by name where there is none. Never null;
        /// without colors when the viewer isn't in it.
        /// </summary>
        public static ViewerColors Lookup(string id, string name)
        {
            ViewerEntry viewer = ViewerStore.Find(id, name);

            if (viewer == null)
                return new ViewerColors();

            return new ViewerColors { color = viewer.color ?? "", emissionColor = viewer.emissionColor ?? "" };
        }

        /// <summary>Parsed like a viewer's own colors: a missing emission follows the main color.</summary>
        public RecolorHelper.RecolorColors ToRecolorColors()
        {
            ViewerEntry entry = new ViewerEntry { color = color, emissionColor = emissionColor };
            entry.Init();

            return new RecolorHelper.RecolorColors(entry.parsedColor, entry.parsedEmissionColor);
        }

        public bool SameAs(ViewerColors other)
        {
            return other != null && color == other.color && emissionColor == other.emissionColor;
        }

        /// <summary>Both null counts as the same.</summary>
        public static bool Same(ViewerColors a, ViewerColors b)
        {
            return a == null ? b == null : a.SameAs(b);
        }

        /// <summary>Null when the ZDO has none saved.</summary>
        public static ViewerColors Read(ZDO zdo, int colorHash, int emissionColorHash)
        {
            if (zdo == null || !zdo.GetString(colorHash, out string color))
                return null;

            return new ViewerColors { color = color ?? "", emissionColor = zdo.GetString(emissionColorHash, "") };
        }

        /// <summary>Only as the owner of the ZDO.</summary>
        public void Write(ZDO zdo, int colorHash, int emissionColorHash)
        {
            zdo.Set(colorHash, color ?? "");
            zdo.Set(emissionColorHash, emissionColor ?? "");
        }
    }
}
