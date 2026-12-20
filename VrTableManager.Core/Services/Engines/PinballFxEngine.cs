using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using VrTableManager.Models;

namespace VrTableManager.Services;

public sealed record PfxInstall(string Store, string InstallDir, string LaunchUri);

/// <summary>
/// A Zen Studios Unreal Engine pinball game that plays in VR through UEVR.
/// Pinball FX and Pinball M (now sold as "Pinball FX Midnight") work the same way.
/// </summary>
public sealed record ZenGame(
    string EngineId,
    string Title,
    string SteamAppId,
    string[] EpicNames,
    string DefaultProcessName,
    string HeaderImage
);

public static class ZenGames
{
    public static readonly ZenGame PinballFx = new(
        TableManifest.PinballFx,
        "Pinball FX",
        "2328760",
        ["Pinball FX"],
        "PinballFX-Win64-Shipping",
        "https://cdn.cloudflare.steamstatic.com/steam/apps/2328760/header.jpg"
    );

    // Steam lists app 2337640 as "Pinball FX Midnight"; it launched as Pinball M and Epic may still use that name.
    public static readonly ZenGame PinballM = new(
        TableManifest.PinballM,
        "Pinball M",
        "2337640",
        ["Pinball M", "Pinball FX Midnight"],
        "PinballM-Win64-Shipping",
        "https://cdn.cloudflare.steamstatic.com/steam/apps/2337640/header.jpg"
    );

    public static readonly IReadOnlyList<ZenGame> All = [PinballFx, PinballM];

    public static ZenGame? For(string engineId) => All.FirstOrDefault(g => g.EngineId == engineId);
}

/// <summary>Launches a Zen pinball game with UEVR injected. One instance per game.</summary>
public class ZenUevrEngine(ZenGame game) : IPinballEngine
{
    public ZenGame Game { get; } = game;
    public string Id => Game.EngineId;
    public string DisplayName => $"{Game.Title} (UEVR)";
    public bool SupportsDesktopMode => true;
    public bool ManagesFiles => false;

    public string DescribeSetup(AppSettings s) => PfxSetup.Describe(s, Game);

    public IEnumerable<InstalledTable> ListExtraTables(AppSettings s)
    {
        if (PfxSetup.Detect(Game) is not { } found)
        {
            yield break;
        }

        yield return new InstalledTable(
            new TableManifest
            {
                Engine = Game.EngineId,
                GameName = Game.Title,
                Manufacturer = "Zen Studios",
                ImgUrl = Game.HeaderImage,
                VpxFile = $"{found.Store} — pick your table in the game",
            },
            found.InstallDir,
            found.InstallDir
        );
    }

