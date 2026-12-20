using System.Globalization;
using System.Text.RegularExpressions;

namespace VrTableManager.Services;

/// <summary>
/// Where the player stands in one of Zen's games, as the camera script (vrtm_camera.lua) keeps it: how the
/// camera behaves, and the player's height, turn, forward and sideways offsets (game units, about cm, and degrees).
/// One per game, shared by the script and Setup: UEVR 1.05 gives a script no files, so the script logs each
/// change, the app reads UEVR's log, and the next launch's copy of the script starts from these.
/// </summary>
public sealed record ZenCamera
{
    public static readonly IReadOnlyList<string> Modes = ["cuts", "locked", "off"];

    public const int MaxDistance = 1000;

    public string Mode { get; init; } = "cuts";
    public int Height { get; init; }
    public int Turn { get; init; }
    public int Forward { get; init; }

    /// <summary>Sideways, right being positive.</summary>
    public int Side { get; init; }

    /// <summary>When this was chosen; an older log is ignored, so it can't undo a change made in Setup.</summary>
    public DateTime SavedUtc { get; init; }

    /// <summary>The same values kept in range: a known mode, turn within half a circle either way.</summary>
    public ZenCamera Normalized()
    {
        var turn = ((Turn % 360) + 360) % 360;
        return this with
        {
            Mode = Modes.Contains(Mode) ? Mode : Modes[0],
            Height = Math.Clamp(Height, -MaxDistance, MaxDistance),
            Turn = turn > 180 ? turn - 360 : turn,
            Forward = Math.Clamp(Forward, -MaxDistance, MaxDistance),
            Side = Math.Clamp(Side, -MaxDistance, MaxDistance),
        };
    }

    // What the script logs after a button press; with a table's id when the press was made on a table.
    // Its "loaded" line is worded differently, so a session in which nothing was pressed changes nothing.
    static readonly Regex LogLine = new(
        @"VRTM camera: (cuts|locked|off), height (-?\d{1,6}), turn (-?\d{1,6}), forward (-?\d{1,6})(?:, side (-?\d{1,6}))?(?:, table (\d{1,9}))?\s*$",
        RegexOptions.Multiline
    );

    // vrtm_table.lua's lines: the loaded table, and the list of every table.
    static readonly Regex TableNameLine = new(
        @"VRTM tables?: (\d{1,9}) ([^|\r\n]{1,80}?)[ \t]*(?:\||\r?$)",
        RegexOptions.Multiline
    );

    static readonly Regex SpotLine = new(
        @"VRTM camera: spot ([\w-]{1,80}) (-?\d{1,7}) (-?\d{1,7}) (-?\d{1,7}) (-?\d{1,6})\s*$",
        RegexOptions.Multiline
    );

    /// <summary>The last menu spot logged for each map, by the map's name.</summary>
    public static Dictionary<string, ZenSpot> SpotsFromLog(string log) =>
        SpotLine
            .Matches(log)
            .GroupBy(m => m.Groups[1].Value)
            .ToDictionary(
                g => g.Key,
                g => new ZenSpot(Number(g.Last(), 2), Number(g.Last(), 3), Number(g.Last(), 4), Number(g.Last(), 5))
            );

