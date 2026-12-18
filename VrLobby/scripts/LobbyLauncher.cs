using System.Diagnostics;
using Godot;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrLobby;

/// <summary>
/// Hands a table to VR Table Manager's headless play mode (<c>VrTableManager.exe --play</c>), which
/// launches it with the same engine code as the manager's Play button, waits for it to exit and starts
/// this lobby again. The lobby then quits, ending its OpenXR session so the table gets the headset.
/// </summary>
public static class LobbyLauncher
{
    public static string? FindManagerExe(AppSettings s)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(s.ManagerExe))
        {
            candidates.Add(s.ManagerExe);
        }
        // Exported lobby: a release ships it in VrLobby\bin next to the manager (VrLobby before 0.12).
        var exeDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? "";
        candidates.Add(Path.Combine(exeDir, "..", "..", "VrTableManager.exe"));
        candidates.Add(Path.Combine(exeDir, "..", "VrTableManager.exe"));
        candidates.Add(Path.Combine(exeDir, "VrTableManager.exe"));
        // Running from source: the manager's build output next to this project.
        var repo = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), ".."));
        foreach (var config in new[] { "Release", "Debug" })
        {
            candidates.Add(
                Path.Combine(repo, "VrTableManager", "bin", config, "net10.0", "VrTableManager.exe")
            );
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>Checks the engine is set up before the lobby quits, so problems show in VR instead of silently.</summary>
    public static string? CheckReady(LobbyTable t, AppSettings s) =>
        t.Engine switch
        {
            TableManifest.Vpx when VpxSetup.FindExe(s) == null =>
                "Visual Pinball X isn't installed. Install it from VR Table Manager's Setup tab.",
            TableManifest.FuturePinball when !File.Exists(FpSetup.LoaderPath(s, vr: !Cabinet)) =>
                $"{(Cabinet ? "BAM" : "BAM-OpenVR")}'s FPLoader.exe wasn't found. Install it from VR Table Manager's Setup tab.",
            TableManifest.PinballFx
            or TableManifest.PinballM
                when ZenGames.For(t.Engine) is { } g && PfxSetup.Detect(g) == null =>
                $"{g.Title} isn't installed (Steam or Epic).",
            TableManifest.PinballFx
            or TableManifest.PinballM when !Cabinet && !File.Exists(PfxSetup.InjectorPath(s)) =>
                "UEVR wasn't found. Install it from VR Table Manager's Setup tab.",
            _ => null,
        };

    /// <summary>Whether this lobby was started for a cabinet's screens (CabinetLobby), which a restart keeps.</summary>
    public static bool Cabinet { get; } =
        OS.GetCmdlineUserArgs().Contains("--" + CabinetLobby.Flag);

    /// <summary>How to start this lobby again: an exported build, or the Godot editor binary with --path.</summary>
    public static (string Exe, List<string> Args) ReturnCommand(
        string selectId,
        string? settingsPath,
        string? statePath
    )
    {
        var userArgs = new List<string> { "--select=" + selectId };
        if (!string.IsNullOrEmpty(settingsPath))
        {
            userArgs.Add("--settings=" + settingsPath);
        }

        if (!string.IsNullOrEmpty(statePath))
        {
            userArgs.Add("--state=" + statePath);
        }

        var args = CabinetLobby.Args(
            OS.HasFeature("template") ? null : ProjectSettings.GlobalizePath("res://"),
            Cabinet,
            [.. userArgs]
        );

        return (OS.GetExecutablePath(), args);
    }

    /// <summary>Starts a fresh lobby on <paramref name="selectId"/> (the caller then quits). Null when it started, otherwise why not.</summary>
    public static string? Restart(string selectId, string? settingsPath, string? statePath)
    {
        var (exe, args) = ReturnCommand(selectId, settingsPath, statePath);
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        try
        {
            Process.Start(psi);
            return null;
        }
        catch (Exception e)
        {
            return e.Message;
        }
    }

    /// <summary>The "--play" process <see cref="Launch"/> last started.</summary>
    public static Process? Last { get; private set; }

    /// <summary>
    /// Returns null when the manager was started, otherwise an error to show. With a <paramref name="statusPath"/>,
    /// the manager reports on the launch there (<see cref="PlayStatus"/>) while the lobby shows its loading screen,
    /// and doesn't start a second lobby if this one is still open when the table exits.
    /// </summary>
    public static string? Launch(
        LobbyTable t,
        AppSettings s,
        string? settingsPath,
        string? statePath,
        string? statusPath = null
    )
    {
        if (CheckReady(t, s) is { } problem)
        {
            return problem;
        }

        var manager = FindManagerExe(s);
        if (manager == null)
        {
            return "VR Table Manager wasn't found. Open it once so the lobby can find it.";
        }

        var (retExe, retArgs) = ReturnCommand(t.Id, settingsPath, statePath);
        var psi = new ProcessStartInfo(manager)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(manager)!,
        };
        if (statusPath != null)
        {
            PlayStatus.Clear(statusPath); // only this launch's news counts
        }

        var lobbyPid = statusPath != null ? OS.GetProcessId() : 0;
        foreach (
            var a in PlaySession.BuildArgs(
                t.Id,
                Cabinet ? PlayMode.Cabinet : PlayMode.Vr,
                settingsPath,
                retExe,
                retArgs,
                statusPath,
                lobbyPid
            )
        )
        {
            psi.ArgumentList.Add(a);
        }

        try
        {
            Last = Process.Start(psi);
            return null;
        }
        catch (Exception e)
        {
            return "Couldn't start VR Table Manager: " + e.Message;
        }
    }
}