    public async Task<Process> LaunchAsync(
        AppSettings s,
        InstalledTable table,
        PlayMode mode,
        CancellationToken ct
    )
    {
        // A cabinet plays the game flat, as desktop play does: the game has its own cabinet settings.
        var vr = mode == PlayMode.Vr;
        var found =
            PfxSetup.Detect(Game)
            ?? throw new InvalidOperationException(
                $"{Game.Title} isn't installed (Steam or Epic)."
            );
        var processName = PfxSetup.ResolveProcessName(Game);

        Process? injector = null;
        var startedSteamVr = false;
        if (vr)
        {
            var exe = PfxSetup.InjectorPath(s);
            if (!File.Exists(exe))
            {
                throw new InvalidOperationException("UEVRInjector.exe wasn't found (Setup tab).");
            }
            // Pinball-tuned UEVR settings (level table, menus in front, Quest controllers off).
            // Applied here so launches from the VR lobby get them too.
            if (s.ApplyPinballUevrProfile)
            {
                try
                {
                    UevrPinballProfile.Apply(Game);
                }
                catch
                { /* a locked or unreadable profile shouldn't stop the game */
                }
            }
            // Set the runtime from Setup, so UEVR's own window isn't needed every launch.
            try
            {
                UevrPinballProfile.SetRuntime(Game, s.ZenRuntime);
            }
            catch
            { /* a locked file shouldn't stop the game; UEVR uses what it last had */
            }

            // A game on SteamVR needs it up before the game starts, or the first launch never
            // gets going. Remember that we started it: only then do we close it afterwards.
            if (
                SteamVrSession.Needed(
                    UevrPinballProfile.LastRuntime(Game),
                    SteamVrSession.SteamVrIsActiveOpenXrRuntime()
                ) && !SteamVrSession.IsRunning()
            )
            {
                await SteamVrSession.StartAsync(TimeSpan.FromSeconds(90), ct);
                startedSteamVr = true;
            }
        }

        Process? running = null;
        try
        {
            Process
                .Start(new ProcessStartInfo(found.LaunchUri) { UseShellExecute = true })
                ?.Dispose();

            // The store launcher starts the real game process; wait for it to appear.
            var deadline = DateTime.UtcNow.AddMinutes(3);
            while (running == null && DateTime.UtcNow < deadline)
            {
                var all = Process.GetProcessesByName(processName);
                running = all.FirstOrDefault();
                foreach (var other in all.Skip(1))
                {
                    other.Dispose();
                }

                if (running == null)
                {
                    await Task.Delay(1000, ct);
                }
            }
            if (running == null)
            {
                throw new TimeoutException($"{Game.Title} didn't start within 3 minutes.");
            }

            // Inject only once the game has loaded. Injecting as it starts crashed Pinball FX, or left
            // it running flat behind a black screen that couldn't be closed.
            if (vr)
            {
                Note(await GameReadiness.WaitAsync(running, Game.Title, ct));
                // Attaches to the running game at once, with the runtime it has saved.
                injector = Process.Start(
                    new ProcessStartInfo(PfxSetup.InjectorPath(s), $"--attach={processName}")
                    {
                        WorkingDirectory = s.UevrDir,
                        UseShellExecute = true,
                        // Out of the way unless the user chose to pick the runtime in its window.
                        WindowStyle = s.ZenRuntime is "OpenXR" or "OpenVR"
                            ? ProcessWindowStyle.Minimized
                            : ProcessWindowStyle.Normal,
                    }
                );
            }

            // UEVR's injector stays open after injecting; close it when the game exits. (Own Process handle: the
            // caller disposes the one we return.) In --play mode a foreground thread: the launcher returns once the
            // game exits, and its process would end before a background one closed the injector, leaving it to inject
            // into the next start of the game, VR or not. In the manager a background one, so closing the manager
            // closes it rather than keeping it running, with no window, until the game exits.
            if (injector != null)
            {
                var watch = Process.GetProcessById(running.Id); // throws when the game has already gone
                var closing = injector;
                var closeSteamVr = startedSteamVr;
                new Thread(() =>
                {
                    using (watch)
                    {
                        watch.WaitForExit();
                    }

                    CloseQuietly(closing);
                    closing.Dispose();
                    CloseSteamVrIfStarted(s, closeSteamVr);
                })
                {
                    IsBackground = !PlaySession.IsPlayCommand(
                        Environment.GetCommandLineArgs()[1..]
                    ),
                    Name = "Close UEVR injector",
                }.Start();
                injector = null; // the thread has it now
            }
            return running;
        }
        catch
        {
            // Failed or cancelled, or the game closed at once: the injector mustn't keep waiting for it.
            running?.Dispose();
            CloseQuietly(injector);
            injector?.Dispose();
            CloseSteamVrIfStarted(s, startedSteamVr);
            throw;
        }
    }

    /// <summary>Closes SteamVR when this launch started it and the setting allows.</summary>
    static void CloseSteamVrIfStarted(AppSettings s, bool startedByUs)
    {
        if (!startedByUs || !s.CloseSteamVrOnZenExit)
        {
            return;
        }

        try
        {
            SteamVrSession.Close();
        }
        catch
        { /* leave it open rather than fail the launch */
        }
    }

    /// <summary>Records how long the game took to be ready, so the timing can be checked and tuned.</summary>
    void Note(string what)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(AppSettings.DataDir, "zen-launch.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {Game.Title}: {what}{Environment.NewLine}"
            );
        }
        catch
        { /* a log is never worth failing a launch for */
        }
    }

    static void CloseQuietly(Process? p)
    {
        if (p == null)
        {
            return;
        }

        try
        {
            if (p.HasExited)
            {
                return;
            }

            p.CloseMainWindow();
            if (!p.WaitForExit(5000))
            {
                p.Kill();
            }
        }
        catch
        { /* already gone */
        }
    }
}

public sealed class PinballFxUevrEngine() : ZenUevrEngine(ZenGames.PinballFx);

public sealed class PinballMUevrEngine() : ZenUevrEngine(ZenGames.PinballM);
