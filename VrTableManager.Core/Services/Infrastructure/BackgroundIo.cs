using System.Runtime.InteropServices;

namespace VrTableManager.Services;

/// <summary>
/// Runs disk work that nobody is waiting for at Windows' background priority. Its reads then wait for every other
/// read, so on a hard disk they don't hold up the table scan, card pictures or a table starting.
/// </summary>
public static class BackgroundIo
{
    const int ThreadModeBackgroundBegin = 0x00010000,
        ThreadModeBackgroundEnd = 0x00020000;

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll")]
    static extern bool SetThreadPriority(IntPtr thread, int priority);

    /// <summary>Runs <paramref name="work"/> on a pool thread at background priority, and puts the thread back after.</summary>
    public static Task<T> Run<T>(Func<T> work) =>
        Task.Run(() =>
        {
            var lowered =
                OperatingSystem.IsWindows()
                && SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundBegin);
            try
            {
                return work();
            }
            finally
            {
                if (lowered)
                {
                    SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundEnd);
                }
            }
        });
}
