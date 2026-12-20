namespace VrTableManager.Services;

/// <summary>
/// The DMD and backglass of Pinball FX / M in VR. The game draws them itself, as separate windows, in its cabinet
/// mode; a UEVR plugin (Plugins/PfxPanels) copies those windows into the headset. For a VR session this turns cabinet
/// mode on in the game's Mods\Cabinet\Settings.ini and puts the plugin in the game's UEVR profile. The player's own
/// Settings.ini, which may be a real cabinet's setup, is kept beside it and put back when the game exits.
/// </summary>
public static class PinballCabinet
{
    const string PluginSettings = "pfx_panels.ini";

    // Beside the plugin when it should draw the mouse cursor and nothing else.
    const string CursorOnly = "pfx_panels.off";

    // The window sizes the plugin also uses to tell the two apart when their titles don't.
    const int BackglassWidth = 960,
        BackglassHeight = 540,
        DmdWidth = 640,
        DmdHeight = 160;

    /// <summary>&lt;install&gt;\&lt;Project&gt;\Mods\Cabinet\Settings.ini, the project being the process name's first part.</summary>
    public static string SettingsPath(string installDir, string processName) =>
        Path.Combine(installDir, processName.Split("-Win64")[0], "Mods", "Cabinet", "Settings.ini");

    static string Backup(string ini) => ini + ".vrtm-original";

    static string NoOriginal(string ini) => ini + ".vrtm-none";

    /// <summary>Turns cabinet mode on with both windows, keeping the file as it was first found.</summary>
    public static void TurnOn(string ini)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
        // Never over a copy already kept: that one is the player's own, this file may be ours.
        if (!File.Exists(Backup(ini)) && !File.Exists(NoOriginal(ini)))
        {
            if (File.Exists(ini))
            {
                File.Copy(ini, Backup(ini));
            }
            else
            {
                File.WriteAllText(NoOriginal(ini), "");
            }
        }

        IniFile.SetMany(ini, "General", [("CabinetEnabled", "True")]);
        // The game draws a backglass from pictures put beside Settings.ini, and without one shows only the missing
        // file's path.
        var hasArt = Directory.EnumerateFiles(Path.GetDirectoryName(ini)!, "*.png").Any();
        IniFile.SetMany(
            ini,
            "BackglassWindow",
            hasArt ? Window(1, 0, BackglassWidth, BackglassHeight) : [("Enabled", "False")]
        );
        IniFile.SetMany(
            ini,
            "DotMatrixWindow",
            [.. Window(2, BackglassHeight, DmdWidth, DmdHeight), ("Rotated", "False")]
        );
    }

    static (string, string)[] Window(int priority, int y, int width, int height) =>
        [
            ("Enabled", "True"),
            ("Priority", $"{priority}"),
            ("MonitorNumber", "0"),
            ("PositionX", "0"),
            ("PositionY", $"{y}"),
            ("Width", $"{width}"),
            ("Height", $"{height}"),
            ("ExternalDevice", "False"),
        ];

    /// <summary>Puts the player's Settings.ini back. Does nothing when it was never changed.</summary>
    public static void Restore(string ini)
    {
        if (File.Exists(Backup(ini)))
        {
            File.Copy(Backup(ini), ini, overwrite: true);
            File.Delete(Backup(ini));
        }
        else if (File.Exists(NoOriginal(ini)))
        {
            File.Delete(ini);
            File.Delete(NoOriginal(ini));
        }
    }

    static void InstallPlugin(string profileDir, string shipped)
    {
        UevrPlugins.Install(profileDir, shipped);
        File.Delete(Path.Combine(profileDir, "plugins", CursorOnly));
        var settings = Path.Combine(profileDir, "plugins", PluginSettings);
        // Written once: the panels' places can be tuned by hand and stay.
        if (!File.Exists(settings))
        {
            File.WriteAllLines(
                settings,
                [
                    "# Where each panel sits on UEVR's menu screen: left,top,width,height as fractions of it.",
                    "backglass=0.32,0.02,0.36,0.34",
                    "dmd=0.36,0.37,0.28,0.12",
                    "# Where the DMD goes when there is no backglass.",
                    "dmd_alone=0.36,0.12,0.28,0.12",
                    "# The sizes VR Table Manager gives the game's cabinet windows.",
                    $"backglass_window={BackglassWidth}x{BackglassHeight}",
                    $"dmd_window={DmdWidth}x{DmdHeight}",
                    "# test=1 draws two coloured blocks instead, to see where the panels land.",
                ]
            );
        }
    }

    /// <summary>The plugin for its mouse cursor alone, leaving the game's cabinet settings as they are.</summary>
    public static void SetUpCursorOnly(string profileDir, string shipped)
    {
        UevrPlugins.Install(profileDir, shipped);
        File.WriteAllText(Path.Combine(profileDir, "plugins", CursorOnly), "");
    }

    /// <summary>Both halves before a VR launch. Throws, leaving neither, when one can't be done.</summary>
    public static void SetUp(string ini, string profileDir, string shipped)
    {
        if (!File.Exists(shipped))
        {
            throw new InvalidOperationException(
                "this build of VR Table Manager doesn't include the panel plugin"
            );
        }

        try
        {
            InstallPlugin(profileDir, shipped);
            TurnOn(ini);
        }
        catch
        {
            TearDown(ini, profileDir);
            throw;
        }
    }

    /// <summary>Undoes <see cref="SetUp"/>, as far as it can.</summary>
    public static void TearDown(string ini, string profileDir)
    {
        try
        {
            Restore(ini);
        }
        catch
        { /* the kept copy stays for next time */
        }

        try
        {
            UevrPlugins.Remove(profileDir, UevrPlugins.Panels);
        }
        catch
        { /* in use by a running game */
        }
    }

    /// <summary>Turns the panels off for an installed game.</summary>
    public static void TearDown(ZenGame g)
    {
        if (PfxSetup.Detect(g) is { } found)
        {
            TearDown(
                SettingsPath(found.InstallDir, PfxSetup.ResolveProcessName(g)),
                PfxSetup.ProfileDirFor(g)
            );
        }
    }

    /// <summary>Why the panels wouldn't work, to show on Setup; empty when nothing is known to be wrong.</summary>
    public static string Problem()
    {
        if (!File.Exists(UevrPlugins.Shipped(UevrPlugins.Panels)))
        {
            return "This build of VR Table Manager doesn't include the panel plugin, so nothing will be shown.";
        }

        var problems = new List<string>();
        foreach (var g in ZenGames.All)
        {
            if (
                PfxSetup.Detect(g) is { } found
                && !CanWrite(SettingsPath(found.InstallDir, PfxSetup.ResolveProcessName(g)))
            )
            {
                problems.Add(
                    $"{g.Title}'s cabinet settings can't be written, so it will have no panels."
                );
            }
        }

        return string.Join(" ", problems);
    }

    static bool CanWrite(string ini)
    {
        try
        {
            if (File.Exists(ini))
            {
                using var open = new FileStream(ini, FileMode.Open, FileAccess.ReadWrite);
                return true;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
            using var probe = new FileStream(
                ini + ".vrtm-probe",
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                1,
                FileOptions.DeleteOnClose
            );
            return true;
        }
        catch
        {
            return false;
        }
    }
}
