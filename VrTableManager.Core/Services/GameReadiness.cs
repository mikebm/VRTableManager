using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VrTableManager.Services;

/// <summary>What a starting game is doing at one moment: bytes read from disk so far and memory in use.</summary>
public readonly record struct LoadSample(long ReadBytes, long MemoryBytes);

/// <summary>
/// Tells when a game has finished loading, so UEVR can be injected straight away but not before.
/// Pinball FX gives no "ready" signal, so this watches it from outside: it has a window, and it
/// has stopped reading from disk and growing in memory.
/// </summary>
public static class GameReadiness
{
    const long QuietReadBytes = 2 * 1024 * 1024;
    const long QuietMemoryChange = 20 * 1024 * 1024;

    /// <summary>One-second steps in a row that must be quiet.</summary>
    public const int QuietSteps = 3;

    /// <summary>Loading has pauses; don't trust a quiet spell this soon after the window appears.</summary>
    public static readonly TimeSpan MinimumAfterWindow = TimeSpan.FromSeconds(5);

    /// <summary>Inject anyway after this long, for a game that never goes quiet (a video menu, say).</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(60);

    /// <summary>True when the last <see cref="QuietSteps"/> one-second steps were all quiet.</summary>
    public static bool IsSettled(IReadOnlyList<LoadSample> samples)
    {
        if (samples.Count <= QuietSteps)
        {
            return false;
        }

        for (var i = samples.Count - QuietSteps; i < samples.Count; i++)
        {
            if (
                samples[i].ReadBytes - samples[i - 1].ReadBytes > QuietReadBytes
                || Math.Abs(samples[i].MemoryBytes - samples[i - 1].MemoryBytes) > QuietMemoryChange
            )
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Waits until <paramref name="game"/> has loaded. Returns a line saying how long it took and
    /// why it stopped waiting. Throws if the game closes first.
    /// </summary>
    public static async Task<string> WaitAsync(Process game, string title, CancellationToken ct)
    {
        var started = Stopwatch.StartNew();
        TimeSpan? windowAt = null;
        var samples = new List<LoadSample>();
        while (started.Elapsed < Longest)
        {
            await Task.Delay(1000, ct);
            game.Refresh();
            if (game.HasExited)
            {
                throw new InvalidOperationException($"{title} closed before VR could start.");
            }
            if (game.MainWindowHandle == IntPtr.Zero)
            {
                continue;
            }

            windowAt ??= started.Elapsed;
            samples.Add(new LoadSample(ReadBytesOf(game), game.WorkingSet64));
            if (started.Elapsed - windowAt >= MinimumAfterWindow && IsSettled(samples))
            {
                return $"loaded after {started.Elapsed.TotalSeconds:0} s (window at {windowAt.Value.TotalSeconds:0} s)";
            }
        }

        return $"still busy after {Longest.TotalSeconds:0} s, injecting anyway (window "
            + (windowAt is { } w ? $"at {w.TotalSeconds:0} s)" : "never seen)");
    }

    /// <summary>Disk bytes the process has read; 0 where Windows won't say, leaving memory to judge by.</summary>
    static long ReadBytesOf(Process p)
    {
        try
        {
            return OperatingSystem.IsWindows() && GetProcessIoCounters(p.Handle, out var io)
                ? (long)io.ReadTransferCount
                : 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);
}
