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

    /// <summary>
    /// The skipped tables copied by an earlier import that got what they were missing from the install this time
    /// (a PuP pack, a backglass, a ROM).
    /// </summary>
    public List<string> Filled { get; } = [];

    /// <summary>The folders of the tables copied or filled.</summary>
    public List<string> Changed { get; } = [];
}

/// <summary>
/// Copies the tables of another VPX install (a cabinet setup, an older copy of VPX, another PC's
/// folder) into this app's tables folder, in the per-table layout VPX 10.9 expects. The source
/// is only read, never changed.
/// <list type="bullet">
/// <item>Table folders (already one folder per table) are copied whole.</item>
/// <item>Loose .vpx files get their own folder, with the files named like them (.directb2s, .ini,
/// .vbs …) and, from the install's shared folders, their ROM, NVRAM, AltSound, AltColor and PuP pack.
/// A backglass named differently is matched by name (<see cref="OtherNamedBackglass"/>).</item>
/// <item>Tables an earlier import copied are left as they are, but get what they're still missing from the
/// install's shared folders (a PuP pack, a backglass, a ROM): nothing already there is replaced.</item>
/// </list>
/// </summary>
public static class TableImport
{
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

        // What each source table's script says (ROM, PuP pack), read once: the space check and the copy both need it.
        var scripts = new Dictionary<string, VpxRomInfo?>(StringComparer.OrdinalIgnoreCase);
        VpxRomInfo? Script(string vpx)
        {
            if (!scripts.TryGetValue(vpx, out var info))
            {
                try
                {
                    info = RomDetector.Inspect(vpx);
                }
                catch (Exception e)
                    when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    info = null; // the copy reports it
                }
                scripts[vpx] = info;
            }
            return info;
        }

        // All tables in one folder (as VPX 10.8 setups often have them): a backglass may be named differently from
        // its table. Only one named like no table there is a candidate.
        var unclaimed = UnclaimedBackglasses(tablesDir, loose);
        string? OtherBackglass(string vpx) =>
            unclaimed.Count == 0 || File.Exists(Path.ChangeExtension(vpx, Backglasses.Ext))
                ? null
                : OtherNamedBackglass(
                    vpx,
                    unclaimed,
                    Script(vpx) is { NoRomNeeded: false } s ? s.RomName : null
                );

        // A table an earlier import (or a download) put here: the same file, in this app's tables folder, with a
        // vrtm.json that isn't marked as a folder you set up yourself. It may still lack what the install has.
        (string Folder, TableManifest Manifest)? Fillable(string folderName, string vpx)
        {
            var folder = Path.Combine(settings.TablesDir, folderName);
            var same = Path.Combine(folder, Path.GetFileName(vpx));
            var manifest = Path.Combine(folder, "vrtm.json");
            try
            {
                return
                    File.Exists(same)
                    && new FileInfo(same).Length == new FileInfo(vpx).Length
                    && File.Exists(manifest)
                    && JsonSerializer.Deserialize<TableManifest>(File.ReadAllText(manifest))
                        is { UserFolder: false } m
                    ? (folder, m)
                    : null;
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }

        // What a table copied earlier lacks that the install has: its ROM and the parent sets it needs, NVRAM,
        // AltSound, AltColor, PuP pack.
        List<(string Src, string Dest)> Missing(string folder, string vpx, TableManifest m)
        {
            var parents = m
                .RomParents.Where(p =>
                    !string.IsNullOrWhiteSpace(p)
                    && p.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                )
                .SelectMany(p =>
                    pinmameDirs.Select(pm =>
                        (
                            Src: Path.Combine(pm, "roms", p + ".zip"),
                            Dest: Path.Combine("pinmame", "roms", p + ".zip")
                        )
                    )
                );
            var parts = Script(vpx) is { } rom ? SharedParts(rom, pinmameDirs, pupDirs) : [];
            return parts
                .Concat(parents)
                .Where(p => Path.Exists(p.Src))
                .DistinctBy(p => p.Dest, StringComparer.OrdinalIgnoreCase)
                .Where(p => !HasPart(folder, p.Dest))
                .ToList();
        }

        // The backglass a loose table copied earlier lacks: named like it in the install, else matched by name.
        string? MissingBackglass(string folder, string vpx)
        {
            if (
                File.Exists(
                    Path.Combine(folder, Path.GetFileNameWithoutExtension(vpx) + Backglasses.Ext)
                )
            )
            {
                return null;
            }
            var source = Path.ChangeExtension(vpx, Backglasses.Ext);
            return File.Exists(source) ? source : OtherBackglass(vpx);
        }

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
        void Skip(string name, string folderName, IEnumerable<string> vpxFiles, bool isLoose)
        {
            result.Skipped.Add(name);
            var filled = false;
            foreach (var vpx in vpxFiles)
            {
                if (Fillable(folderName, vpx) is { } fill)
                {
                    try
                    {
                        if (Fill(fill.Folder, vpx, fill.Manifest, isLoose, name))
                        {
                            filled = true;
                            result.Changed.Add(fill.Folder);
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        result.Failed.Add($"{name}: couldn't add what it was missing: {e.Message}");
                    }
                }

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
            if (filled)
            {
                result.Filled.Add(name);
            }
        }

        // What filling a table copied earlier would add (see Fill).
        long FillSize(string vpx, (string Folder, TableManifest Manifest) fill, bool isLoose) =>
            Missing(fill.Folder, vpx, fill.Manifest).Sum(p => Size(p.Src))
            + (isLoose && MissingBackglass(fill.Folder, vpx) is { } b2s ? Size(b2s) : 0);

        status("Checking the space needed…");
        var needed = 0L;
        foreach (var src in folders)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var name = Path.GetFileName(src);
                if (AlreadyHere(name))
                {
                    // Only what it still lacks: the table itself is there.
                    foreach (var vpx in Directory.EnumerateFiles(src, "*.vpx"))
                    {
                        if (Fillable(name, vpx) is { } fill)
                        {
                            needed += FillSize(vpx, fill, isLoose: false);
                        }
                    }
                    continue;
                }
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
            var folderName = TableInstaller.SafeName(name);
            try
            {
                if (!AlreadyHere(folderName))
                {
                    needed +=
                        NamedLike(tablesDir, name).Sum(Size)
                        + SharedSize(vpx, null)
                        + (OtherBackglass(vpx) is { } b2s ? Size(b2s) : 0);
                }
                else if (Fillable(folderName, vpx) is { } fill)
                {
                    needed += FillSize(vpx, fill, isLoose: true);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The copy reports it.
            }
        }
        if ((freeSpace ?? FreeSpace)(settings.TablesDir) is { } free && needed > free)
        {
            throw new InvalidOperationException(
                $"Not enough space: copying needs about {Gigabytes(needed)} and the drive has {Gigabytes(free)} free. Nothing was copied."
            );
        }

        // The table's ROM, PuP pack and so on from the install's shared folders, less what the folder has.
        long SharedSize(string vpx, string? folder)
        {
            try
            {
                return Script(vpx) is { } rom
                    ? SharedParts(rom, pinmameDirs, pupDirs)
                        .Where(p => folder == null || !HasPart(folder, p.Dest))
                        .Where(p => Path.Exists(p.Src))
                        .DistinctBy(p => p.Dest)
                        .Sum(p => Size(p.Src))
                    : 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return 0; // the copy reports it
            }
        }

        // Brings a table copied earlier what it lacks from the install: its ROM, PuP pack and so on, and a loose
        // table's backglass. Nothing there is replaced. True when anything was added.
        bool Fill(string folder, string vpx, TableManifest m, bool isLoose, string name)
        {
            var added = false;
            foreach (var (src, part) in Missing(folder, vpx, m))
            {
                ct.ThrowIfCancellationRequested();
                var dest = Path.Combine(folder, part);
                if (Directory.Exists(src))
                {
                    // Under another name until whole: a pack cut off half-way would count as there next time.
                    var temp = dest + PartialSuffix;
                    RemovePartial(temp);
                    try
                    {
                        CopyTree(src, temp);
                        Directory.Move(temp, dest);
                    }
                    finally
                    {
                        RemovePartial(temp);
                    }
                }
                else
                {
                    CopyFile(src, dest);
                }
                added = true;
            }

            if (isLoose && MissingBackglass(folder, vpx) is { } from)
            {
                CopyFile(
                    from,
                    Path.Combine(folder, Path.GetFileNameWithoutExtension(vpx) + Backglasses.Ext)
                );
                added = true;
                if (!SamePath(from, Path.ChangeExtension(vpx, Backglasses.Ext)))
                {
                    result.Notes.Add(
                        $"{name}: its backglass is \"{Path.GetFileName(from)}\", matched by name."
                    );
                }
            }

            if (added)
            {
                AltPacks.FixLayout(folder);
            }
            return added;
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
                Skip(name, name, Directory.EnumerateFiles(src, "*.vpx"), isLoose: false);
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
                result.Changed.Add(dest);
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
                Skip(name, folderName, [vpxSrc], isLoose: true);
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
                // VPX looks for the backglass under the table's own name, so it's copied in under that.
                if (OtherBackglass(vpxSrc) is { } b2s)
                {
                    CopyFile(
                        b2s,
                        Path.ChangeExtension(
                            Path.Combine(temp, Path.GetFileName(vpxSrc)),
                            Backglasses.Ext
                        )
                    );
                    result.Notes.Add(
                        $"{name}: its backglass is \"{Path.GetFileName(b2s)}\", matched by name."
                    );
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
                result.Changed.Add(dest);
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
                    File.WriteAllText(
                        manifestPath,
                        JsonSerializer.Serialize(copied, JsonDefaults.Indented)
                    );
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

        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, JsonDefaults.Indented));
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
        // The pack the script opens; with no PuP in the script, one named after the ROM (or what it's an alias
        // of), which PinUP Player starts from the DMD. Many ROM tables' packs are only that.
        IEnumerable<string?> pupNames =
            rom.UsesPup ? [rom.PupName ?? rom.GameName]
            : rom.NoRomNeeded || rom.RomName == null ? []
            : [rom.RomName, .. rom.AliasTargets];
        foreach (
            var pupName in pupNames
                .Where(n =>
                    !string.IsNullOrWhiteSpace(n)
                    && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                    && n is not ("." or "..")
                )
                .Distinct(StringComparer.OrdinalIgnoreCase)
        )
        {
            foreach (var pup in pupDirs)
            {
                yield return (
                    Path.Combine(pup, pupName!),
                    Path.Combine(PupPacks.FolderName, pupName!)
                );
            }
        }
    }

    /// <summary>
    /// The table folder has that part already: an AltColor folder counts once <see cref="AltPacks.FixLayout"/> has
    /// moved it to serum\ or vni\.
    /// </summary>
    static bool HasPart(string folder, string part)
    {
        if (Path.Exists(Path.Combine(folder, part)))
        {
            return true;
        }
        var altcolor = "altcolor" + Path.DirectorySeparatorChar;
        if (!part.StartsWith(altcolor, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var rom = part[altcolor.Length..];
        return Directory.Exists(Path.Combine(folder, AltPacks.SerumFolder, rom))
            || Directory.Exists(Path.Combine(folder, AltPacks.VniFolder, rom));
    }

    /// <summary>The backglasses in <paramref name="dir"/> not named like any of its loose tables.</summary>
    static List<string> UnclaimedBackglasses(string dir, IEnumerable<string> loose)
    {
        var tables = loose
            .Select(Path.GetFileNameWithoutExtension)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            return Directory
                .EnumerateFiles(dir, "*" + Backglasses.Ext)
                .Where(f => !tables.Contains(Path.GetFileNameWithoutExtension(f)))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// The backglass a loose table has under another name, from <paramref name="unclaimed"/> (backglasses not named
    /// like any table in the folder), or null when none fits surely. In order:
    /// <list type="bullet">
    /// <item>named after the table's ROM ("afm_113b.directb2s");</item>
    /// <item>the same game words, the rest aside: "Attack from Mars (Bally 1995).directb2s" for
    /// "AttackFromMars VPW 2.0.vpx" (brackets, numbers and words like VPW, VR, mod don't count);</item>
    /// <item>a backglass of three or more words, all in the table's name ("Attack from Mars" for
    /// "Attack from Mars Chrome Edition"). Not of fewer: "Star Wars" isn't "Star Wars Episode I".</item>
    /// </list>
    /// Each only when exactly one backglass fits.
    /// </summary>
    public static string? OtherNamedBackglass(
        string table,
        IReadOnlyList<string> unclaimed,
        string? rom
    )
    {
        if (unclaimed.Count == 0)
        {
            return null;
        }

        if (
            !string.IsNullOrWhiteSpace(rom)
            && unclaimed.FirstOrDefault(f =>
                Path.GetFileNameWithoutExtension(f).Equals(rom, StringComparison.OrdinalIgnoreCase)
            )
                is { } byRom
        )
        {
            return byRom;
        }

        var mine = TableFileMatch.TitleWords(Path.GetFileNameWithoutExtension(table));
        if (mine.Count == 0)
        {
            return null;
        }
        var mineSet = mine.ToHashSet();
        var mineJoined = string.Concat(mine);
        var words = unclaimed
            .Select(f => (f, w: TableFileMatch.TitleWords(Path.GetFileNameWithoutExtension(f))))
            .Where(x => x.w.Count > 0)
            .ToList();

        var same = words
            .Where(x => string.Concat(x.w) == mineJoined || x.w.ToHashSet().SetEquals(mineSet))
            .ToList();
        if (same.Count > 0)
        {
            return same.Count == 1 ? same[0].f : null;
        }

        // "AttackFromMars_DarthVito" holds attack, from, mars run together.
        var within = words
            .Where(x =>
                x.w.Count >= 3
                && x.w.All(w => mineSet.Contains(w) || (w.Length >= 3 && mineJoined.Contains(w)))
            )
            .ToList();
        return within.Count == 1 ? within[0].f : null;
    }

    /// <summary>
    /// A loose table and the files named like it: backglass, settings, sidecar script, POV … Only that exact name:
    /// "Name.*" also finds another table's "Name.VR.vpx" and its files.
    /// </summary>
    static IEnumerable<string> NamedLike(string dir, string name) =>
        Directory
            .EnumerateFiles(dir, name + ".*")
            .Where(f =>
                Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase)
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
