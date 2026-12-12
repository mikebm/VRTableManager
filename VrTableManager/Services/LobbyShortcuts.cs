namespace VrTableManager.Services;

/// <summary>Desktop shortcuts that start the lobby (<see cref="LobbyCommand"/>) without the manager's window.</summary>
public static class LobbyShortcuts
{
    public static void Create()
    {
        var exe =
            Environment.ProcessPath
            ?? throw new InvalidOperationException("This app's own path isn't known.");
        var shellType =
            (OperatingSystem.IsWindows() ? Type.GetTypeFromProgID("WScript.Shell") : null)
            ?? throw new PlatformNotSupportedException("Windows Script Host isn't available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        foreach (var (name, mode) in new[] { ("cabinet", "--cabinet"), ("VR", "--vr") })
        {
            dynamic link = shell.CreateShortcut(
                Path.Combine(desktop, $"Pinball Lobby ({name}).lnk")
            );
            link.TargetPath = exe;
            link.Arguments = $"{LobbyCommand.Flag} {mode}";
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.Save();
        }
    }
}
