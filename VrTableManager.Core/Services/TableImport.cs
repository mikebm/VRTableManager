using System.Text.Json;
using VrTableManager.Models;

namespace VrTableManager.Services;

/// <param name="Copied">Tables copied into this app's tables folder.</param>
/// <param name="Skipped">Tables left out because a folder of that name is already there.</param>
/// <param name="Failed">Tables that couldn't be copied, with why.</param>
public sealed record ImportResult(List<string> Copied, List<string> Skipped, List<string> Failed)
{
    /// <summary>Things expected from the install but not found (a PuP pack, music), per table.</summary>
    public List<string> Notes { get; } = [];
}

/// <summary>
/// Copies the tables of another VPX install (a cabinet setup, an older copy of VPX, another PC's
/// folder) into this app's tables folder, in the per-table layout VPX 10.8.1 expects. The source
/// is only read, never changed.
/// <list type="bullet">
/// <item>Table folders (already one folder per table) are copied whole.</item>
/// <item>Loose .vpx files get their own folder, with the files named like them (.directb2s, .ini,
/// .vbs …) and, from the install's shared folders, their ROM, NVRAM, AltSound, AltColor and PuP pack.</item>
/// </list>
/// </summary>
public static class TableImport
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// The folder holding the tables: the picked folder's Tables subfolder (the picked folder is the VPX
    /// install itself), else the picked folder when it has .vpx files (directly or one folder down).
    /// </summary>
    public static string? FindTablesDir(string picked)
    {
        if (!Directory.Exists(picked))
        {
            return null;
        }

        var tables = Path.Combine(picked, "Tables");
        if (Directory.Exists(tables) && HasTables(tables))
        {
            return tables;
        }

        return HasTables(picked) ? picked : null;

        static bool HasTables(string dir) =>
            Directory.EnumerateFiles(dir, "*.vpx").Any()
            || Directory
                .EnumerateDirectories(dir)
                .Any(d => Directory.EnumerateFiles(d, "*.vpx").Any());
    }

    /// <summary>A table folder of that name is already in one of the table folders (it was imported before).</summary>
    static bool InAnyTablesDir(AppSettings settings, string name) =>
        settings.AllTablesDirs.Any(d => Directory.Exists(Path.Combine(d, name)));

    public static ImportResult Import(
        string picked,
        AppSettings settings,
        Action<string> status,
        CancellationToken ct
    )
    {
        var tablesDir =
            FindTablesDir(picked)
            ?? throw new InvalidOperationException(
                "No .vpx tables in that folder or its Tables folder."
            );
        if (settings.IsTablesRoot(tablesDir))
        {
            throw new InvalidOperationException(
                "That's one of this app's own table folders: its tables are already in My Tables."
            );
        }

        Directory.CreateDirectory(settings.TablesDir);

        // Where a classic install keeps what its tables share: VPinMAME\roms etc. beside Tables\.
        var root =
            Path.GetDirectoryName(Path.GetFullPath(tablesDir).TrimEnd(Path.DirectorySeparatorChar))
            ?? tablesDir;
        var pinmameDirs = new[]
        {
            Path.Combine(root, "VPinMAME"),
            Path.Combine(root, "PinMAME"),
            Path.Combine(tablesDir, "VPinMAME"),
        }
            .Where(Directory.Exists)
            .ToList();
        var pupDirs = new[]
        {
            Path.Combine(root, "PinUPSystem", "PUPVideos"),
            Path.Combine(Path.GetDirectoryName(root) ?? root, "PinUPSystem", "PUPVideos"),
            Path.Combine(tablesDir, PupPacks.FolderName),
        }
            .Concat(RegisteredPupVideos())
            .Concat(PupVideosWithin(root))
            .Where(Directory.Exists)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        // root\Music only when root looks like a VPX install (a Tables folder or a VPinMAME beside it); picking
        // C:\Users\me\Tables must not make the Windows Music library a "shared" folder.
        var rootIsInstall =
            pinmameDirs.Count > 0
            || Path.GetFileName(tablesDir.TrimEnd(Path.DirectorySeparatorChar))
                .Equals("tables", StringComparison.OrdinalIgnoreCase);
        var musicDirs = new[]
        {
            Path.Combine(tablesDir, "Music"),
            rootIsInstall ? Path.Combine(root, "Music") : "",
        }
            .Where(d => d.Length > 0 && Directory.Exists(d))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var result = new ImportResult([], [], []);
        var folders = Directory
            .EnumerateDirectories(tablesDir)
            .Where(d => Directory.EnumerateFiles(d, "*.vpx").Any())
            .ToList();
        var loose = Directory.EnumerateFiles(tablesDir, "*.vpx").ToList();
        var total = folders.Count + loose.Count;
        var done = 0;

        foreach (var src in folders)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(src);
            status($"Copying {name} ({++done} of {total})…");
            var dest = Path.Combine(settings.TablesDir, name);
            if (InAnyTablesDir(settings, name))
            {
                result.Skipped.Add(name);
                continue;
            }
            try
            {
                CopyTree(src, dest);
                var vpx = Directory.EnumerateFiles(dest, "*.vpx").First();
                FinishTable(
                    dest,
                    vpx,
                    name,
                    pinmameDirs,
                    pupDirs,
                    musicDirs,
                    settings,
                    result.Notes
                );
                result.Copied.Add(name);
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                result.Failed.Add($"{name}: {e.Message}");
            }
        }

        foreach (var vpxSrc in loose)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(vpxSrc);
            status($"Copying {name} ({++done} of {total})…");
            var dest = Path.Combine(settings.TablesDir, TableInstaller.SafeName(name));
            if (InAnyTablesDir(settings, TableInstaller.SafeName(name)))
            {
                result.Skipped.Add(name);
                continue;
            }
            try
            {
                Directory.CreateDirectory(dest);
                // The table and the files named like it: backglass, settings, sidecar script, POV … Only that exact
                // name: "Name.*" also finds another table's "Name.VR.vpx" and its files.
                foreach (
                    var f in Directory
                        .EnumerateFiles(tablesDir, name + ".*")
                        .Where(f =>
                            Path.GetFileNameWithoutExtension(f)
                                .Equals(name, StringComparison.OrdinalIgnoreCase)
                        )
                )
                {
                    CopyFile(f, Path.Combine(dest, Path.GetFileName(f)));
                }

                FinishTable(
                    dest,
                    Path.Combine(dest, Path.GetFileName(vpxSrc)),
                    name,
                    pinmameDirs,
                    pupDirs,
                    musicDirs,
                    settings,
                    result.Notes
                );
                result.Copied.Add(name);
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                result.Failed.Add($"{name}: {e.Message}");
            }
        }
        return result;
    }

    /// <summary>Brings in what the table needs from the install's shared folders and writes its vrtm.json.</summary>
    static void FinishTable(
        string folder,
        string vpx,
        string name,
        List<string> pinmameDirs,
        List<string> pupDirs,
        List<string> musicDirs,
        AppSettings settings,
        List<string> notes
    )
    {
        var manifestPath = Path.Combine(folder, "vrtm.json");
        // Copied from another VR Table Manager: its manifest already says what the table is. This folder is one
        // the import made, though, even if the source was a folder of yours there: Remove may delete it whole.
        if (File.Exists(manifestPath))
        {
            try
            {
                var copied = JsonSerializer.Deserialize<TableManifest>(
                    File.ReadAllText(manifestPath)
                );
                if (copied is { UserFolder: true })
                {
                    copied.UserFolder = false;
                    File.WriteAllText(manifestPath, JsonSerializer.Serialize(copied, Json));
                }
            }
            catch (JsonException)
            {
                // Not readable: the scan treats it as no manifest anyway.
            }
            return;
        }

        var rom = RomDetector.Inspect(vpx);
        var romName = rom.NoRomNeeded ? null : rom.RomName;
        if (romName != null)
        {
            foreach (var pm in pinmameDirs)
            {
                CopyIfMissing(
                    Path.Combine(pm, "roms", romName + ".zip"),
                    Path.Combine(folder, "pinmame", "roms", romName + ".zip")
                );
                CopyIfMissing(
                    Path.Combine(pm, "nvram", romName + ".nv"),
                    Path.Combine(folder, "pinmame", "nvram", romName + ".nv")
                );
                CopyTreeIfMissing(
                    Path.Combine(pm, "altsound", romName),
                    Path.Combine(folder, AltPacks.SoundFolder, romName)
                );
                // altcolor\<rom> is sorted into serum\ or vni\ by FixLayout below.
                CopyTreeIfMissing(
                    Path.Combine(pm, "altcolor", romName),
                    Path.Combine(folder, "altcolor", romName)
                );
            }
        }
        var pupName = rom.UsesPup ? rom.PupName ?? rom.GameName : null;
        if (pupName != null)
        {
            foreach (var pup in pupDirs)
            {
                CopyTreeIfMissing(
                    Path.Combine(pup, pupName),
                    Path.Combine(folder, PupPacks.FolderName, pupName)
                );
            }
            if (!Directory.Exists(Path.Combine(folder, PupPacks.FolderName, pupName)))
            {
                notes.Add($"{name}: its PuP pack \"{pupName}\" wasn't found in the install.");
            }
        }

        if (musicDirs.Count > 0)
        {
            try
            {
                var (n, usesAudio) = SharedMusic.Copy(RomAudio.Script(vpx), musicDirs, folder);
                if (n == 0 && usesAudio && !Directory.Exists(Path.Combine(folder, "music")))
                {
                    notes.Add(
                        $"{name}: plays music files, but none matched in the install's Music folder."
                    );
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                notes.Add($"{name}: couldn't copy its music: {e.Message}");
            }
            catch (Exception) { } // a table file this can't read: it still imports
        }

        AltPacks.FixLayout(folder);

        var manifest = new TableManifest
        {
            GameName = name,
            VpxFile = Path.GetFileName(vpx),
            RomNames = romName != null ? [romName] : [],
            PupName = pupName,
            InstalledAt = DateTime.Now,
        };
        // Aliases and parent sets, as for a downloaded table; then the parents from the shared roms folder.
        try
        {
            RomRequirements.Update(new InstalledTable(manifest, vpx, folder), settings);
        }
        catch
        { /* PinMAME missing or unhappy: the ROM check runs again later */
        }
        foreach (var parent in manifest.RomParents)
        {
            foreach (var pm in pinmameDirs)
            {
                CopyIfMissing(
                    Path.Combine(pm, "roms", parent + ".zip"),
                    Path.Combine(folder, "pinmame", "roms", parent + ".zip")
                );
            }
        }

        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, Json));
    }

    /// <summary>
    /// The PUPVideos folder of the PinUP Player registered with Windows (the one a table's script starts), wherever
    /// that is: PinUpPlayer.PinDisplay → CLSID → LocalServer32 in the 32-bit view. Empty when it isn't registered.
    /// </summary>
    static IEnumerable<string> RegisteredPupVideos()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }
        try
        {
            using var classes = Microsoft.Win32.RegistryKey.OpenBaseKey(
                Microsoft.Win32.RegistryHive.ClassesRoot,
                Microsoft.Win32.RegistryView.Registry32
            );
            var clsid = classes.OpenSubKey(@"PinUpPlayer.PinDisplay\CLSID")?.GetValue("") as string;
            var server =
                clsid == null
                    ? null
                    : classes.OpenSubKey($@"CLSID\{clsid}\LocalServer32")?.GetValue("") as string;
            // The value may be quoted and carry arguments.
            var exe = server?.Trim().Trim('"');
            if (
                exe != null
                && exe.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) is var i and > 0
            )
            {
                exe = exe[..(i + 4)].Trim('"');
            }
            var dir = exe == null ? null : Path.GetDirectoryName(exe);
            return dir == null ? [] : [Path.Combine(dir, "PUPVideos")];
        }
        catch (Exception e)
            when (e
                    is System.Security.SecurityException
                        or UnauthorizedAccessException
                        or IOException
                        or ArgumentException
            )
        {
            return [];
        }
    }

    /// <summary>Folders named PUPVideos up to two levels inside the install (a player packaged in a VPX folder).</summary>
    static IEnumerable<string> PupVideosWithin(string root)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        try
        {
            return Directory
                .EnumerateDirectories(root, "*", options)
                .SelectMany(d =>
                    new[] { d }.Concat(Directory.EnumerateDirectories(d, "*", options))
                )
                .Select(d => Path.Combine(d, "PUPVideos"))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    static void CopyIfMissing(string src, string dest)
    {
        if (File.Exists(src) && !File.Exists(dest))
        {
            CopyFile(src, dest);
        }
    }

    static void CopyTreeIfMissing(string src, string dest)
    {
        if (Directory.Exists(src) && !Directory.Exists(dest))
        {
            CopyTree(src, dest);
        }
    }

    static void CopyTree(string src, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
        {
            CopyFile(file, Path.Combine(dest, Path.GetRelativePath(src, file)));
        }
    }

    static void CopyFile(string src, string dest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(src, dest, overwrite: false);
    }

    static bool SamePath(string a, string b) =>
        string.Equals(
            Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase
        );
}
