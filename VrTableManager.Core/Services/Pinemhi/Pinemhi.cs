using System.Text.Json;
using System.Text.RegularExpressions;
using VrTableManager.Models;

namespace VrTableManager.Services;

/// <summary>
/// PINemHi (pinemhi.com), an online high-score service for Visual Pinball, installed by the player: which tables
/// use it, what its own settings files say, and the settings this app changes there while a table plays
/// (<see cref="PinemhiSession"/>). The account name and code live only in PINemHi's pinemhi.ini.
/// </summary>
public static partial class Pinemhi
{
    public const string MonitorExe = "pinemhi_rom_monitor.exe";
    public const string Website = "https://www.pinemhi.com/";
    public const string PanelOff = "Off";
    public const string PanelLeft = "Left";
    public const string PanelRight = "Right";

    internal static readonly string[] Needed =
    [
        MonitorExe,
        "PINemHi.exe",
        "PINemHi_Leaderboard.exe",
        "pinemhi.ini",
        "romfind.ini",
    ];

    /// <summary>The folder holds PINemHi.</summary>
    public static bool IsInstall(string? dir) =>
        !string.IsNullOrWhiteSpace(dir) && Needed.All(f => File.Exists(Path.Combine(dir, f)));

    public static string IniPath(string dir) => Path.Combine(dir, "pinemhi.ini");

    /// <summary>Where PINemHi writes the leaderboard files it downloads, and its log.</summary>
    public static string BoardsDir(string dir) => Path.Combine(dir, "PINemHi LeaderBoard");

    public static string LogPath(string dir) =>
        Path.Combine(BoardsDir(dir), "pinemhi_leaderboard_log.txt");

    // ---- Which tables ----

    /// <summary>The switch is on, and this table's own setting (or the setting for all tables) says to use it.</summary>
    public static bool EnabledFor(AppSettings s, TableManifest m) =>
        s.PinemhiEnabled && m.Engine == TableManifest.Vpx && (m.Pinemhi ?? s.PinemhiAllTables);

    static readonly Lock TitleLock = new();
    static (string Dir, DateTime Stamp, Dictionary<string, string> Titles)? titles;

    /// <summary>
    /// ROM name → the title PINemHi's monitor expects in the VPinMAME window ("Attack From Mars (1.13b / S1.1)"),
    /// from the install's romfind.ini. A ROM that isn't there is one PINemHi can't take scores for.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Titles(string dir)
    {
        var path = Path.Combine(dir, "romfind.ini");
        if (!File.Exists(path))
        {
            return new Dictionary<string, string>();
        }

        lock (TitleLock)
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            if (titles is { } cached && cached.Dir == dir && cached.Stamp == stamp)
            {
                return cached.Titles;
            }

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (title, file) in IniFile.ReadSection(path, "romfind"))
            {
                if (file.EndsWith(".nv", StringComparison.OrdinalIgnoreCase))
                {
                    map.TryAdd(file[..^3], title);
                }
            }

