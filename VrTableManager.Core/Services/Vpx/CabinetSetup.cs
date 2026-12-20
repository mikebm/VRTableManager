using System.Globalization;

namespace VrTableManager.Services;

/// <summary>The screens VPX draws on besides the table itself.</summary>
public enum CabinetWindow
{
    Playfield,
    Backglass,

    /// <summary>VPX's ScoreView: the DMD, or the scores of a table with none.</summary>
    Dmd,
    Topper,
}

/// <summary>
/// Where one VPX window goes. <see cref="Output"/> is 0 off, 1 on a screen of its own, 2 drawn inside the playfield
/// (the playfield itself has no output setting). <see cref="Display"/> is a <see cref="Display.Id"/>, or "" to let
/// VPX pick.
/// </summary>
public sealed record WindowSetup(int Output, string Display, bool Fill, int Rotation);

/// <summary>
/// Cabinet play's screens and its view of the table, kept in the cabinet settings file
/// (<see cref="VpxSetup.CabinetIniPath"/>) on top of the player's own VPinballX.ini.
/// </summary>
public static class CabinetSetup
{
    static (string Section, string Prefix) Where(CabinetWindow w) =>
        w switch
        {
            CabinetWindow.Playfield => ("Player", "Playfield"),
            CabinetWindow.Backglass => ("Backglass", "Backglass"),
            CabinetWindow.Dmd => ("ScoreView", "ScoreView"),
            _ => ("Topper", "Topper"),
        };

    static string Get(AppSettings s, string section, string key) =>
        VpxIniLayers.Effective(s, PlayMode.Cabinet).GetValueOrDefault((section, key), "");

    static int Int(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    public static WindowSetup ReadWindow(AppSettings s, CabinetWindow w)
    {
        var (section, prefix) = Where(w);
        var playfield = w == CabinetWindow.Playfield;
        return new WindowSetup(
            playfield ? 1 : Math.Clamp(Int(Get(s, section, prefix + "Output")), 0, 2),
            Get(s, section, prefix + "Display"),
            Int(Get(s, section, prefix + "FullScreen")) > 0,
            playfield
                ? 0
                : Math.Clamp(Int(Get(s, section, prefix + "Rotation")) / 90 % 4, 0, 3) * 90
        );
    }

    public static void SaveWindow(AppSettings s, CabinetWindow w, WindowSetup setup)
    {
        VpxSetup.EnsureCabinetIni(s);
        var (section, prefix) = Where(w);
        var values = new List<(string, string)>
        {
            (prefix + "Display", setup.Display),
            // Borderless fullscreen: the window is the whole of its screen. Windowed leaves VPX's own size and place.
            (prefix + "FullScreen", setup.Fill ? "1" : "0"),
        };
        if (w != CabinetWindow.Playfield)
        {
            values.Add((prefix + "Output", setup.Output.ToString(CultureInfo.InvariantCulture)));
            values.Add(
                (prefix + "Rotation", setup.Rotation.ToString(CultureInfo.InvariantCulture))
            );
        }
        var ini = VpxSetup.CabinetIniPath(s);
        VpxIniLayers.SetOverrides(ini, section, values);
        if (setup.Display == "")
        {
            // "Let VPX choose" has to beat a screen in the player's own VPinballX.ini, which an empty value alone doesn't.
            VpxIniLayers.NoteSetToDefault(ini, section, [prefix + "Display"]);
        }

        if (w == CabinetWindow.Dmd)
        {
            // The ScoreView plugin is what draws into that window. Off, the player's own setting decides again.
            VpxIniLayers.SetOverrides(
                ini,
                "Plugin." + VpxSetup.ScoreViewPlugin,
                [("Enable", setup.Output > 0 ? "1" : "")]
            );
        }
    }

    /// <summary>The cabinet view settings with the range VPX allows and what it uses when none is set.</summary>
    public static readonly (string Key, decimal Min, decimal Max, decimal Default)[] Measures =
    [
        ("ScreenWidth", 5, 200, 95.89m),
        ("ScreenHeight", 5, 200, 53.94m),
        ("ScreenInclination", -30, 30, 0),
        ("ScreenPlayerX", -30, 30, 0),
        ("ScreenPlayerY", -70, 30, -10),
        ("ScreenPlayerZ", 30, 100, 70),
    ];

    public static decimal ReadMeasure(AppSettings s, string key)
    {
        var m = Measures.First(m => m.Key == key);
        return decimal.TryParse(
            Get(s, "Player", key),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var v
        )
            ? Math.Clamp(v, m.Min, m.Max)
            : m.Default;
    }

    public static void SaveMeasure(AppSettings s, string key, decimal value)
    {
        var m = Measures.First(m => m.Key == key);
        VpxSetup.EnsureCabinetIni(s);
        VpxIniLayers.SetOverrides(
            VpxSetup.CabinetIniPath(s),
            "Player",
            [(key, Math.Clamp(value, m.Min, m.Max).ToString(CultureInfo.InvariantCulture))]
        );
    }

    /// <summary>VPX's view of the table for cabinet play: 1 is the cabinet view.</summary>
    public static bool ReadCabinetView(AppSettings s) =>
        // A cabinet file that isn't there yet starts with the cabinet view on (VpxSetup.EnsureCabinetIni).
        File.Exists(VpxSetup.CabinetIniPath(s))
            ? Get(s, "Player", "BGSet") == "1"
            : !(s.LobbyCabinetMode && File.Exists(VpxSetup.DesktopIniPath(s)));

    public static void SaveCabinetView(AppSettings s, bool on)
    {
        VpxSetup.EnsureCabinetIni(s);
        VpxIniLayers.SetOverrides(
            VpxSetup.CabinetIniPath(s),
            "Player",
            [("BGSet", on ? "1" : "0")]
        );
    }

    /// <summary>How VPX fits the table to the screen when it starts: 0 not at all, 1 fit the table, 2 fit and stretch it.</summary>
    public static int ReadAutofit(AppSettings s) =>
        Math.Clamp(Int(Get(s, "Player", "CabinetAutofitMode")), 0, 2);

    public static void SaveAutofit(AppSettings s, int mode)
    {
        VpxSetup.EnsureCabinetIni(s);
        VpxIniLayers.SetOverrides(
            VpxSetup.CabinetIniPath(s),
            "Player",
            [("CabinetAutofitMode", Math.Clamp(mode, 0, 2).ToString(CultureInfo.InvariantCulture))]
        );
    }
}