    static int Number(Match m, int group) =>
        int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);

    static ZenCamera From(Match m) =>
        new ZenCamera
        {
            Mode = m.Groups[1].Value,
            Height = Number(m, 2),
            Turn = Number(m, 3),
            Forward = Number(m, 4),
            Side = m.Groups[5].Success ? Number(m, 5) : 0,
        }.Normalized();

    /// <summary>The last placement for no table in particular in <paramref name="log"/>, or null.</summary>
    public static ZenCamera? FromLog(string log) =>
        LogLine.Matches(log).LastOrDefault(m => !m.Groups[6].Success) is { } last
            ? From(last)
            : null;

    /// <summary>The last placement logged for each table, by table id.</summary>
    public static Dictionary<int, ZenCamera> TablesFromLog(string log) =>
        LogLine
            .Matches(log)
            .Where(m => m.Groups[6].Success)
            .GroupBy(m => Number(m, 6))
            .ToDictionary(g => g.Key, g => From(g.Last()));

    /// <summary>The tables' short names, by table id.</summary>
    public static Dictionary<int, string> TableNamesFromLog(string log) =>
        TableNameLine
            .Matches(log)
            .Where(m => m.Groups[2].Value != "?")
            .GroupBy(m => Number(m, 1))
            .ToDictionary(g => g.Key, g => g.Last().Groups[2].Value);

    /// <summary>A UEVR log and when it was written, or null when it's missing or unreadable.</summary>
    internal static (string Text, DateTime WrittenUtc)? ReadLog(string logPath)
    {
        try
        {
            if (!File.Exists(logPath))
            {
                return null;
            }

            var written = File.GetLastWriteTimeUtc(logPath);
            // UEVR may still have it open.
            using var stream = new FileStream(
                logPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete
            );
            using var reader = new StreamReader(stream);
            return (reader.ReadToEnd(), written);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>The view a map's menus are seen from: a place (game units) and a direction (degrees).</summary>
public sealed record ZenSpot(int X, int Y, int Z, int Yaw);

/// <summary>Each game's saved placement in the app's settings.</summary>
public static class ZenCameraStore
{
    static readonly Lock Gate = new();

    public static ZenCamera Get(AppSettings s, ZenGame g) =>
        (s.ZenCameras.GetValueOrDefault(g.EngineId) ?? new ZenCamera()).Normalized();

    public static IReadOnlyDictionary<int, ZenCamera> Tables(AppSettings s, ZenGame g) =>
        s.ZenTableCameras.GetValueOrDefault(g.EngineId) ?? [];

    public static IReadOnlyDictionary<int, string> TableNames(AppSettings s, ZenGame g) =>
        s.ZenTableNames.GetValueOrDefault(g.EngineId) ?? [];

    /// <summary>Where Pinball FX's main menu is always seen from.</summary>
    static readonly ZenSpot PfxMainMenu = new(104, 328, 193, -105);

    public static IReadOnlyDictionary<string, ZenSpot> Spots(AppSettings s, ZenGame g)
    {
        var saved = s.ZenMenuSpots.GetValueOrDefault(g.EngineId) ?? [];
        return g.EngineId == "PFX"
            ? new Dictionary<string, ZenSpot>(saved) { ["PlayRoom"] = PfxMainMenu }
            : saved;
    }

    /// <summary>Keeps the placement for no table in particular.</summary>
    public static void Set(AppSettings s, ZenGame g, ZenCamera camera)
    {
        camera = camera.Normalized();
        Change(s, x => x.ZenCameras = new(x.ZenCameras) { [g.EngineId] = camera });
    }

    /// <summary>Drops every table's own position, and the menu spots, so the game's views are taken again.</summary>
    public static void ForgetTables(AppSettings s, ZenGame g)
    {
        var now = DateTime.UtcNow;
        Change(
            s,
            x =>
            {
                x.ZenTableCameras = new(x.ZenTableCameras) { [g.EngineId] = [] };
                x.ZenMenuSpots = new(x.ZenMenuSpots) { [g.EngineId] = [] };
                x.ZenTablesForgotten = new(x.ZenTablesForgotten) { [g.EngineId] = now };
            }
        );
    }

    /// <summary>
    /// Makes a change to <paramref name="s"/> and to the settings file. The file is read again first: the
    /// game may have run for hours since <paramref name="s"/> was loaded, and only this should change.
    /// The change must replace dictionaries, not edit them: another thread may be writing them out.
    /// </summary>
    static void Change(AppSettings s, Action<AppSettings> change)
    {
        lock (Gate)
        {
            change(s);
            var file = AppSettings.LoadFrom(s.SourcePath ?? AppSettings.DefaultPath);
            change(file);
            file.Save();
        }
    }

    /// <summary>Saves what the player set up in the game, from its UEVR log. Safe to call again.</summary>
    public static void ImportFromLog(AppSettings s, ZenGame g, string profileDir)
    {
        if (ZenCamera.ReadLog(Path.Combine(profileDir, "log.txt")) is not var (log, written))
        {
            return;
        }

        // Only what is newer than what's saved: an older log mustn't undo a change made in Setup.
        if (written > Get(s, g).SavedUtc && ZenCamera.FromLog(log) is { } found)
        {
            Set(s, g, found with { SavedUtc = written });
        }

        var spots = Spots(s, g);
        var moved =
            written > s.ZenTablesForgotten.GetValueOrDefault(g.EngineId)
                ? ZenCamera.SpotsFromLog(log).Where(n => spots.GetValueOrDefault(n.Key) != n.Value).ToDictionary()
                : [];
        if (moved.Count > 0)
        {
            var all = spots.ToDictionary();
            foreach (var (level, spot) in moved)
            {
                all[level] = spot;
            }

            Change(s, x => x.ZenMenuSpots = new(x.ZenMenuSpots) { [g.EngineId] = all });
        }

        var saved = Tables(s, g);
        var tables =
            written > s.ZenTablesForgotten.GetValueOrDefault(g.EngineId)
                ? ZenCamera
                    .TablesFromLog(log)
                    .Where(t => !saved.TryGetValue(t.Key, out var old) || written > old.SavedUtc)
                    .ToDictionary(t => t.Key, t => t.Value with { SavedUtc = written })
                : [];
        var known = TableNames(s, g);
        var names = ZenCamera
            .TableNamesFromLog(log)
            .Where(n => known.GetValueOrDefault(n.Key) != n.Value)
            .ToDictionary();
        if (tables.Count == 0 && names.Count == 0)
        {
            return;
        }

        Change(
            s,
            x =>
            {
                x.ZenTableCameras = new(x.ZenTableCameras)
                {
                    [g.EngineId] = Merged(x.ZenTableCameras.GetValueOrDefault(g.EngineId), tables),
                };
                x.ZenTableNames = new(x.ZenTableNames)
                {
                    [g.EngineId] = Merged(x.ZenTableNames.GetValueOrDefault(g.EngineId), names),
                };
            }
        );
    }

    static Dictionary<int, T> Merged<T>(Dictionary<int, T>? old, Dictionary<int, T> added)
    {
        var all = old == null ? new Dictionary<int, T>() : new Dictionary<int, T>(old);
        foreach (var (key, value) in added)
        {
            all[key] = value;
        }

        return all;
    }
}