            titles = (dir, stamp, map);
            return map;
        }
    }

    /// <summary>
    /// Whether to show a table as using PINemHi: enabled for it, and one of its ROMs is one PINemHi knows. The
    /// launch checks the script's own ROM (<see cref="PinemhiLaunch"/>); this is what's cheap enough for a list.
    /// </summary>
    public static bool Shows(AppSettings s, InstalledTable t) =>
        EnabledFor(s, t.Manifest) && Unsupported(s, t) == null;

    /// <summary>Why PINemHi can't take a table's scores, or null when it can.</summary>
    public static string? Unsupported(AppSettings s, InstalledTable t)
    {
        if (!t.IsVpx)
        {
            return "PINemHi takes Visual Pinball scores only.";
        }

        if (!IsInstall(s.PinemhiDir))
        {
            return "PINemHi's folder isn't set (Setup → Leaderboards).";
        }

        var known = Titles(s.PinemhiDir);
        if (
            t.Manifest.RomNames.Any(known.ContainsKey)
            || RomlessName(t.TablePath) != null
            || PinemhiRomless.ListedName(t.Manifest) != null
        )
        {
            return null;
        }

        var reason =
            t.Manifest.RomNames.Count == 0
                ? "pinemhi.com has no code for this table"
                : $"it doesn't know this table's ROM ({t.Manifest.RomNames[0]})";
        return $"PINemHi doesn't support this table: {reason}. Its scores aren't sent, but are still kept locally.";
    }

    // ---- Tables without a ROM ----

    static readonly Dictionary<string, (DateTime Stamp, string? Name)> Romless = new(
        StringComparer.OrdinalIgnoreCase
    );

    /// <summary>
    /// The name a table's script hands PINemHi's romsub.exe, the way a table without a ROM reports its scores
    /// (pinemhi.com's code for such tables); null when its script doesn't. Reads the script VPX would play: the .vbs
    /// beside the table, else the table's own.
    /// </summary>
    public static string? RomlessName(string vpx)
    {
        try
        {
            var sidecar = VrRoomSwitch.ScriptPath(vpx);
            var source = File.Exists(sidecar) ? sidecar : vpx;
            if (!File.Exists(source))
            {
                return null;
            }

            var stamp = File.GetLastWriteTimeUtc(source);
            lock (Romless)
            {
                if (Romless.TryGetValue(vpx, out var cached) && cached.Stamp == stamp)
                {
                    return cached.Name;
                }
            }

            // Our own copy of PINemHi's code is left out: it's not the table's call to romsub.exe.
            var name = RomlessNameIn(
                PinemhiRomless.Without(
                    source == vpx ? RomAudio.Script(vpx) : File.ReadAllText(sidecar)
                )
            );
            lock (Romless)
            {
                Romless[vpx] = (stamp, name);
            }

            return name;
        }
        catch (Exception) // not a table file, or one that can't be read now
        {
            return null;
        }
    }

    internal static string? RomlessNameIn(string script)
    {
        var code = ScriptText.WithoutComments(script);
        var call = RomsubCall().Match(code);
        if (!call.Success)
        {
            return null;
        }

        if (call.Groups["literal"].Success)
        {
            return call.Groups["literal"].Value;
        }

        var variable = Regex.Escape(call.Groups["variable"].Value);
        var set = Regex.Match(
            code,
            $@"\b{variable}[ \t]*=[ \t]*""(?<name>[A-Za-z0-9_\-]+)""",
            RegexOptions.IgnoreCase
        );
        return set.Success ? set.Groups["name"].Value : null;
    }

    // shell.run "romsub " & fakerom, 0   or   shell.run "romsub tna", 0
    [GeneratedRegex(
        @"\.run[ \t(]*""romsub(?:\.exe)?(?:[ \t]+(?<literal>[A-Za-z0-9_\-]+)""|[ \t]*""[ \t]*&[ \t]*(?<variable>\w+))",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex RomsubCall();

    // ---- Account ----

    public static (string Name, bool HasCode) Account(string dir)
    {
        var user = IniFile.ReadSection(IniPath(dir), "user");
        string Value(string key) =>
            user.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value
            ?? "";
        return (Value("name"), Value("code").Length > 0);
    }

    /// <summary>Writes the account into PINemHi's own settings; an empty code keeps the one that's there.</summary>
    public static void SetAccount(string dir, string name, string code)
    {
        List<(string, string)> values = [("name", name.Trim())];
        if (!string.IsNullOrWhiteSpace(code))
        {
            values.Add(("code", code.Trim()));
        }

        WriteIni(IniPath(dir), "user", values);
    }

    /// <summary>One value from PINemHi's settings; empty when it isn't there.</summary>
    public static string Setting(string dir, string section, string key) =>
        Value(IniPath(dir), section, key);

    /// <summary>Writes values the player chose into PINemHi's settings, in the form its programs read.</summary>
    public static void SetSettings(
        string dir,
        string section,
        IEnumerable<(string Key, string Value)> values
    ) => WriteIni(IniPath(dir), section, values);

    // ---- A problem the last game ran into ----

    static string ProblemPath => Path.Combine(AppSettings.DataDir, "pinemhi-problem.txt");

    /// <summary>What kept PINemHi from running in the last game, for Setup to show; null when it ran fine.</summary>
    public static string? Problem()
    {
        try
        {
            return File.Exists(ProblemPath) ? File.ReadAllText(ProblemPath).Trim() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Notes a problem for Setup to show, or clears it with null.</summary>
    public static void SetProblem(string? text)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                File.Delete(ProblemPath);
            }
            else
            {
                File.WriteAllText(ProblemPath, text);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---- Settings changed while a table plays ----

    /// <summary>
    /// PINemHi's monitor takes its hotkeys away from every program while it runs, and it runs while a table plays.
    /// These keys are on no keyboard, so nothing the player presses is swallowed. (F3 is fixed in the monitor.)
    /// </summary>
    static readonly (string Section, string Key, string Value)[] WhilePlaying =
    [
        ("keys", "key", "F13"),
        ("keys", "challengekey", "F14"),
        ("keys", "weeklychallengekey", "F15"),
        ("keys", "5min_key", "F16"),
        ("keys", "pinupsystem_exit_key", "F17"),
        ("keys", "send_button", "F18"),
        ("display", "on_at_start", "0"), // no popup over the game
        ("display", "autorotate", "0"),
    ];

    public sealed record Change(string Section, string Key, string Before, string Written);

    /// <param name="Restart">The player had the monitor running, so it's started again afterwards.</param>
    public sealed record Changes(string Dir, List<Change> Values, bool Restart = false);

    static string StatePath => Path.Combine(AppSettings.DataDir, "pinemhi-session.json");

    static string Value(string ini, string section, string key) =>
        IniFile
            .ReadSection(ini, section)
            .FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            .Value
        ?? "";

    /// <summary>
    /// Points PINemHi at a table's nvram folder for one game, with the rest of <see cref="WhilePlaying"/>. What the
    /// player had is noted first, so <see cref="RestoreSettings"/> can put it back even after a crash.
    /// </summary>
    public static void ApplySettings(
        string dir,
        string? nvramDir,
        bool restart = false,
        string? userDir = null
    )
    {
        RestoreSettings();
        var ini = IniPath(dir);
        var backup = ini + ".vrtm-backup";
        if (!File.Exists(backup))
        {
            File.Copy(ini, backup);
        }

        static string Folder(string path) => // PINemHi wants the slash
            Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar;
        List<(string, string, string)> wanted = [.. WhilePlaying];
        // With no nvram folder of its own to set, the player's stays, written again so that it's readable.
        wanted.Add(
            ("paths", "VP", nvramDir != null ? Folder(nvramDir) : Value(ini, "paths", "VP"))
        );

        // Where a table without a ROM writes its score.
        if (userDir != null)
        {
            wanted.Add(("paths", "USER", Folder(userDir)));
        }

        var changes = wanted
            .Select(x => new Change(x.Item1, x.Item2, Value(ini, x.Item1, x.Item2), x.Item3))
            .Where(c => c.Before != c.Written)
            .ToList();
        SafeFile.WriteAllText(
            StatePath,
            JsonSerializer.Serialize(new Changes(dir, changes, restart))
        );
        // Every wanted key, changed or not: that also mends a line left as "Key = value".
        foreach (var section in wanted.GroupBy(x => x.Item1))
        {
            WriteIni(ini, section.Key, section.Select(x => (x.Item2, x.Item3)));
        }
    }

    /// <summary>
    /// Writes into PINemHi's settings. Its own programs read nothing from "USER = path", so no spaces around "=".
    /// </summary>
    static void WriteIni(string ini, string section, IEnumerable<(string, string)> values) =>
        IniFile.SetMany(ini, section, values, spaced: false);

    /// <summary>The install the last <see cref="ApplySettings"/> still has settings changed in, or null.</summary>
    public static string? ChangedDir() => ReadState()?.Dir;

    /// <summary>Whether the unfinished session stopped a monitor the player had running.</summary>
    public static bool RestartNeeded() => ReadState()?.Restart == true;

    /// <summary>Puts PINemHi's settings back; one changed since (by the player, or PINemHi) is left as it is.</summary>
    public static void RestoreSettings()
    {
        if (ReadState() is not { } state)
        {
            return;
        }

        var ini = IniPath(state.Dir);
        if (File.Exists(ini))
        {
            foreach (var section in state.Values.GroupBy(c => c.Section))
            {
                var back = section
                    .Where(c => Value(ini, c.Section, c.Key) == c.Written)
                    .Select(c => (c.Key, c.Before))
                    .ToList();
                if (back.Count > 0)
                {
                    WriteIni(ini, section.Key, back);
                }
            }
        }

        File.Delete(StatePath);
    }

    static Changes? ReadState()
    {
        try
        {
            return File.Exists(StatePath)
                ? JsonSerializer.Deserialize<Changes>(File.ReadAllText(StatePath))
                : null;
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return null;
        }
    }
}
