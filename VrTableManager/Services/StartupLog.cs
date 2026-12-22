using System.Diagnostics;
using VrTableManager.Services;

namespace VrTableManager;

/// <summary>
/// How long the last start took, step by step, in startup.log beside errors.log: what to ask for when someone says
/// the app is slow to open. Times are from when Windows started the program. The start before is kept as
/// startup-previous.log, so opening the app again doesn't lose a slow one.
/// </summary>
static class StartupLog
{
    static readonly object Gate = new();
    static Stopwatch? _clock;

    /// <summary>How long the program had been running when the clock started: loading it and .NET.</summary>
    static long _before;

    static string LogPath => Path.Combine(AppSettings.DataDir, "startup.log");

    /// <summary>Starts the clock and a new log. Without it (tests, --play) <see cref="Mark"/> does nothing.</summary>
    public static void Begin()
    {
        _clock = Stopwatch.StartNew();
        try
        {
            using var process = Process.GetCurrentProcess();
            _before = (long)(DateTime.Now - process.StartTime).TotalMilliseconds;
        }
        catch
        { /* times then start with the app's code */
        }
        try
        {
            if (File.Exists(LogPath))
            {
                File.Move(
                    LogPath,
                    Path.Combine(AppSettings.DataDir, "startup-previous.log"),
                    overwrite: true
                );
            }
        }
        catch
        { /* the old one is written over */
        }
        Write($"{DateTime.Now:s} started", append: false);
        Mark("app code running");
    }

    public static void Mark(string step)
    {
        if (_clock is { } clock)
        {
            Write($"{_before + clock.ElapsedMilliseconds, 7} ms  {step}", append: true);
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
