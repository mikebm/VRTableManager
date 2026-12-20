namespace VrTableManager.Lobby;

/// <summary>A monitor, in desktop pixels.</summary>
public sealed record CabinetScreen(int X, int Y, int Width, int Height, bool Primary);

/// <summary>
/// The lobby on a virtual pinball cabinet: a flat (not VR) lobby on the playfield screen, with the picked table's
/// backglass on the backbox screen. How it's started, and which screens it uses.
/// </summary>
public static class CabinetLobby
{
    /// <summary>The lobby's own argument for cabinet mode ("--cabinet", after "--").</summary>
    public const string Flag = "cabinet";

    /// <summary><see cref="Services.AppSettings.LobbyBackboxScreen"/> for no backbox picture.</summary>
    public const string Off = "off";

    /// <summary>
    /// The lobby's command line. In cabinet mode, Godot's "--xr-mode off" keeps OpenXR (and so SteamVR or the
    /// Quest link) from being started at all.
    /// </summary>
    /// <param name="projectDir">The lobby's project when it's run by the Godot editor; null for an exported lobby.</param>
    public static List<string> Args(string? projectDir, bool cabinet, params string[] userArgs)
    {
        var args = new List<string>();
        if (projectDir != null)
        {
            args.AddRange(["--path", projectDir]);
        }

        if (cabinet)
        {
            args.AddRange(["--xr-mode", "off", "--", "--" + Flag]);
        }
        else if (userArgs.Length > 0)
        {
            args.Add("--");
        }

        args.AddRange(userArgs);
        return args;
    }

    /// <summary>
    /// How far the lobby turns its picture clockwise: the player's choice, else by the playfield screen's shape.
    /// A landscape screen on a cabinet is mounted on its side and needs the counterclockwise quarter turn (270), as
    /// VPX's cabinet view does by default; a screen Windows already shows as portrait needs none.
    /// </summary>
    public static int Turn(Services.AppSettings s, int width, int height) =>
        s.LobbyCabinetTurn
        ?? (
            s.LobbyCabinetRotation is 90 or 270 ? s.LobbyCabinetRotation
            : width > height ? 270
            : 0
        );

    /// <summary>
    /// How a screen is saved: where it stands from the main screen's top-left corner. (Windows, Avalonia and Godot
    /// needn't number screens the same way, or measure from the same corner. A screen switched off or on beside
    /// the others doesn't move the main one.)
    /// </summary>
    public static string Key(IReadOnlyList<CabinetScreen> screens, int index)
    {
        var main = screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        return $"{screens[index].X - main.X},{screens[index].Y - main.Y}";
    }

    static int Find(IReadOnlyList<CabinetScreen> screens, string? saved)
    {
        for (var i = 0; i < screens.Count; i++)
        {
            if (Key(screens, i) == saved)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The playfield screen: the saved one, else (or when it's gone) the primary screen.</summary>
    public static int Playfield(IReadOnlyList<CabinetScreen> screens, string? saved)
    {
        var found = Find(screens, saved);
        if (found >= 0)
        {
            return found;
        }

        for (var i = 0; i < screens.Count; i++)
        {
            if (screens[i].Primary)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>
    /// The backbox screen: the saved one, else the largest screen that isn't the playfield (the other being a DMD's).
    /// -1 when it's switched off or there's only the playfield.
    /// </summary>
    public static int Backbox(IReadOnlyList<CabinetScreen> screens, string? saved, int playfield)
    {
        if (saved == Off)
        {
            return -1;
        }

        var found = Find(screens, saved);
        if (found >= 0 && found != playfield)
        {
            return found;
        }

        var best = -1;
        for (var i = 0; i < screens.Count; i++)
        {
            if (
                i != playfield
                && (
                    best < 0
                    || (long)screens[i].Width * screens[i].Height
                        > (long)screens[best].Width * screens[best].Height
                )
            )
            {
                best = i;
            }
        }

        return best;
    }
}
