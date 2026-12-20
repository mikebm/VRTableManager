using System.Runtime.InteropServices;

namespace VrTableManager.Services;

/// <summary>
/// "VrTableManager.exe --lobby [--cabinet | --vr]": starts the lobby and exits, for a shortcut or a cabinet that
/// boots into the lobby. Without --cabinet or --vr, the mode picked on My Tables decides.
/// </summary>
public static class LobbyCommand
{
    public const string Flag = "--lobby";

    public static bool Is(string[] args) => args.Length > 0 && args[0] == Flag;

    public static int Run(string[] args)
    {
        try
        {
            var cabinet =
                args.Contains("--cabinet")
                || (
                    !args.Contains("--vr") && AppSettings.Load().CurrentPlayMode == PlayMode.Cabinet
                );
            if (cabinet && AppSettings.Load() is { CabinetUsesVpxFrontend: true } settings)
            {
                RunVpxFrontend(settings);
                return 0;
            }

            var (dotnetRoot, error) = LobbyRunner.Dotnet();
            if (error != null)
            {
                throw new InvalidOperationException(error);
            }

            var program = LobbyRunner
                .PrepareAsync(dotnetRoot, new Progress<double>(), _ => { }, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            // Pressed twice: one lobby is enough.
            if (LobbyRunner.IsRunning(program))
            {
                return 0;
            }

            using var lobby = LobbyRunner.Start(program, dotnetRoot, cabinet);
            return 0;
        }
        catch (Exception e)
        {
            if (OperatingSystem.IsWindows())
            {
                MessageBoxW(
                    IntPtr.Zero,
                    "The pinball lobby couldn't start:\n\n" + e.Message,
                    "VR Table Manager",
                    0x10 // MB_ICONERROR
                );
            }

            return 1;
        }
    }

    /// <summary>Waits for it, so what was changed in it is saved.</summary>
    static void RunVpxFrontend(AppSettings s)
    {
        using var vpx = Launcher.StartVpxFrontend(s);
        vpx.WaitForExit();
        VpxIniLayers.Finish(vpx);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
