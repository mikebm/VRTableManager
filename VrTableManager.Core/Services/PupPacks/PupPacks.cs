using VrTableManager.Models;

namespace VrTableManager.Services;

/// <param name="Script">The folder the table script opens, when it uses PinUP Player and names it.</param>
/// <param name="Roms">The table's ROM names: packs that follow the DMD are named after the ROM.</param>
public sealed record PupNames(string? Script, IReadOnlyList<string> Roms)
{
    /// <summary>The script ships with <c>usePUP = False</c>: the pack only shows once that's set to True.</summary>
    public bool ScriptTurnsPupOff { get; init; }

    public IReadOnlyList<string> All =>
        (Script is { } s ? Roms.Prepend(s) : Roms)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}

/// <param name="Record">What to record in the table's manifest.</param>
/// <param name="Layout">The pack's layouts, and the VR one used if any.</param>
public sealed record PupInstall(InstalledAddon Record, PupLayout Layout);

/// <summary>
/// PinUP Player packs: videos for the backglass, DMD and topper. VPX 10.8.1's PUP plugin reads them from each
/// table's <c>pupvideos\</c>; Future Pinball reads them from PinUP Player's shared <c>PUPVideos\</c>. A pack folder
/// holds screens.pup, playlists.pup and triggers.pup beside its video folders. The folder name is what the table
/// script opens (<c>PuPlayer.Init pBackglass, "name"</c>); for ROM tables whose pack follows the DMD it's the ROM name.
/// Packs are only ever copied: the option .bat files and installers some ship with are never run.
/// </summary>
public static class PupPacks
{
    public const string FolderName = "pupvideos";

    /// <summary>The pack root: per-table for VPX, shared PinUPSystem storage for Future Pinball.</summary>
    public static string? VideosDirFor(InstalledTable table, AppSettings? settings = null) =>
        table.IsVpx ? Path.Combine(table.Folder, FolderName)
        : table.EngineInfo.SharedPupFolder && !string.IsNullOrWhiteSpace(settings?.FpPupVideosDir)
            ? settings.FpPupVideosDir
        : null;

    /// <summary>Files that mark a PuP pack folder.</summary>
    static readonly string[] PackFiles = ["screens.pup", "playlists.pup", "triggers.pup"];
    const string MissingPackFilesMessage =
        "No PuP pack in the download (no screens.pup or playlists.pup). It may be an add-on for another pack.";

    /// <summary>Folder names in packs that hold packs rather than being one.</summary>
    static readonly string[] Containers =
    [
        "pupvideos",
        "pinupsystem",
        "pinup",
        "pup",
        "puppack",
        "pup pack",
        "pup-pack",
    ];

    /// <summary>The catalog's tag for a table whose own page also offers its pack, as a file beside the .vpx.</summary>
    public const string BundledFeature = "incl. PuP";

    /// <summary>
    /// Packs for the table that can be downloaded: its own page first when the installed table file is tagged
    /// <see cref="BundledFeature"/> (the catalog then often has no PuP entry for it), then the game's packs, newest first.
    /// </summary>
    public static List<VpsFile> SourcesFor(VpsGame game, InstalledTable? t = null)
    {
        var packs = (game.PupPackFiles ?? [])
            .Where(f => Addons.UsableUrl(f) != null)
            .OrderByDescending(f => f.UpdatedAt ?? 0)
            .ToList();
        if (
            t != null
            && game.TableFiles?.FirstOrDefault(f => f.Id == t.Manifest.TableFileId) is { } tf
            && VpsCatalog.HasFeature(tf, BundledFeature)
            && Addons.UsableUrl(tf) != null
        )
        {
            packs.Insert(0, tf);
        }

        return packs;
    }

    /// <summary>"v1.1 by Hawkeyez88, Xkane47 — Mini PUP-pack", or for a table's own page "From the table's page (v1.0.1)".</summary>
    public static string Describe(VpsFile f) =>
        f is VpsTableFile
            ? "From the table's page"
                + (
                    string.IsNullOrWhiteSpace(f.Version)
                        ? ""
                        : $" (v{f.Version.Trim().TrimStart('v', 'V')})"
                )
            : Addons.Describe(f, "PuP pack");

