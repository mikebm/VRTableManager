using System.Diagnostics;
using VrTableManager.Services;

namespace VrTableManager;

/// <summary>
/// How long the last start took, step by step, in startup.log beside errors.log: what to ask for when someone says
/// the app is slow to open.
/// </summary>
static class StartupLog
{
    static readonly object Gate = new();
    static Stopwatch? _clock;

    static string LogPath => Path.Combine(AppSettings.DataDir, "startup.log");

    /// <summary>Starts the clock and a new log. Without it (tests, --play) <see cref="Mark"/> does nothing.</summary>
    public static void Begin()
    {
        _clock = Stopwatch.StartNew();
        Write($"{DateTime.Now:s} started", append: false);
    }

    public static void Mark(string step)
    {
        if (_clock is { } clock)
        {
            Write($"{clock.ElapsedMilliseconds, 7} ms  {step}", append: true);
        }
    }

    static void Write(string line, bool append)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppSettings.DataDir);
                if (append)
                {
                    File.AppendAllText(LogPath, line + Environment.NewLine);
                }
                else
                {
                    File.WriteAllText(LogPath, line + Environment.NewLine);
                }
            }
        }
        catch
        { /* only timing: never in the way of starting */
        }
    }
}
