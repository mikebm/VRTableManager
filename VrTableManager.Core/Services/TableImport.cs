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

    /// <summary>
    /// The skipped tables that aren't really here: the folder of that name holds a different table file.
    /// </summary>
    public List<string> NotCopied { get; } = [];
}

/// <summary>
/// Copies the tables of another VPX install (a cabinet setup, an older copy of VPX, another PC's
/// folder) into this app's tables folder, in the per-table layout VPX 10.9 expects. The source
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
    /// Ends the name of a folder a table is still being copied into. It isn't listed, and the next copy replaces it.
    /// </summary>
    public const string PartialSuffix = ".vrtm-copying";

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
        if (HasTables(tables))
        {
            return tables;
        }

        return HasTables(picked) ? picked : null;

        static bool HasTables(string dir) =>
            LooseTables(dir).Count > 0 || TableFolders(dir).Count > 0;
    }

    /// <summary>The folders in <paramref name="dir"/> that have a table in them. Unreadable ones are left out.</summary>
    public static List<string> TableFolders(string dir)
    {
        try
        {
            return Directory.Exists(dir)
                ? Directory
                    .EnumerateDirectories(dir)
                    .Where(d => !IsPartial(d) && LooseTables(d).Count > 0)
                    .ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static bool IsPartial(string folder) =>
        folder.EndsWith(PartialSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The .vpx files loose in <paramref name="dir"/>. A table folder must not have any: each table goes in a
    /// folder of its own. Empty when the folder isn't there or can't be read.
    /// </summary>
    public static List<string> LooseTables(string dir)
    {
        try
        {
            return Directory.Exists(dir)
                ? Directory
                    .EnumerateFiles(dir, "*.vpx")
                    .Select(f => Path.GetFileName(f))
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Copies the tables. <paramref name="picked"/> may be one of the listed table folders (to put each of its loose
    /// tables in a folder), but not the one tables are installed into.
    /// </summary>
    /// <param name="exact"><paramref name="picked"/> is the folder with the tables: its Tables subfolder isn't used.</param>
    /// <param name="moved">Told the old and new path of each table copied out of a listed folder.</param>
    /// <param name="freeSpace">Bytes free on the drive holding a folder, null when unknown. For tests.</param>
    public static ImportResult Import(
        string picked,
        AppSettings settings,
        Action<string> status,
        CancellationToken ct,
        bool exact = false,
        Action<string, string>? moved = null,
        Func<string, long?>? freeSpace = null
    )
    {
        var tablesDir =
            (exact ? picked : FindTablesDir(picked))
            ?? throw new InvalidOperationException(
                "No .vpx tables in that folder or its Tables folder."
            );
        if (SamePath(tablesDir, settings.TablesDir))
        {
            throw new InvalidOperationException(
                "That's the folder tables install into. Choose a different one to install into first."
            );
        }
        if (Inside(settings.TablesDir, tablesDir) || Inside(tablesDir, settings.TablesDir))
        {
            throw new InvalidOperationException(
                "That folder is inside the folder tables install into, or holds it."
            );
        }
        // One of the listed folders: its tables move to new paths, and its subfolders don't count as already here.
        var listed = settings.IsTablesRoot(tablesDir);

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
        var hasVpinmame = pinmameDirs.Count > 0;
        // ROMs and NVRAM kept in a pinmame folder among the tables.
        if (Directory.Exists(Path.Combine(tablesDir, "pinmame")))
        {
            pinmameDirs.Add(Path.Combine(tablesDir, "pinmame"));
        }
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
            hasVpinmame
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
        var folders = new List<string>();
        foreach (
            var d in Directory.EnumerateDirectories(
                tablesDir,
                "*",
                new EnumerationOptions
                {
                    AttributesToSkip = FileAttributes.System,
                    IgnoreInaccessible = false,
                }
            )
        )
        {
            try
            {
                if (!IsPartial(d) && Directory.EnumerateFiles(d, "*.vpx").Any())
                {
                    folders.Add(d);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                result.Failed.Add($"{Path.GetFileName(d)}: {e.Message}");
            }
        }
        var loose = Directory.EnumerateFiles(tablesDir, "*.vpx").ToList();
        var total = folders.Count + loose.Count;
        var done = 0;

        // The folders of that name outside the source.
        List<string> Here(string name) =>
            settings
                .AllTablesDirs.Where(d => !SamePath(d, tablesDir))
                .Prepend(settings.TablesDir)
                .Select(d => Path.Combine(d, name))
                .Where(Directory.Exists)
                .ToList();
        bool AlreadyHere(string name) => Here(name).Count > 0;

        // A folder of the same name can hold a different table; only the same file counts as copied.
        void Skip(string name, string folderName, IEnumerable<string> vpxFiles)
        {
            result.Skipped.Add(name);
            foreach (var vpx in vpxFiles)
            {
                var same = Here(folderName)
                    .Select(d => Path.Combine(d, Path.GetFileName(vpx)))
                    .FirstOrDefault(f =>
                        File.Exists(f) && new FileInfo(f).Length == new FileInfo(vpx).Length
                    );
                if (same == null)
                {
                    result.NotCopied.Add(Path.GetFileName(vpx));
                }
                else if (listed)
                {
                    Moved(vpx, same);
                }
            }
        }

        status("Checking the space needed…");
        var needed = 0L;
        foreach (var src in folders.Where(f => !AlreadyHere(Path.GetFileName(f))))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                needed += Size(src);
                if (!File.Exists(Path.Combine(src, "vrtm.json")))
                {
                    needed += SharedSize(Directory.EnumerateFiles(src, "*.vpx").First(), src);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The copy reports it.
            }
        }
        foreach (var vpx in loose)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(vpx);
            if (!AlreadyHere(TableInstaller.SafeName(name)))
            {
                try
                {
                    needed += NamedLike(tablesDir, name).Sum(Size) + SharedSize(vpx, null);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // The copy reports it.
                }
            }
        }
        if ((freeSpace ?? FreeSpace)(settings.TablesDir) is { } free && needed > free)
        {
            throw new InvalidOperationException(
                $"Not enough space: copying needs about {Gigabytes(needed)} and the drive has {Gigabytes(free)} free. Nothing was copied."
            );
        }

        // The table's ROM, PuP pack and so on from the install's shared folders.
        long SharedSize(string vpx, string? folder)
        {
            try
            {
                return SharedParts(RomDetector.Inspect(vpx), pinmameDirs, pupDirs)
                    .Where(p => folder == null || !Path.Exists(Path.Combine(folder, p.Dest)))
                    .Where(p => Path.Exists(p.Src))
                    .DistinctBy(p => p.Dest)
                    .Sum(p => Size(p.Src));
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return 0; // the copy reports it
            }
        }

        foreach (var src in folders)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(src);
            status($"Copying {name} ({++done} of {total})…");
            var dest = Path.Combine(settings.TablesDir, name);
            var temp = dest + PartialSuffix;
            if (AlreadyHere(name))
            {
                Skip(name, name, Directory.EnumerateFiles(src, "*.vpx"));
                continue;
            }
            try
            {
                RemovePartial(temp); // left by a copy that was cut off
                CopyTree(src, temp);
                var vpx = Directory.EnumerateFiles(temp, "*.vpx").First();
                FinishTable(
                    temp,
                    vpx,
                    name,
                    pinmameDirs,
                    pupDirs,
                    musicDirs,
                    settings,
                    result.Notes
                );
                Directory.Move(temp, dest);
                result.Copied.Add(name);
                if (listed)
                {
                    foreach (var f in Directory.EnumerateFiles(src, "*.vpx"))
                    {
                        Moved(f, Path.Combine(dest, Path.GetFileName(f)));
                    }
                }
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                result.Failed.Add($"{name}: {e.Message}");
            }
            finally
            {
                RemovePartial(temp); // gone already when the copy finished
            }
        }

        foreach (var vpxSrc in loose)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(vpxSrc);
            status($"Copying {name} ({++done} of {total})…");
            var folderName = TableInstaller.SafeName(name);
            var dest = Path.Combine(settings.TablesDir, folderName);
            var temp = dest + PartialSuffix;
            if (AlreadyHere(folderName))
            {
                Skip(name, folderName, [vpxSrc]);
                continue;
            }
            try
            {
                RemovePartial(temp); // left by a copy that was cut off
                Directory.CreateDirectory(temp);
                foreach (var f in NamedLike(tablesDir, name))
                {
                    CopyFile(f, Path.Combine(temp, Path.GetFileName(f)));
                }

                FinishTable(
                    temp,
                    Path.Combine(temp, Path.GetFileName(vpxSrc)),
                    name,
                    pinmameDirs,
                    pupDirs,
                    musicDirs,
                    settings,
                    result.Notes
                );
                Directory.Move(temp, dest);
                result.Copied.Add(name);
                if (listed)
                {
                    Moved(vpxSrc, Path.Combine(dest, Path.GetFileName(vpxSrc)));
                }
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                result.Failed.Add($"{name}: {e.Message}");
            }
            finally
            {
                RemovePartial(temp); // gone already when the copy finished
            }
        }
        return result;

        // Favourites, plays, collections and chosen pictures are kept by path.
        void Moved(string from, string to)
        {
            TableInstaller.KeepStatsAndCollections(from, to, settings.SourcePath);
            KeepArtwork(from, to);
            moved?.Invoke(from, to);
        }
    }

    /// <summary>
    /// Pictures chosen for a table that didn't have a folder made by this app are under the app's data folder, by the
    /// table's path: they move into the new folder.
    /// </summary>
    static void KeepArtwork(string from, string to)
    {
        var old = UserArtwork.DataFolderFor(from);
        if (!Directory.Exists(old))
        {
            return;
        }

        try
        {
            var dest = Path.Combine(Path.GetDirectoryName(to)!, UserArtwork.FolderName);
            foreach (var picture in Directory.EnumerateFiles(old))
            {
                CopyIfMissing(picture, Path.Combine(dest, Path.GetFileName(picture)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The table is copied either way; at worst its pictures need choosing again.
        }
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
        foreach (var (src, part) in SharedParts(rom, pinmameDirs, pupDirs))
        {
            var dest = Path.Combine(folder, part);
            if (Directory.Exists(src))
            {
                CopyTreeIfMissing(src, dest);
            }
            else
            {
                CopyIfMissing(src, dest);
            }
        }
        var pupName = rom.UsesPup ? rom.PupName ?? rom.GameName : null;
        if (
            pupName != null
            && !Directory.Exists(Path.Combine(folder, PupPacks.FolderName, pupName))
        )
        {
            notes.Add($"{name}: its PuP pack \"{pupName}\" wasn't found in the install.");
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

    /// <summary>Where the table's files are in the install's shared folders, and where each goes in its folder.</summary>
    static IEnumerable<(string Src, string Dest)> SharedParts(
        VpxRomInfo rom,
        List<string> pinmameDirs,
        List<string> pupDirs
    )
    {
        if ((rom.NoRomNeeded ? null : rom.RomName) is { } romName)
        {
            foreach (var pm in pinmameDirs)
            {
                yield return (
                    Path.Combine(pm, "roms", romName + ".zip"),
                    Path.Combine("pinmame", "roms", romName + ".zip")
                );
                yield return (
                    Path.Combine(pm, "nvram", romName + ".nv"),
                    Path.Combine("pinmame", "nvram", romName + ".nv")
                );
                yield return (
                    Path.Combine(pm, "altsound", romName),
                    Path.Combine(AltPacks.SoundFolder, romName)
                );
                // altcolor\<rom> is sorted into serum\ or vni\ by FixLayout.
                yield return (
                    Path.Combine(pm, "altcolor", romName),
                    Path.Combine("altcolor", romName)
                );
            }
        }
        if ((rom.UsesPup ? rom.PupName ?? rom.GameName : null) is { } pupName)
        {
            foreach (var pup in pupDirs)
            {
                yield return (
                    Path.Combine(pup, pupName),
                    Path.Combine(PupPacks.FolderName, pupName)
                );
            }
        }
    }

    /// <summary>
    /// A loose table and the files named like it: backglass, settings, sidecar script, POV … Only that exact name:
    /// "Name.*" also finds another table's "Name.VR.vpx" and its files.
    /// </summary>
    static IEnumerable<string> NamedLike(string dir, string name) =>
        Directory
            .EnumerateFiles(dir, name + ".*")
            .Where(f =>
                Path.GetFileNameWithoutExtension(f)
                    .Equals(name, StringComparison.OrdinalIgnoreCase)
            );

    static long Size(string path) =>
        File.Exists(path)
            ? new FileInfo(path).Length
            : new DirectoryInfo(path)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Sum(f => f.Length);

    [System.Runtime.InteropServices.DllImport(
        "kernel32.dll",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode
    )]
    static extern bool GetDiskFreeSpaceExW(
        string directory,
        out ulong available,
        out ulong total,
        out ulong free
    );

    static long? FreeSpace(string dir)
    {
        try
        {
            var full = Path.GetFullPath(dir);
            if (!OperatingSystem.IsWindows())
            {
                return new DriveInfo(full).AvailableFreeSpace;
            }
            // Asked of the folder, not the drive letter: the folder may be a link to another drive.
            return GetDiskFreeSpaceExW(full, out var available, out _, out _)
                ? (long)available
                : null;
        }
        catch (Exception e)
            when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null; // a network path, say: copy and see
        }
    }

    static string Gigabytes(long bytes) => $"{bytes / 1073741824.0:0.0} GB";

    /// <summary>A half-copied table would be listed, and skipped as already there on the next try.</summary>
    static void RemovePartial(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static bool Inside(string folder, string root) =>
        Path.GetFullPath(folder)
            .TrimEnd(Path.DirectorySeparatorChar)
            .StartsWith(
                Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)
                    + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase
            );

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
