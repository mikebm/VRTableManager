namespace VrTableManager.Services;

/// <summary>
/// The VR patch (<see cref="VrDmdFix"/>) for an installed table: whether it needs it, and applying it. Used before
/// a VR launch and by the list shown after copying or installing tables and from Setup.
/// </summary>
public static class VrPatch
{
    /// <summary>What could draw on the cabinet: a PuP pack (DMD and backglass), or the table's .directb2s.</summary>
    public static (bool Pup, bool B2s) Sources(AppSettings s, InstalledTable t) =>
        (
            s.UsePupPlugin && PupPacks.StateOf(t).Folders.Count > 0,
            s.UseDisplayPlugins && File.Exists(Backglasses.PathFor(t.TablePath))
        );

    /// <summary>The pack files a layout is read from. Videos and pictures aren't needed to check a table.</summary>
    static readonly string[] LayoutExtensions = [".pup", ".bat", ".cmd", ".txt", ".ini"];

    /// <summary>
    /// The parts the patch would change; empty when the table doesn't need it, or VPX can't use it. Changes
    /// nothing: the PuP pack's VR layout, which decides whether there's a backglass, is tried on a copy.
    /// </summary>
    public static IReadOnlyList<VrDmdFix.Flasher> Needed(AppSettings s, InstalledTable t)
    {
        if (
            !t.IsVpx
            || !File.Exists(t.TablePath)
            || !VrDmdFix.EngineSupportsFix(VpxSetup.InstalledVersion(s))
        )
        {
            return [];
        }

        var (pup, b2s) = Sources(s, t);
        if (!pup && !b2s)
        {
            return [];
        }

        if (!pup)
        {
            return VrDmdFix.Find(t.TablePath, dmds: false, backglassFile: b2s);
        }

        var temp = Directory.CreateTempSubdirectory("vrtm-check-").FullName;
        try
        {
            var packs = Path.Combine(temp, PupPacks.FolderName);
            CopyLayoutFiles(
                Path.Combine(Path.GetDirectoryName(t.TablePath)!, PupPacks.FolderName),
                packs
            );
            // As Launcher.PreparePupLayouts does before a VR launch.
            PupPackOptions.SwitchFor(packs, vr: true);
            PupPackOptions.SetUpOnce(packs);
            PupPackOptions.DropCabinetFrames(packs);
            PupPackOptions.WriteMissingEchoes(packs);
            return VrDmdFix.Find(t.TablePath, dmds: true, backglassFile: b2s, packsIn: temp);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    static void CopyLayoutFiles(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
        {
            var name = Path.GetFileName(file);
            if (
                name.StartsWith(".vrtm-", StringComparison.OrdinalIgnoreCase)
                || LayoutExtensions.Contains(Path.GetExtension(name).ToLowerInvariant())
            )
            {
                File.Copy(file, Path.Combine(to, name));
            }
        }

        foreach (var dir in Directory.EnumerateDirectories(from))
        {
            CopyLayoutFiles(dir, Path.Combine(to, Path.GetFileName(dir)));
        }
    }

    /// <summary>Patches the table, keeping the original. Returns what was changed.</summary>
    public static IReadOnlyList<VrDmdFix.Flasher> Apply(AppSettings s, InstalledTable t)
    {
        if (Needed(s, t).Count == 0)
        {
            return [];
        }

        var (pup, b2s) = Sources(s, t);
        if (pup)
        {
            Launcher.PreparePupLayouts(t.TablePath, vr: true, s);
        }

        return VrDmdFix.Apply(t.TablePath, dmds: pup, backglassFile: b2s);
    }

    /// <summary>What the patch does for a table, for its row in the list.</summary>
    public static string Describe(IReadOnlyList<VrDmdFix.Flasher> parts)
    {
        var dmd = parts.Any(p => !p.Backglass);
        var screen = parts.FirstOrDefault(p => p.Backglass);
        if (screen is { WholeFront: true })
        {
            return (dmd ? "Shows the DMD, and fills" : "Fills")
                + " the whole front of the backbox with the backglass";
        }

        if (screen is { Oversized: true })
        {
            return (dmd ? "Shows the DMD, and fills" : "Fills") + " the backglass panel with the video";
        }

        if (screen is { Art: true })
        {
            return (dmd ? "Shows the DMD, and fills" : "Fills") + " the backglass picture with the video";
        }

        return "Shows the "
            + (
                dmd && screen != null ? "DMD and backglass"
                : screen != null ? "backglass"
                : "DMD"
            );
    }
}
