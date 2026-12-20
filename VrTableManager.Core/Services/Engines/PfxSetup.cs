using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using VrTableManager.Models;

namespace VrTableManager.Services;

/// <summary>
/// Pinball FX / Pinball M in VR through UEVR (github.com/praydog/UEVR).
///
/// What's automated: find the game (Steam or Epic), start UEVRInjector.exe with
/// --attach=&lt;game&gt;-Win64-Shipping (it waits for the game, then injects), start the game,
/// and close the injector when the game exits.
///
/// What isn't possible: these games have no command line to open a specific table, and owned
/// tables (DLC) aren't listed anywhere on disk, so each game shows up as one entry and you
/// pick the table inside it. The injector's OpenXR/OpenVR choice is a setting it remembers
/// from its own window; there's no command-line flag for it.
/// </summary>
public static partial class PfxSetup
{
    // Pinball FX values, kept for existing callers.
    public static string SteamAppId => ZenGames.PinballFx.SteamAppId;
    public static string ProcessName => ZenGames.PinballFx.DefaultProcessName;
    public static string HeaderImage => ZenGames.PinballFx.HeaderImage;

    /// <summary>UEVR keeps one profile folder per game, named after the game's process.</summary>
    public static string ProfileDirFor(ZenGame g) =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "UnrealVRMod",
            ResolveProcessName(g)
        );

    public static string ProfileDir => ProfileDirFor(ZenGames.PinballFx);

    public static bool HasProfileFor(ZenGame g)
    {
        var dir = ProfileDirFor(g);
        return Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any();
    }

    public static bool HasProfile => HasProfileFor(ZenGames.PinballFx);

    public static PfxInstall? Detect(ZenGame? g = null)
    {
        g ??= ZenGames.PinballFx;
        return OperatingSystem.IsWindows() ? DetectSteam(g) ?? DetectEpic(g) : null;
    }

    /// <summary>
    /// The game's real process name, read from its install (…\Binaries\Win64\&lt;name&gt;-Win64-Shipping.exe),
    /// so UEVR attaches to the right process even if Zen renames it. Falls back to the usual name.
    /// </summary>
    public static string ResolveProcessName(ZenGame g)
    {
        if (Detect(g) is not { } inst)
        {
            return g.DefaultProcessName;
        }

        return ProcessNames.GetOrAdd(
            inst.InstallDir,
            dir => FindShippingExe(dir) ?? g.DefaultProcessName
        );
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<
        string,
        string
    > ProcessNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Unreal layout: &lt;install&gt;\&lt;Project&gt;\Binaries\Win64\&lt;Project&gt;-Win64-Shipping.exe (only that folder is searched; installs are huge).</summary>
    public static string? FindShippingExe(string installDir)
    {
        try
        {
            foreach (var project in Directory.EnumerateDirectories(installDir))
            {
                var bin = Path.Combine(project, "Binaries", "Win64");
                if (!Directory.Exists(bin))
                {
                    continue;
                }

                var exe = Directory.EnumerateFiles(bin, "*-Win64-Shipping.exe").FirstOrDefault();
                if (exe != null)
                {
                    return Path.GetFileNameWithoutExtension(exe);
                }
            }
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or ArgumentException) // ArgumentException: an empty or malformed install folder in a store manifest
        { /* unreadable folder: use the default */
        }
        return null;
    }

    // ---- Steam ---------------------------------------------------------------

    static PfxInstall? DetectSteam(ZenGame g)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        string? steam;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Valve\Steam"
            );
            steam = (key?.GetValue("SteamPath") as string)?.Replace('/', '\\');
        }
        catch
        {
            return null;
        }
        if (steam == null)
        {
            return null;
        }

        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        var libraries = File.Exists(vdf) ? ParseLibraryFolders(File.ReadAllText(vdf)) : [];
        if (!libraries.Contains(steam, StringComparer.OrdinalIgnoreCase))
        {
            libraries.Insert(0, steam);
        }

        foreach (var lib in libraries)
        {
            var acf = Path.Combine(lib, "steamapps", $"appmanifest_{g.SteamAppId}.acf");
            if (!File.Exists(acf))
            {
                continue;
            }

            var dir = ParseInstallDir(File.ReadAllText(acf));
            if (dir == null)
            {
                continue;
            }

            var full = Path.Combine(lib, "steamapps", "common", dir);
            if (Directory.Exists(full))
            {
                return new PfxInstall("Steam", full, $"steam://rungameid/{g.SteamAppId}");
            }
        }
        return null;
    }

    public static List<string> ParseLibraryFolders(string vdf) =>
        PathRegex().Matches(vdf).Select(m => m.Groups[1].Value.Replace(@"\\", @"\")).ToList();

    public static string? ParseInstallDir(string acf) =>
        InstallDirRegex().Match(acf) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex PathRegex();

    [GeneratedRegex("\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex InstallDirRegex();

    // ---- Epic ----------------------------------------------------------------

    static PfxInstall? DetectEpic(ZenGame g)
    {
        var manifests = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic",
            "EpicGamesLauncher",
            "Data",
            "Manifests"
        );
        if (!Directory.Exists(manifests))
        {
            return null;
        }

        foreach (var item in Directory.EnumerateFiles(manifests, "*.item"))
        {
            try
            {
                if (ParseEpicManifest(File.ReadAllText(item), g) is { } found)
                {
                    return found;
                }
            }
            catch
            { /* unreadable manifest: skip */
            }
        }
        return null;
    }

    public static PfxInstall? ParseEpicManifest(string json, ZenGame? g = null)
    {
        g ??= ZenGames.PinballFx;
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string? Get(string name) => r.TryGetProperty(name, out var v) ? v.GetString() : null;
        // Exact names only: "Pinball FX" must not match Pinball FX2/FX3 (not Unreal games) or "Pinball FX Midnight".
        var name = Get("DisplayName")?.Trim();
        if (!g.EpicNames.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var dir = Get("InstallLocation");
        if (string.IsNullOrEmpty(dir))
        {
            return null;
        }

        var uri =
            $"com.epicgames.launcher://apps/{Get("CatalogNamespace")}%3A{Get("CatalogItemId")}%3A{Get("AppName")}?action=launch&silent=true";
        return new PfxInstall("Epic", dir, uri);
    }

    // ---- UEVR ----------------------------------------------------------------

    public static string InjectorPath(AppSettings s) => Path.Combine(s.UevrDir, "UEVRInjector.exe");

    public static IEnumerable<string> UevrCandidateDirs()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(home, "VPinball", "UEVR");
        yield return Path.Combine(home, "Downloads", "UEVR");
        yield return Path.Combine(home, "Documents", "UEVR");
        yield return @"C:\UEVR";
        yield return @"C:\Games\UEVR";
    }

    public static string? AutoDetectUevr() =>
        UevrCandidateDirs().FirstOrDefault(d => File.Exists(Path.Combine(d, "UEVRInjector.exe")));

    /// <summary>Unpacks a downloaded UEVR profile zip into %APPDATA%\UnrealVRMod\&lt;game process&gt;.</summary>
    public static void ImportProfile(string zip, ZenGame? g = null)
    {
        g ??= ZenGames.PinballFx;
        var target = ProfileDirFor(g);
        var tmp = Path.Combine(
            Path.GetTempPath(),
            "vrtm-uevr-" + Guid.NewGuid().ToString("N")[..8]
        );
        try
        {
            TableInstaller.Extract(zip, tmp);
            // Profiles are zipped either flat or inside a folder named after the game exe.
            var root = tmp;
            var entries = Directory.GetFileSystemEntries(tmp);
            if (entries.Length == 1 && Directory.Exists(entries[0]))
            {
                root = entries[0];
            }

            Directory.CreateDirectory(target);
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(target, Path.GetRelativePath(root, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest, overwrite: true);
            }
        }
        finally
        {
            try
            {
                Directory.Delete(tmp, true);
            }
            catch { } // best-effort cleanup of a temp leftover
        }
    }

    public static string Describe(AppSettings s, ZenGame? g = null)
    {
        g ??= ZenGames.PinballFx;
        if (!OperatingSystem.IsWindows())
        {
            return $"{g.Title} + UEVR is Windows-only.";
        }

        var game = Detect(g);
        var parts = new List<string>
        {
            game == null
                ? $"{g.Title} not found (Steam or Epic)."
                : $"{g.Title} found ({game.Store}).",
            File.Exists(InjectorPath(s))
                ? "UEVR found."
                : "UEVR not found. Install it from Updates above, or choose its folder.",
        };
        if (game != null)
        {
            parts.Add(
                HasProfileFor(g)
                    ? $"{g.Title} UEVR profile installed."
                    : $"No UEVR profile for {g.Title} yet (optional, but recommended)."
            );
        }

        return string.Join(" ", parts);
    }
}
