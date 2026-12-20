using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class PlaySessionTests : SmokeBase
{
    [Fact]
    public async Task HeadlessPlayModeAndLoadingScreen()
    {
        var root = Smoke.NewRoot();
        var fx = LobbyFixture.Create(Path.Combine(root, "lobby"));
        var lobbySettings = AppSettings.LoadFrom(fx.Settings);
        var lib = LobbyLibrary
            .Load(lobbySettings)
            .Where(t => ZenGames.For(t.Engine) == null)
            .ToList();
        var mmT = lib.Single(t => t.Id == fx.MedievalMadness);
        var lobbyState = LobbyState.Load(Path.Combine(root, "lobby-state.json"));

        // 9. Headless play mode the lobby uses: launch through the engine, wait for exit, start the lobby again.
        //    A harmless system exe stands in for VPX and for the lobby.
        var playArgs = PlaySession.BuildArgs(
            fx.MedievalMadness,
            PlayMode.Vr,
            fx.Settings,
            @"C:\Lobby Dir\lobby.exe",
            ["--", "--select=C:\\T (1)\\x.vpx"]
        );
        var parsed = PlaySession.Parse([.. playArgs]);
        Check(
            parsed.TablePath == fx.MedievalMadness
                && parsed.Mode == PlayMode.Vr
                && parsed.SettingsPath == fx.Settings
                && parsed.ReturnExe == @"C:\Lobby Dir\lobby.exe"
                && parsed.ReturnArgs.SequenceEqual(["--", "--select=C:\\T (1)\\x.vpx"]),
            "play args round-trip"
        );
        var stand = Path.Combine(Environment.SystemDirectory, "where.exe");
        File.Copy(stand, Path.Combine(fx.VpxDir, "VPinballX_BGFX64.exe"), overwrite: true);

        // Find the repo from the test's own folder, or from the current folder when built elsewhere (-o).
        string? FindRepo(string? start)
        {
            while (start != null && !Directory.Exists(Path.Combine(start, "VrTableManager.Core")))
            {
                start = Path.GetDirectoryName(start);
            }

            return start;
        }
        var repo = FindRepo(AppContext.BaseDirectory) ?? FindRepo(Directory.GetCurrentDirectory());

        // VRTM_MANAGER_EXE: a manager built elsewhere (-o), e.g. while the usual build output is locked by a running copy.
        var managerExe = Environment.GetEnvironmentVariable("VRTM_MANAGER_EXE")
            is { Length: > 0 } builtElsewhere
            ? builtElsewhere
            : Path.Combine(
                repo!,
                "VrTableManager",
                "bin",
                "Debug",
                "net10.0",
                "VrTableManager.exe"
            );
        var logBefore = File.Exists(PlaySession.LogPath)
            ? File.ReadAllLines(PlaySession.LogPath).Length
            : 0;
        var psi = new System.Diagnostics.ProcessStartInfo(managerExe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (
            var a in PlaySession.BuildArgs(
                fx.MedievalMadness,
                PlayMode.Vr,
                fx.Settings,
                stand,
                ["/Q", "where.exe"]
            )
        )
        {
            psi.ArgumentList.Add(a);
        }

        using (var play = System.Diagnostics.Process.Start(psi)!)
        {
            await play.WaitForExitAsync();
            Check(play.ExitCode == 0, "VrTableManager.exe --play exits cleanly");
        }
        var newLog = File.ReadAllLines(PlaySession.LogPath).Skip(logBefore).ToList();
        newLog.ForEach(l => Console.WriteLine("   log: " + l));
        Check(
            newLog.Any(l => l.Contains("start Visual Pinball X") && l.Contains("mode=Vr"))
                && newLog.Any(l => l.Contains("table exited"))
                && newLog.Any(l => l.Contains("returned to")),
            "launches through the VPX engine, waits for exit, then starts the lobby again"
        );
        Check(
            File.ReadAllText(VpxSetup.VrIniPath(lobbySettings)).Contains("AskToTurnOn = 0"),
            "VR ini written for the lobby launch"
        );
        {
            // VR: VPX's ScoreView plugin stays off (VPX 10.9 closed while loading it in VR).
            var vrIni = IniFile.Read(VpxSetup.VrIniPath(lobbySettings));
            VpxSetup.EnsureDesktopIni(lobbySettings);
            var deskIni = IniFile.Read(VpxSetup.DesktopIniPath(lobbySettings));
            Check(
                vrIni.GetValueOrDefault(("Plugin.ScoreView", "Enable")) == "0"
                    && string.IsNullOrEmpty(
                        deskIni.GetValueOrDefault(("Plugin.ScoreView", "Enable"))
                    ),
                "VR ini keeps VPX's ScoreView plugin off (it closed VPX 10.9 in VR); the desktop ini leaves it alone"
            );
        }

        // 9b. The lobby's loading screen: the launch reports through a status file, and a lobby that's still open
        //     (still on its loading screen when the table exits) isn't started a second time. This test process
        //     stands in for the open lobby.
        {
            var statusFile = PlayStatus.PathBeside(fx.Settings);
            var withStatus = PlaySession.Parse([
                .. PlaySession.BuildArgs(
                    fx.MedievalMadness,
                    PlayMode.Vr,
                    fx.Settings,
                    stand,
                    [],
                    statusFile,
                    4242
                ),
            ]);
            Check(
                withStatus.StatusPath == statusFile
                    && withStatus.LobbyPid == 4242
                    && withStatus.ReturnExe == stand,
                "status and lobby pid args round-trip"
            );
            Check(
                PlaySession.Parse([
                    .. PlaySession.BuildArgs(fx.MedievalMadness, PlayMode.Vr, null, null, []),
                ])
                    is { StatusPath: null, LobbyPid: 0 },
                "no status or lobby pid unless asked for"
            );
            PlayStatus.Write(statusFile, PlayStatus.Failed, "boom");
            Check(
                PlayStatus.Read(statusFile) is { State: PlayStatus.Failed, Message: "boom" },
                "status file round-trip"
            );
            PlayStatus.Clear(statusFile);
            Check(PlayStatus.Read(statusFile) == null, "status file cleared before a launch");

            var mark = File.ReadAllLines(PlaySession.LogPath).Length;
            var waitPsi = new System.Diagnostics.ProcessStartInfo(managerExe)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (
                var a in PlaySession.BuildArgs(
                    fx.MedievalMadness,
                    PlayMode.Vr,
                    fx.Settings,
                    stand,
                    ["/Q", "where.exe"],
                    statusFile,
                    Environment.ProcessId
                )
            )
            {
                waitPsi.ArgumentList.Add(a);
            }

            using (var play = System.Diagnostics.Process.Start(waitPsi)!)
            {
                await play.WaitForExitAsync();
            }

            var waitLog = File.ReadAllLines(PlaySession.LogPath).Skip(mark).ToList();
            Check(
                PlayStatus.Read(statusFile)?.State == PlayStatus.Exited,
                "status says the table exited"
            );
            Check(
                waitLog.Any(l => l.Contains("lobby still open"))
                    && !waitLog.Any(l => l.Contains("returned to")),
                "an open lobby isn't started again"
            );

            mark = File.ReadAllLines(PlaySession.LogPath).Length;
            var badPsi = new System.Diagnostics.ProcessStartInfo(managerExe)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (
                var a in PlaySession.BuildArgs(
                    Path.Combine(root, "no such table.vpx"),
                    PlayMode.Vr,
                    fx.Settings,
                    null,
                    [],
                    statusFile,
                    Environment.ProcessId
                )
            )
            {
                badPsi.ArgumentList.Add(a);
            }

            using (var play = System.Diagnostics.Process.Start(badPsi)!)
            {
                await play.WaitForExitAsync();
            }

            Check(
                PlayStatus.Read(statusFile) is { State: PlayStatus.Failed } bad
                    && bad.Message.Contains("Table not found"),
                "status says why a launch failed"
            );
        }
    }
}
