using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VrTableManager.Services;

public static class Launcher
{
    public static Process StartVpx(
        AppSettings s,
        string tablePath,
        PlayMode mode,
        Models.TableManifest? table = null
    )
    {
        var vr = mode == PlayMode.Vr;
        var exe =
            VpxSetup.FindExe(s)
            ?? throw new InvalidOperationException(
                "Visual Pinball X isn't installed yet (Setup tab)."
            );
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
        };
        // First, so everything after reads the table as it will be played.
        var pinemhi = PinemhiLaunch.Prepare(s, tablePath, table, vr, PlaySession.Log);
        // Before anything reads the pack's screens.pup, e.g. to decide where the backglass goes.
        PreparePupLayouts(tablePath, vr, s);
        if (!s.ApplyVpxSettings)
        {
            foreach (var a in VpxArgs(null, tablePath))
            {
                psi.ArgumentList.Add(a);
            }

            var roomSwitchLaunch = PrepareTableLaunch(
                tablePath,
                vr,
                s,
                cabinetBackglass: null,
                pinemhi?.Panel,
                pinemhi?.Code
            );
            return StartVpxProcess(psi, roomSwitchLaunch, s.UsePupPlugin, pinemhi);
        }

        switch (mode)
        {
            case PlayMode.Vr:
                VpxSetup.EnsureVrIni(s);
                break;
            case PlayMode.Cabinet:
                VpxSetup.EnsureCabinetIni(s);
                break;
            default:
                VpxSetup.EnsureDesktopIni(s);
                break;
        }
        // Only in this launch's play file, not the overrides: the next table gets its own pick.
        var extra = new List<(string, string, string)>();
        // A VR cabinet's backglass panel whose PuP pack draws a backglass: VPX's backglass, moved onto the cabinet by
        // the script copy (VrBackglass). Without it on, the PuP plugin's backglass shows nowhere in VR.
        // One read of the table for both: whether to move VPX's backglass, and whether the table shows VPX's
        // Backglass window itself.
        var (cabinetBackglass, ownDisplay) = vr
            ? VrBackglass.ForLaunch(
                tablePath,
                place: s.UsePupPlugin && s.VrAutoBackglass && table?.VrBackglass != false
            )
            : (null, false);
        if (cabinetBackglass != null)
        {
            extra.Add(("PlayerVR", "AddBackglass", "1"));
            // VPX's backglass is bigger than the panel and can't be resized: PuP's picture is fitted to the panel.
            var padX = cabinetBackglass.PadX.ToString(
                System.Globalization.CultureInfo.InvariantCulture
            );
            var padY = cabinetBackglass.PadY.ToString(
                System.Globalization.CultureInfo.InvariantCulture
            );
            extra.Add(("Plugin." + VpxSetup.PupPlugin, "BGPadLeft", padX));
            extra.Add(("Plugin." + VpxSetup.PupPlugin, "BGPadRight", padX));
            extra.Add(("Plugin." + VpxSetup.PupPlugin, "BGPadTop", padY));
            extra.Add(("Plugin." + VpxSetup.PupPlugin, "BGPadBottom", padY));
        }
        else if (
            ownDisplay
            && table?.VrBackglass != true
            && (s.VrAutoBackglass || VrDmdFix.HasBackup(tablePath))
        )
        {
            // The table shows VPX's Backglass window itself (a cabinet screen fixed with VrDmdFix): VPX would add its
            // own backglass as well, low over the playfield, and it stays in the way. A table this app fixed gets
            // this whatever the automatic backglass setting says: the fix is what put the display there.
            extra.Add(("PlayerVR", "AddBackglass", "0"));
        }
        else if (vr && VpxSetup.VrBackglassFor(s, table) is { } backglass)
        {
            extra.Add(("PlayerVR", "AddBackglass", backglass));
        }
        if (s.UsePupPlugin && PupRootFor(tablePath) is { } pupFolder)
        {
            extra.Add(("Plugin." + VpxSetup.PupPlugin, "PUPFolder", pupFolder));
        }
        // Fit VR to the player: a real cabinet's lockbar height and eye position until they pick their own, and in
        // real-size mode this table's own lockbar width (never kept, or the next table would get it).
        List<(string Section, string Key)> notKept = [];
        if (vr)
        {
            var fit = VrFit.LaunchSettings(s, VpxIniLayers.Effective(s, vr: true), tablePath);
            extra.AddRange(fit.Extra);
            notKept.AddRange(fit.NotKept);
            if (fit.Extra.Count > 0)
            {
                PlaySession.Log(
                    $"{Path.GetFileName(tablePath)}: VR fit "
                        + string.Join(", ", fit.Extra.Select(e => $"{e.Key} = {e.Value}"))
                );
            }
        }
        var play = VpxIniLayers.Build(
            s,
            mode,
            extra: extra,
            notKept: notKept,
            // A position the table keeps for itself isn't everyone's, and a height change in the headset is this
            // table's own (VrFit.OwnPositionKeys, KeepTableHeight), as is a graphics setting its .ini sets
            // (VpxGraphics.OwnTableKeys, e.g. its render scale). All read the table's .ini when it closes.
            // With VR placement left to VPX (VrFitByVpx), positions are saved the way VPX saves them, for every table.
            afterPlay: vr && tablePath.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)
                ? s.VrFitByVpx
                    ? new VpxIniLayers.AfterPlay(NotKept: () => VpxGraphics.OwnTableKeys(tablePath))
                    : new VpxIniLayers.AfterPlay(
                        NotKept: () =>
                            VrFit
                                .OwnPositionKeys(tablePath)
                                .Concat(VpxGraphics.OwnTableKeys(tablePath)),
                        After: (before, after) => VrFit.KeepTableHeight(tablePath, before, after)
                    )
                : null
        );
        foreach (var a in VpxArgs(play.Path, tablePath))
        {
            psi.ArgumentList.Add(a);
        }

        var launch = PrepareTableLaunch(
            tablePath,
            vr,
            s,
            cabinetBackglass,
            pinemhi?.Panel,
            pinemhi?.Code
        );
        var proc = StartVpxProcess(psi, launch, s.UsePupPlugin, pinemhi);
        VpxIniLayers.SaveBackOnExit(proc, play, PlaySession.Log);
        return proc;
    }

    /// <summary>
    /// The installed VPX has its own frontend (a table list it shows when started with no command). Newer builds
    /// come with docs\Frontend.md, which is what's looked for.
    /// </summary>
    public static bool HasVpxFrontend(AppSettings s) =>
        VpxSetup.FindExe(s) is { } exe
        && File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "docs", "Frontend.md"));

    /// <summary>A VPX is open: a second one would share, and overwrite, the file the first runs with.</summary>
    public static bool IsVpxRunning(AppSettings s) =>
        VpxSetup.FindExe(s) is { } exe
        && Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Length > 0;

    /// <summary>
    /// Tables started from the frontend get none of a launch's preparation, so PuP packs left on their VR layout
    /// are put on their desktop one first.
    /// </summary>
    static void DesktopPupLayouts(AppSettings s)
    {
        foreach (var table in TableInstaller.Scan(s))
        {
            var dir = Path.Combine(Path.GetDirectoryName(table.TablePath)!, PupPacks.FolderName);
            try
            {
                foreach (var pack in PupPackOptions.SwitchFor(dir, vr: false))
                {
                    PlaySession.Log($"PuP pack switched to its desktop layout ({pack})");
                }
            }
            catch (Exception e)
            {
                PlaySession.Log($"{dir}: couldn't switch the PuP pack's layout: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Starts VPX's own frontend with the cabinet settings, listing the manager's table folders. What's changed in
    /// it is saved as cabinet settings when it closes.
    /// </summary>
    public static Process StartVpxFrontend(AppSettings s)
    {
        if (!HasVpxFrontend(s))
        {
            throw new InvalidOperationException(
                "The installed Visual Pinball X doesn't have its own frontend. A newer version is needed."
            );
        }

        if (IsVpxRunning(s))
        {
            throw new InvalidOperationException(
                "Visual Pinball is already running. Close it first."
            );
        }

        if (s.UsePupPlugin)
        {
            DesktopPupLayouts(s);
        }

        var exe = VpxSetup.FindExe(s)!;
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
        };
        if (!s.ApplyVpxSettings)
        {
            return Process.Start(psi) ?? throw new InvalidOperationException("VPX didn't start.");
        }

        VpxSetup.EnsureCabinetIni(s);
        // The folders already set up in VPX stay, with the manager's added.
        var folders = VpxIniLayers
            .Effective(s, PlayMode.Cabinet)
            .GetValueOrDefault(("Frontend", "TableFolders"), "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(s.AllTablesDirs)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var play = VpxIniLayers.Build(
            s,
            PlayMode.Cabinet,
            extra: [("Frontend", "TableFolders", string.Join(";", folders))]
        );
        psi.ArgumentList.Add("-Ini");
        psi.ArgumentList.Add(play.Path);
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("VPX didn't start.");
        VpxIniLayers.SaveBackOnExit(proc, play, PlaySession.Log);
        return proc;
    }

    static Process StartVpxProcess(
        ProcessStartInfo psi,
        VrRoomSwitch.Launch roomSwitchLaunch,
        bool fixPupRoot,
        PinemhiLaunch? pinemhi
    )
    {
        // Before VPX: its monitor reads the table's score as it was before the game.
        var scores = pinemhi == null ? null : PinemhiSession.Begin(pinemhi, PlaySession.Log);
        Process proc;
        try
        {
            proc = Process.Start(psi) ?? throw new InvalidOperationException("VPX didn't start.");
        }
        catch
        {
            scores?.Abort();
            LogRoomSwitchRestore(roomSwitchLaunch, fixPupRoot);
            throw;
        }
        scores?.Watch(proc);
        VrRoomSwitch.RestoreOnExit(proc, roomSwitchLaunch, fixPupRoot, PlaySession.Log);
        return proc;
    }

    static void LogRoomSwitchRestore(VrRoomSwitch.Launch launch, bool fixPupRoot)
    {
        if (VrRoomSwitch.Restore(launch, fixPupRoot) is { } changed)
        {
            PlaySession.Log($"{Path.GetFileName(launch.Vpx)}: {changed}");
        }
    }

    static VrRoomSwitch.Launch PrepareTableLaunch(
        string tablePath,
        bool vr,
        AppSettings s,
        VrBackglass.Placement? cabinetBackglass,
        PinemhiPanel.Spec? scorePanel,
        PinemhiRomless.Snippet? romlessCode
    )
    {
        var roomSwitchLaunch = VrRoomSwitch.PrepareForLaunch(
            tablePath,
            vr,
            s.AutoVrRoom,
            s.UsePupPlugin,
            cabinetBackglass,
            scorePanel,
            romlessCode
        );
        try
        {
            if (roomSwitchLaunch.Changed is { } changed)
            {
                PlaySession.Log($"{Path.GetFileName(tablePath)}: {changed}");
            }
            // A PuP option in VPX's table options, off by default: the installed pack would never show.
            if (
                vr
                && s.UsePupPlugin
                && tablePath.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)
                && PupRootFor(tablePath) is { } root
                && Directory.Exists(Path.Combine(root, PupPacks.FolderName))
                && PupPacks.PackRoots(Path.Combine(root, PupPacks.FolderName)).Count > 0
            )
            {
                try
                {
                    if (
                        RomAudio.Script(tablePath) is { } script
                        && VrRoomOption.PupOnForVr(tablePath, script) is { } pupOn
                    )
                    {
                        PlaySession.Log($"{Path.GetFileName(tablePath)}: {pupOn}");
                    }
                }
                catch (Exception e)
                {
                    PlaySession.Log(
                        $"{Path.GetFileName(tablePath)}: PuP table option skipped: {e.Message}"
                    );
                }
            }
            // A VR room picked from VPX's table options (Stranger Things), left at Off: no VR cabinet at all.
            if (
                vr
                && s.AutoVrRoom
                && tablePath.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)
            )
            {
                try
                {
                    if (
                        RomAudio.Script(tablePath) is { } script
                        && VrRoomOption.ForVr(tablePath, script) is { } room
                    )
                    {
                        PlaySession.Log($"{Path.GetFileName(tablePath)}: {room}");
                    }
                }
                catch (Exception e)
                {
                    // Only a convenience: a table whose script can't be read plays as it is.
                    PlaySession.Log(
                        $"{Path.GetFileName(tablePath)}: VR room option skipped: {e.Message}"
                    );
                }
            }
            return roomSwitchLaunch;
        }
        catch
        {
            LogRoomSwitchRestore(roomSwitchLaunch, s.UsePupPlugin);
            throw;
        }
    }

    /// <summary>
    /// PuP packs on the layout for this launch: the VR one (packs installed before VR layouts were chosen, or
    /// copied from another install, get theirs now, once), or the pack's desktop one for desktop play.
    /// </summary>
    public static void PreparePupLayouts(string tablePath, bool vr, AppSettings s)
    {
        if (s.UsePupPlugin)
        {
            var pupDir = Path.Combine(Path.GetDirectoryName(tablePath)!, PupPacks.FolderName);
            foreach (var pack in PupPackOptions.SwitchFor(pupDir, vr))
            {
                PlaySession.Log(
                    $"{Path.GetFileName(tablePath)}: PuP pack switched to its {(vr ? "VR" : "desktop")} layout ({pack})"
                );
            }
            if (vr)
            {
                foreach (var pack in PupPackOptions.SetUpOnce(pupDir))
                {
                    PlaySession.Log(
                        $"{Path.GetFileName(tablePath)}: PuP pack set up for VR ({pack})"
                    );
                }
                // After the layout: the VR cabinet has speakers of its own.
                foreach (var pack in PupPackOptions.DropCabinetFrames(pupDir))
                {
                    PlaySession.Log(
                        $"{Path.GetFileName(tablePath)}: PuP pack's speaker-panel frame or stranded FullDMD backdrop turned off ({pack}; its screens.pup is in {PupPackOptions.FrameMarker})"
                    );
                }
            }
            // After the switch: a pack put back on its VR layout by this launch gets them too.
            foreach (var pack in PupPackOptions.WriteMissingEchoes(pupDir))
            {
                PlaySession.Log(
                    $"{Path.GetFileName(tablePath)}: PuP pack's layout files written as its .bat does ({pack})"
                );
            }
        }
    }

    /// <summary>
    /// The PinUP Player plugin's folder for this launch: the table's own folder, when it has a pupvideos\.
    /// The plugin finds the pack there either way, but until the pack opens, a script's PuPlayer.GetRoot is the
    /// plugin's global folder, which is empty when none is set. Scripts that build paths from it as they load
    /// (<c>PuPlayer.GetRoot &amp; "\" &amp; cGameName</c>) need it to be the table's pupvideos\. The plugin
    /// (10.8.1 rev 6625) returns it without a trailing backslash, unlike PinUP Player itself; scripts that leave
    /// the backslash out get one from <see cref="PupRootPaths"/>.
    /// </summary>
    public static string? PupRootFor(string tablePath)
    {
        var dir = Path.GetDirectoryName(tablePath);
        return dir != null && Directory.Exists(Path.Combine(dir, PupPacks.FolderName)) ? dir : null;
    }

    /// <summary>
    /// In VPX 10.8.1, -Play runs the player on its own (no editor) and the process exits when the
    /// table closes. -Minimized / -ExtMinimized only apply to editor commands; combining them with
    /// -Play is a command-line error ("must be used in conjunction with a command that uses the
    /// Win32 editor"), so they must not be passed.
    /// </summary>
    public static List<string> VpxArgs(string? iniPath, string tablePath)
    {
        var args = new List<string>();
        if (iniPath != null)
        {
            args.AddRange(["-Ini", iniPath]);
        }

        args.AddRange(["-Play", tablePath]);
        return args;
    }

    public static Process StartFp(AppSettings s, string tablePath, PlayMode mode)
    {
        var vr = mode == PlayMode.Vr;
        var loader = FpSetup.LoaderPath(s, vr);
        if (!File.Exists(loader))
        {
            throw new InvalidOperationException(
                vr
                    ? "BAM-OpenVR's FPLoader.exe wasn't found (Setup → Future Pinball)."
                    : "BAM's desktop FPLoader.exe wasn't found (Setup → Future Pinball)."
            );
        }

        if (s.ApplyFpRecommendedSettings)
        {
            FuturePinballProfile.Apply(mode);
        }

        return Process.Start(FpStartInfo(s, tablePath, vr))!;
    }

    public static ProcessStartInfo FpStartInfo(AppSettings s, string tablePath, bool vr)
    {
        var loader = FpSetup.LoaderPath(s, vr);
        return new ProcessStartInfo(loader)
        {
            WorkingDirectory = Path.GetDirectoryName(loader)!,
            // Verb "runas" needs the shell, which means arguments go in as one string.
            UseShellExecute = s.FpRunAsAdmin,
            Verb = s.FpRunAsAdmin ? "runas" : "",
            Arguments = $"/open \"{tablePath}\" /play /exit",
        };
    }
}