    /// <summary>The pack folders relevant to this table, and which one this app installed.</summary>
    public static AddonState StateOf(InstalledTable t, AppSettings? settings = null)
    {
        var root = VideosDirFor(t, settings);
        if (root == null)
        {
            return AddonState.None;
        }
        if (!Directory.Exists(root))
        {
            return AddonState.None;
        }

        var folders = Directory
            .EnumerateDirectories(root)
            .Where(d => !Addons.IsSwapFolder(d) && IsPackFolder(d))
            .Select(d => Path.GetFileName(d)!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (
            t.Manifest.PupPack is { MediaOnly: true } mediaOnly
            && Directory.Exists(Path.Combine(root, mediaOnly.Folder))
            && !folders.Contains(mediaOnly.Folder, StringComparer.OrdinalIgnoreCase)
        )
        {
            folders.Add(mediaOnly.Folder);
        }
        if (t.EngineInfo.SharedPupFolder)
        {
            // PUPVideos is shared by all FP tables; only a pack this table tracks (or names) belongs on its card.
            var names = PupNamesForState(t);
            folders.RemoveAll(f =>
                !f.Equals(t.Manifest.PupPack?.Folder, StringComparison.OrdinalIgnoreCase)
                && !names.Contains(f, StringComparer.OrdinalIgnoreCase)
            );
        }
        var tracked =
            t.Manifest.PupPack is { } p
            && folders.Contains(p.Folder, StringComparer.OrdinalIgnoreCase)
                ? p
                : null;
        // A pack this app installed with none of its videos (before packs shipped like Futurama's were
        // recognised, only one layout's files went in): not installed, so the table offers it again.
        if (tracked is { MediaOnly: false } && LacksMedia(Path.Combine(root, tracked.Folder)))
        {
            folders.RemoveAll(f => f.Equals(tracked.Folder, StringComparison.OrdinalIgnoreCase));
            tracked = null;
        }
        return new(tracked, folders);
    }

    /// <summary>
    /// The pack's playlists.pup names folders and not one of them is there. A working pack is those folders;
    /// anything unreadable or unusual counts as fine.
    /// </summary>
    public static bool LacksMedia(string pack)
    {
        try
        {
            var file = Path.Combine(pack, "playlists.pup");
            if (!File.Exists(file))
            {
                return false;
            }

            var lines = File.ReadLines(file).Take(500).ToList();
            if (lines.Count < 2)
            {
                return false;
            }

            var column = Array.FindIndex(
                PupPackOptions.CsvFields(lines[0]).ToArray(),
                h => h.Trim().Equals("Folder", StringComparison.OrdinalIgnoreCase)
            );
            if (column < 0)
            {
                return false;
            }

            var named = lines
                .Skip(1)
                .Select(l => PupPackOptions.CsvFields(l))
                .Where(c => c.Count > column)
                .Select(c => c[column].Trim())
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return named.Count > 0 && !named.Any(n => Directory.Exists(Path.Combine(pack, n)));
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The names a table may open its pack under: the script's own (<see cref="TableManifest.PupName"/>, or read
    /// now for tables installed before it was recorded) and its ROM names (packs that follow the DMD).
    /// </summary>
    public static PupNames ExpectedNames(InstalledTable t)
    {
        // Read the script each time: the user may have edited it (usePUP) since it was installed.
        var info = File.Exists(t.TablePath) ? RomDetector.Inspect(t.TablePath) : null;
        var pupName = info is { UsesPup: true }
            ? info.PupName ?? info.GameName
            : t.Manifest.PupName;
        // A table without a ROM still has a game name, which a pack with no folder of its own takes (Game of
        // Thrones: "gameofthrones").
        var roms = t.Manifest.RomNames;
        if (roms.Count == 0 && info?.GameName is { Length: > 0 } game && game.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
        {
            roms = [game];
        }
        return new(string.IsNullOrWhiteSpace(pupName) ? null : pupName, roms)
        {
            ScriptTurnsPupOff = info?.PupOff == true,
        };
    }

    /// <summary>A pack folder <see cref="MatchScriptName"/> renamed: its new name, and what it did for the log.</summary>
    public sealed record PackRename(string Name, string Done);

    /// <summary>
    /// A VPX table's pack installed under another name than the one its script opens (installed before the name
    /// could be read, as Dark Princess's <c>DPPup.B2SInit "", "darkprincess_e312"</c> was, or renamed by hand):
    /// the folder takes the script's name. The table's record isn't touched: <see cref="RecordScriptName"/> does
    /// that, on the thread that owns it. When a folder of the script's name is there already beside the pack's
    /// own, both stay as they are (which one the user wants isn't known, and the record keeps tracking the one
    /// this app installed). Returns what it did, or null when nothing needed doing. Never throws.
    /// </summary>
    public static PackRename? MatchScriptName(InstalledTable t)
    {
        try
        {
            if (!t.IsVpx || t.Manifest.PupPack is not { } pack || VideosDirFor(t) is not { } root)
            {
                return null;
            }
            var script = File.Exists(t.TablePath) ? RomDetector.Inspect(t.TablePath) : null;
            // Without the script driving PuP, the plugin looks for the ROM's name (Star Trek's pack came as
            // st_161hc, its script runs st_161h). Only a folder for the same game: "st_" both.
            var name = script switch
            {
                { UsesPup: true } => script.PupName,
                { UsesPinMame: true, GameName: { } rom } when SameGame(rom, pack.Folder) => rom,
                _ => null,
            };
            if (
                string.IsNullOrWhiteSpace(name)
                || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || name.Equals(pack.Folder, StringComparison.OrdinalIgnoreCase)
            )
            {
                return null;
            }

            var current = Path.Combine(root, pack.Folder);
            var wanted = Path.Combine(root, name);
            var hasCurrent = Directory.Exists(current);
            if (Directory.Exists(wanted))
            {
                // Renamed by hand already: only the record is behind. With the pack's own folder still there too,
                // re-pointing the record would leave that folder untracked, so nothing changes.
                return hasCurrent
                    ? null
                    : new(name, $"its PuP pack is the \"{name}\" folder the script opens");
            }
            if (!hasCurrent)
            {
                return null;
            }

            Directory.Move(current, wanted);
            return new(
                name,
                $"moved its PuP pack from \"{pack.Folder}\" to \"{name}\", the folder the script opens"
            );
        }
        catch (Exception)
        {
            return null; // a launch goes ahead with the pack where it is
        }
    }

    // ROM names start with the game's short name: "st_161h", "st_161hc".
    static bool SameGame(string rom, string folder) =>
        rom.IndexOf('_') is > 0 and var end
        && folder.StartsWith(rom[..(end + 1)], StringComparison.OrdinalIgnoreCase);

    /// <summary>The table's record follows a folder <see cref="MatchScriptName"/> renamed. Never throws.</summary>
    public static void RecordScriptName(InstalledTable t, PackRename rename)
    {
        try
        {
            if (t.Manifest.PupPack is { } pack)
            {
                pack.Folder = rename.Name;
            }
            t.Manifest.PupName = rename.Name;
            TableInstaller.SaveManifest(t);
        }
        catch (Exception) { } // the folder is right; the record catches up on the next launch
    }

    /// <summary>
    /// Puts a downloaded pack into <c>&lt;table&gt;\pupvideos\&lt;name&gt;</c>, replacing the pack this app
    /// installed before (an update) and any folder already under that name, and switches it to its VR layout
    /// when it has one (<see cref="PupPackOptions"/>). Returns what to record in the table's manifest (saving it
    /// is up to the caller) and what was found about the pack's layouts.
    /// </summary>
    public static PupInstall Install(
        string downloaded,
        InstalledTable table,
        VpsFile file,
        PupNames expectedNames,
        Action<string>? status = null,
        string? password = null,
        AppSettings? settings = null
    )
    {
        var staging = Addons.StagingDir("pup");
        try
        {
            status?.Invoke("Unpacking the PuP pack…");
            Addons.Unpack(
                downloaded,
                staging,
                () => PackRoots(staging).Count > 0,
                "PuP pack",
                password: password
            );
            var roots = PackRoots(staging);
            if (roots.Count == 0)
            {
                throw new InvalidDataException(MissingPackFilesMessage);
            }

            var (root, name) = Choose(roots, staging, expectedNames);
            var pupDir =
                VideosDirFor(table, settings)
                ?? throw new InvalidOperationException(
                    "Choose the PinUPSystem PUPVideos folder on Setup → Future Pinball before installing a Future Pinball PuP pack."
                );
            var dest = Path.Combine(pupDir, TableInstaller.SafeName(name));
            status?.Invoke(
                table.EngineInfo.SharedPupFolder
                    ? $"Installing to {dest}…"
                    : $"Installing to {FolderName}\\{Path.GetFileName(dest)}…"
            );
            Directory.CreateDirectory(pupDir);

            // In beside the old pack first, and only then swapped for it: a copy that fails halfway (a full disk)
            // leaves the old pack as it was.
            var fresh = dest + Addons.NewSuffix;
            Addons.CleanUpSwap(dest); // what an install cut off here left behind
            try
            {
                Addons.MoveTree(root, fresh);
                Addons.SwapIn(fresh, dest);
            }
            catch
            {
                Addons.TryDeleteFolder(fresh);
                throw;
            }

            // An update may come under another folder name; the old one would only take up space.
            if (
                !table.EngineInfo.SharedPupFolder
                && table.Manifest.PupPack is { Folder: { Length: > 0 } old }
                && !old.Equals(Path.GetFileName(dest), StringComparison.OrdinalIgnoreCase)
            )
            {
                Addons.TryDeleteFolder(Path.Combine(pupDir, old));
                Addons.TryDeleteFolder(Path.Combine(pupDir, old) + Addons.OldSuffix);
                Addons.TryDeleteFolder(Path.Combine(pupDir, old) + Addons.NewSuffix);
            }

            status?.Invoke("Checking the pack's layouts…");
            var layout = PupPackOptions.SetUpForVr(dest);
            return new(Addons.NewRecord(file, FolderName, Path.GetFileName(dest)), layout);
        }
        finally
        {
            try
            {
                Directory.Delete(staging, true);
            }
            catch { } // best-effort cleanup of a temp leftover
        }
    }

    public static bool IsMissingPackFilesError(InvalidDataException error) =>
        error.Message.Equals(MissingPackFilesMessage, StringComparison.Ordinal);

    /// <summary>Extracts a manually selected media-only archive into the table's PuPVideos directory.</summary>
    public static string ExtractMediaOnly(
        string archive,
        InstalledTable table,
        Action<string>? status = null,
        string? password = null,
        AppSettings? settings = null
    )
    {
        if (!Addons.IsArchive(archive))
        {
            throw new InvalidDataException(
                $"Expected a PuP pack archive, got {Path.GetFileName(archive)}."
            );
        }

        var pupDir =
            VideosDirFor(table, settings)
            ?? throw new InvalidOperationException(
                "Choose the PinUPSystem PUPVideos folder on Setup → Future Pinball before installing a Future Pinball PuP pack."
            );
        var staging = Addons.StagingDir("pup-media");
        try
        {
            status?.Invoke("Unpacking the media-only PuP archive…");
            TableInstaller.Extract(archive, staging, password);
            var directories = Directory.EnumerateDirectories(staging).ToList();
            var files = Directory.EnumerateFiles(staging).ToList();
            var expected = ExpectedNames(table);
            string? namedRoot = null;
            foreach (var expectedName in expected.All)
            {
                var matching = Directory
                    .EnumerateDirectories(staging, "*", SearchOption.AllDirectories)
                    .Where(d =>
                        Path.GetFileName(d).Equals(expectedName, StringComparison.OrdinalIgnoreCase)
                    )
                    .ToList();
                if (matching.Count == 0)
                {
                    continue;
                }

                var outermost = matching
                    .Where(d =>
                        !matching.Any(parent =>
                            d.StartsWith(
                                parent.TrimEnd('\\', '/') + Path.DirectorySeparatorChar,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                    )
                    .ToList();
                if (outermost.Count != 1)
                {
                    throw new InvalidDataException(
                        $"The media-only PuP archive has multiple folders named {expectedName}; cannot choose which one belongs to this table."
                    );
                }

                namedRoot = outermost[0];
                break;
            }

            var (source, name) =
                namedRoot != null ? (namedRoot, Path.GetFileName(namedRoot))
                : directories.Count == 1 && files.Count == 0
                    ? (directories[0], Path.GetFileName(directories[0]))
                : (staging, Path.GetFileNameWithoutExtension(archive));
            var safeName = TableInstaller.SafeName(name);
            var dest = Path.Combine(pupDir, safeName);
            if (File.Exists(dest))
            {
                throw new IOException(
                    $"A file named {Path.GetFileName(dest)} already exists in the PuPVideos folder."
                );
            }

            status?.Invoke($"Installing media into {FolderName}\\{Path.GetFileName(dest)}…");
            var fresh = dest + Addons.NewSuffix;
            Addons.CleanUpSwap(dest);
            try
            {
                Addons.MoveTree(source, fresh);
                Addons.SwapIn(fresh, dest);
            }
            catch
            {
                Addons.TryDeleteFolder(fresh);
                throw;
            }

            return Path.GetFileName(dest);
        }
        finally
        {
            try
            {
                Directory.Delete(staging, true);
            }
            catch { } // best-effort cleanup of a temp leftover
        }
    }

    /// <summary>Deletes the pack this app installed (or, given a name, that pack folder) from the table's pupvideos\.</summary>
    public static void Remove(
        InstalledTable table,
        string? folder = null,
        AppSettings? settings = null,
        bool removeFiles = true
    )
    {
        folder ??= table.Manifest.PupPack?.Folder;
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        var pupDir = VideosDirFor(table, settings);
        if (pupDir == null || !removeFiles)
        {
            return;
        }
        Addons.DeleteFolder(Path.Combine(pupDir, folder));
        // Leftovers of an update that was cut short (Addons.SwapIn) go with it.
        Addons.DeleteFolder(Path.Combine(pupDir, folder) + Addons.OldSuffix);
        Addons.DeleteFolder(Path.Combine(pupDir, folder) + Addons.NewSuffix);
        if (!table.EngineInfo.SharedPupFolder)
        {
            Addons.DeleteIfEmpty(pupDir);
        }
    }

    public static bool IsUsedByAnotherFuturePinballTable(
        InstalledTable table,
        string folder,
        IEnumerable<InstalledTable> tables
    ) =>
        table.EngineInfo.SharedPupFolder
        && tables.Any(other =>
            !ReferenceEquals(other, table)
            && other.EngineInfo.SharedPupFolder
            && (
                string.Equals(
                    other.Manifest.PupPack?.Folder,
                    folder,
                    StringComparison.OrdinalIgnoreCase
                )
                || string.Equals(other.Manifest.PupName, folder, StringComparison.OrdinalIgnoreCase)
            )
        );

    public static void RemoveReplaced(
        InstalledTable table,
        InstalledAddon? previous,
        string replacementFolder,
        IEnumerable<InstalledTable> tables,
        AppSettings? settings = null
    )
    {
        if (
            previous == null
            || previous.Folder.Equals(replacementFolder, StringComparison.OrdinalIgnoreCase)
            || IsUsedByAnotherFuturePinballTable(table, previous.Folder, tables)
        )
        {
            return;
        }

        Remove(table, previous.Folder, settings);
    }

    static IReadOnlyList<string> PupNamesForState(InstalledTable table) =>
        string.IsNullOrWhiteSpace(table.Manifest.PupName) ? [] : [table.Manifest.PupName];

    /// <summary>
    /// Which pack folder to install and the name to give it. The script's name wins when it's known
    /// (it's what PinUP opens); otherwise the pack's own folder name, which authors set to the ROM or
    /// table name. A pack at the top of the archive with no folder of its own needs one of the expected names.
    /// </summary>
    public static (string root, string name) Choose(
        IReadOnlyList<string> roots,
        string staging,
        PupNames expected
    )
    {
        string NameOf(string r) => Path.GetFileName(r.TrimEnd('\\', '/'));
        bool Unnamed(string r) =>
            string.Equals(
                Path.GetFullPath(r).TrimEnd('\\', '/'),
                Path.GetFullPath(staging).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase
            ) || Containers.Contains(NameOf(r).ToLowerInvariant());
        var all = expected.All;

        var root =
            roots.FirstOrDefault(r => all.Contains(NameOf(r), StringComparer.OrdinalIgnoreCase))
            ?? (
                roots.Count == 1
                    ? roots[0]
                    : roots
                        .OrderByDescending(r =>
                            Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories).Count()
                        )
                        .First()
            );
        if (Unnamed(root))
        {
            return (
                root,
                all.FirstOrDefault()
                    ?? throw new InvalidDataException(
                        "The PuP pack has no folder name and the table doesn't say which one it opens."
                    )
            );
        }

        var own = NameOf(root);
        return (
            root,
            expected.Script is { } s && !s.Equals(own, StringComparison.OrdinalIgnoreCase) ? s : own
        );
    }

    /// <summary>Topmost folders under <paramref name="dir"/> that are PuP packs (backup copies inside a pack don't count).</summary>
    public static List<string> PackRoots(string dir) => Addons.Roots(dir, IsPackFolder);

    /// <summary>
    /// A folder with the pack files at its top, or one whose only .pup files are in its layouts
    /// (<c>PuP-Pack_Options\&lt;layout&gt;\screens.pup</c>, as Futurama ships): that folder holds the videos, and
    /// the layouts are copied into it on install, so it's the pack rather than each layout.
    /// </summary>
    static bool IsPackFolder(string dir) =>
        HasPackFiles(dir)
        // The .bat files that switch layouts sit beside the options folder. Without them it's just a folder
        // named Options (in an archive, or in pupvideos\ beside other packs), not a pack's layouts.
        || Directory
            .EnumerateFiles(dir)
            .Any(f => Path.GetExtension(f).ToLowerInvariant() is ".bat" or ".cmd")
            && Directory
                .EnumerateDirectories(dir)
                .Any(d =>
                    PupPackOptions.IsOptionsFolder(Path.GetFileName(d))
                    && Directory.EnumerateDirectories(d).Any(HasPackFiles)
                );

    static bool HasPackFiles(string dir) =>
        Directory
            .EnumerateFiles(dir)
            .Any(f => PackFiles.Contains(Path.GetFileName(f).ToLowerInvariant()));
}
