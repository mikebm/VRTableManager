namespace VrTableManager.Services;

/// <summary>
/// VR Table Manager's own UEVR plugins (Plugins/), which ship in uevr-plugin beside the app and go into a game's
/// UEVR profile. A build made without the C++ tools has none.
/// </summary>
public static class UevrPlugins
{
    /// <summary>Stops UEVR 1.05 crashing Pinball FX / M as they start.</summary>
    public const string StartupFix = "pfx_fix.dll";

    /// <summary>Shows the game's DMD and backglass (<see cref="PinballCabinet"/>).</summary>
    public const string Panels = "pfx_panels.dll";

    public static string Shipped(string name) => Path.Combine(AppContext.BaseDirectory, "uevr-plugin", name);

    public static string Installed(string profileDir, string name) => Path.Combine(profileDir, "plugins", name);

    public static void Install(string profileDir, string shipped)
    {
        var to = Installed(profileDir, Path.GetFileName(shipped));
        // A game that's still running holds its plugins open; the copy there may already be this one.
        if (File.Exists(to) && File.ReadAllBytes(to).AsSpan().SequenceEqual(File.ReadAllBytes(shipped)))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(shipped, to, overwrite: true);
    }

    public static void Remove(string profileDir, string name)
    {
        // File.Delete throws for a missing folder, though not for a missing file.
        if (File.Exists(Installed(profileDir, name)))
        {
            File.Delete(Installed(profileDir, name));
        }
    }
}
