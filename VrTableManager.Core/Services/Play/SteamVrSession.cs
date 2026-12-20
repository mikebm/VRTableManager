using System.Diagnostics;

namespace VrTableManager.Services;

/// <summary>
/// Starts SteamVR before a UEVR game launch and closes it afterwards, but only when this app
/// started it. SteamVR left running keeps the headset in SteamVR's home after the game closes,
/// where the desktop (and this app) can't be seen.
/// </summary>
public static class SteamVrSession
{
    const string SteamVrAppId = "250820";

    // vrmonitor is SteamVR's status window; the rest are what it runs.
    static readonly string[] ProcessNames =
    [
        "vrmonitor",
        "vrdashboard",
        "vrcompositor",
        "vrserver",
        "vrwebhelper",
        "vrstartup",
    ];

    /// <summary>
    /// True when the game will talk to SteamVR: UEVR was last run with OpenVR, or with OpenXR while
    /// SteamVR is the active OpenXR runtime. Unknown (UEVR hasn't run yet) counts as no.
    /// </summary>
    public static bool Needed(string? lastRuntime, bool steamVrIsActiveOpenXrRuntime) =>
        lastRuntime == "OpenVR" || (lastRuntime == "OpenXR" && steamVrIsActiveOpenXrRuntime);

    public static bool SteamVrIsActiveOpenXrRuntime() =>
        OpenXrRuntimes.List().Any(r => r.IsActive && r.IsSteamVr);

    public static bool IsRunning() => IsProcessRunning("vrserver");

    static bool IsProcessRunning(string name)
    {
        var all = Process.GetProcessesByName(name);
        try
        {
            return all.Length > 0;
        }
        finally
        {
            foreach (var p in all)
            {
                p.Dispose();
            }
        }
    }

    /// <summary>
    /// Starts SteamVR through Steam and waits for its server to come up (plus a short settle).
    /// Throws if it doesn't within <paramref name="timeout"/>.
    /// </summary>
    public static async Task StartAsync(TimeSpan timeout, CancellationToken ct)
    {
        Process
            .Start(
                new ProcessStartInfo($"steam://rungameid/{SteamVrAppId}") { UseShellExecute = true }
            )
            ?.Dispose();

        var deadline = DateTime.UtcNow + timeout;
        while (!IsRunning())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException(
                    $"SteamVR didn't start within {(int)timeout.TotalSeconds} seconds. "
                        + "Start it yourself, check your headset is connected, then launch again."
                );
            }
            await Task.Delay(500, ct);
        }
        // The server being up isn't quite ready to accept a game; give it a moment.
        await Task.Delay(TimeSpan.FromSeconds(4), ct);
    }

    /// <summary>Closes SteamVR: asks its status window to close, then ends whatever is left.</summary>
    public static void Close()
    {
        foreach (var p in Process.GetProcessesByName("vrmonitor"))
        {
            using (p)
            {
                try
                {
                    p.CloseMainWindow();
                    p.WaitForExit(3000);
                }
                catch
                { /* already gone */
                }
            }
        }

        foreach (var name in ProcessNames)
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                using (p)
                {
                    try
                    {
                        if (!p.HasExited)
                        {
                            p.Kill();
                        }
                    }
                    catch
                    { /* already gone, or not ours to end */
                    }
                }
            }
        }
    }
}
