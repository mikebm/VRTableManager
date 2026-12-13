using System.Globalization;
using System.Text.RegularExpressions;

namespace VrTableManager.Services;

/// <summary>
/// Where the player stands in one of Zen's games, as the camera script (vrtm_camera.lua) keeps it: how the
/// camera behaves, and the player's height, turn and forward offsets (game units, about cm, and degrees).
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
        };
    }

    // What the script logs after a button press. Its "loaded" line is worded differently, so a session in
    // which nothing was pressed changes nothing.
    static readonly Regex LogLine = new(
        @"VRTM camera: (cuts|locked|off), height (-?\d{1,6}), turn (-?\d{1,6}), forward (-?\d{1,6})\s*$",
        RegexOptions.Multiline
    );

    /// <summary>The last placement logged in <paramref name="log"/>, or null when there is none.</summary>
    public static ZenCamera? FromLog(string log)
    {
        var last = LogLine.Matches(log).LastOrDefault();
        if (last == null)
        {
            return null;
        }

        int Number(int group) => int.Parse(last.Groups[group].Value, CultureInfo.InvariantCulture);
        return new ZenCamera
        {
            Mode = last.Groups[1].Value,
            Height = Number(2),
            Turn = Number(3),
            Forward = Number(4),
        }.Normalized();
    }

    /// <summary>
    /// The placement from a UEVR log written after <paramref name="current"/> was chosen, or null when the
    /// log is missing, older, unreadable or has none.
    /// </summary>
    public static ZenCamera? FromLogFile(string logPath, ZenCamera current)
    {
        try
        {
            if (!File.Exists(logPath))
            {
                return null;
            }

            var written = File.GetLastWriteTimeUtc(logPath);
            if (written <= current.SavedUtc)
            {
                return null;
            }

            // UEVR may still have it open.
            using var stream = new FileStream(
                logPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete
            );
            using var reader = new StreamReader(stream);
            return FromLog(reader.ReadToEnd()) is { } found
                ? found with
                {
                    SavedUtc = written,
                }
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Each game's saved placement in the app's settings.</summary>
public static class ZenCameraStore
{
    static readonly Lock Gate = new();

    public static ZenCamera Get(AppSettings s, ZenGame g) =>
        (s.ZenCameras.GetValueOrDefault(g.EngineId) ?? new ZenCamera()).Normalized();

    /// <summary>
    /// Keeps a placement. The settings file is read again first: the game may have run for hours since
    /// <paramref name="s"/> was loaded, and only this value should change.
    /// </summary>
    public static void Set(AppSettings s, ZenGame g, ZenCamera camera)
    {
        lock (Gate)
        {
            camera = camera.Normalized();
            // Replaced, not edited: another thread may be writing these settings out.
            s.ZenCameras = new(s.ZenCameras) { [g.EngineId] = camera };
            var file = AppSettings.LoadFrom(s.SourcePath ?? AppSettings.DefaultPath);
            file.ZenCameras[g.EngineId] = camera;
            file.Save();
        }
    }

    /// <summary>Saves what the player set up in the game, from its UEVR log. Safe to call again.</summary>
    public static void ImportFromLog(AppSettings s, ZenGame g, string profileDir)
    {
        if (ZenCamera.FromLogFile(Path.Combine(profileDir, "log.txt"), Get(s, g)) is { } found)
        {
            Set(s, g, found);
        }
    }
}
