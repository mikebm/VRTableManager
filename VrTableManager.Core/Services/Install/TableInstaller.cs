using System.Text.Json;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;
using VrTableManager.Lobby;
using VrTableManager.Models;

namespace VrTableManager.Services;

public sealed class ArchivePasswordRequiredException(
    string archivePath,
    bool incorrect = false,
    Exception? innerException = null
)
    : Exception(
        incorrect
            ? $"The password for {Path.GetFileName(archivePath)} was not accepted."
            : $"{Path.GetFileName(archivePath)} is password-protected.",
        innerException
    )
{
    public string ArchivePath { get; } = archivePath;
    public bool IncorrectPassword { get; } = incorrect;
}

public sealed record InstalledTable(TableManifest Manifest, string TablePath, string Folder)
{
    public bool IsVpx => Manifest.Engine == TableManifest.Vpx;

    /// <summary>What the table's engine can do (see <see cref="IPinballEngine"/>).</summary>
    public IPinballEngine EngineInfo => Engines.For(Manifest.Engine);

    /// <summary>
    /// The table shares its folder with other tables (a loose .vpx straight in the tables folder, a Future Pinball
    /// table in FP's Tables folder), so nothing kept per folder (lobby video, add-ons) can be this table's alone.
    /// </summary>
    public bool SharedFolder { get; init; }

    /// <summary>
    /// Set on a table from the saved list (<see cref="TableListCache"/>), not yet read from its folder: what would
    /// take looking there is answered from this. Null for a table read from disk.
    /// </summary>
    public TableOnDisk? Saved { get; init; }

    /// <summary>Something an install couldn't do that the finished job should say (set by <see cref="TableInstaller.InstallAsync"/>).</summary>
    public string? InstallNote { get; set; }

    /// <summary>
    /// A VPX table in a folder of its own: media kept per table folder (lobby video, loading video, wheel art) can be
    /// its own.
    /// </summary>
    public bool HasOwnFolder => IsVpx && !SharedFolder;

    /// <summary>
    /// The ROM(s) to add when none is in pinmame/roms yet. A table loads exactly one ROM: when the
    /// script's cGameName was found this is that one name; otherwise it's VPS's candidates, any of
    /// which will do.
    /// </summary>
    public IReadOnlyList<string> MissingRoms
    {
        get
        {
            if (Saved != null)
            {
                return Saved.MissingRoms;
            }

            if (!IsVpx || Manifest.RomNames.Count == 0)
            {
                return [];
            }

            bool Has(string r) => File.Exists(Path.Combine(Folder, "pinmame", "roms", r + ".zip"));
            if (!Manifest.RomNames.Any(Has))
            {
                return Manifest.RomNames;
            }
            // The ROM is there; a clone may still need its parent set.
            return Manifest.RomParents.Where(p => !Has(p)).ToList();
        }
    }

    /// <summary>
    /// An install into this folder started but never finished (app closed or crashed mid-copy),
    /// so files may be missing. Reinstalling fixes it.
    /// </summary>
    public bool IsIncomplete =>
        Saved?.IsIncomplete
        ?? (IsVpx && File.Exists(Path.Combine(Folder, TableInstaller.InstallingMarker)));

    /// <summary>The first of the manifest's ROMs that's in pinmame/roms, or null.</summary>
    public string? LoadedRom =>
        Saved != null
            ? Saved.LoadedRom
            : Manifest.RomNames.FirstOrDefault(r =>
                File.Exists(Path.Combine(Folder, "pinmame", "roms", r + ".zip"))
            );

    /// <summary>What's on disk about this table, to save with it.</summary>
    public TableOnDisk Facts() => new(IsIncomplete, [.. MissingRoms], LoadedRom);

    /// <summary>What the interrupted install was installing (to reinstall it), if known.</summary>
    public InstallMarker? IncompleteInstall =>
        IsIncomplete ? TableInstaller.ReadMarker(Folder) : null;
}

/// <summary>What <see cref="InstalledTable"/> looks in the table folder for, as last read.</summary>
public sealed record TableOnDisk(bool IsIncomplete, List<string> MissingRoms, string? LoadedRom);

/// <summary>Written into a VPX table folder while an install copies files; removed when it completes.</summary>
public sealed record InstallMarker(
    string GameId,
    string TableFileId,
    string GameName,
    DateTime StartedAt
);

/// <summary>
/// Turns a downloaded archive into a ready-to-play table:
/// VPX tables get their own folder (the layout VPX 10.8.1 expects, with
/// pinmame/roms, music, altsound and serum inside it); Future Pinball tables go to
/// the FP Tables folder with libraries in Libraries.
/// </summary>
public static class TableInstaller
{
    static readonly string[] ArchiveExts = [".zip", ".rar", ".7z", ".tar", ".gz"];
    const string ManifestName = "vrtm.json";

    /// <summary>Present in a VPX table folder only while an install is copying into it.</summary>
    public const string InstallingMarker = "vrtm-installing.json";

    public static InstallMarker? ReadMarker(string folder)
    {
        try
        {
            var p = Path.Combine(folder, InstallingMarker);
            return File.Exists(p)
                ? JsonSerializer.Deserialize<InstallMarker>(File.ReadAllText(p))
                : null;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or NotSupportedException
            )
        {
            return null;
        }
    }

    public static async Task<InstalledTable> InstallAsync(
        string downloaded,
        VpsGame game,
        VpsTableFile tf,
        AppSettings settings,
        Action<string> status,
        CancellationToken ct,
        InstalledTable? replacing = null,
        IReadOnlyList<string>? remixBases = null
    )
    {
        var isFp = !VpsCatalog.IsVpx(tf);
        var tableExt = isFp ? ".fpt" : ".vpx";
        var staging = Path.Combine(Path.GetTempPath(), "vrtm-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(staging);
        string? keptCopy = null; // the original a remix replaces, copied aside until the install is in place
        var overwriting = false; // the install is writing over the original's own file name
        try
        {
            status("Unpacking…");
            await Task.Run(() => Unpack(downloaded, staging), ct);

            var tables = Find(staging, "*" + tableExt);
            if (tables.Count == 0)
            {
                // Some packs nest the real archive inside another one.
                foreach (
                    var nested in Directory
                        .EnumerateFiles(staging, "*", SearchOption.AllDirectories)
                        .Where(IsArchive)
                        .ToList()
                )
                {
                    if (LooksLikeRom(nested, game))
                    {
                        continue;
                    }

                    await Task.Run(
                        () =>
                            Extract(
                                nested,
                                Path.Combine(
                                    staging,
                                    "_nested",
                                    Path.GetFileNameWithoutExtension(nested)
                                )
                            ),
                        ct
                    );
                }
                tables = Find(staging, "*" + tableExt);
            }
            // A VPU Remix brings a .dif patch instead of a table: the table is made from the original it patches.
            string? remixNote = null;
            if (
                tables.Count == 0
                && !isFp
                && Find(staging, "*" + VpuRemix.PatchExt) is { Count: > 0 } difs
            )
            {
                // The likeliest patch first; a pack may bring one per original version (or desktop and VR).
                var mainDif = PickMainTable(difs, tf);
                var tryDifs = difs.OrderBy(d => d != mainDif).ToList();
                var bases = remixBases ?? [];
                var link = VpuRemix.ReadmeLink(staging) is { } l
                    ? $" Its ReadMe links the original: {l}"
                    : "";
                if (bases.Count == 0)
                {
                    throw new InvalidDataException(
                        "This is a VPU Remix: a patch for another table, not a table. Install the table it patches "
                            + "first (the exact version it was made from), then install this again."
                            + link
                    );
                }

                status("Applying the VPU Remix patch…");
                string? used = null,
                    made = null;
                foreach (var dif in tryDifs)
                {
                    var into = Path.ChangeExtension(dif, ".vpx");
                    used = await Task.Run(
                        () => VpuRemix.ApplyToFirstFitting(bases, dif, into, ct),
                        ct
                    );
                    if (used != null)
                    {
                        made = into;
                        break;
                    }
                }

                // A VR DMD fix's untouched backup is the source, but it's the table's name that means something.
                static string Shown(string p)
                {
                    foreach (
                        var suffix in new[] { VrDmdFix.BackupSuffix, PinemhiTable.BackupSuffix }
                    )
                    {
                        if (p.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                        {
                            return Path.GetFileName(p[..^suffix.Length]);
                        }
                    }

                    return Path.GetFileName(p);
                }
                if (used == null || made == null)
                {
                    // Its size says it all when the original was another table altogether (AC/DC's VR room mod for
                    // Ninuzzu's Premium 1.5).
                    var sizes =
                        VpuRemix.OriginalSize(mainDif, ct) is { } need
                        && bases
                            .Where(File.Exists)
                            .Select(b => (b, len: new FileInfo(b).Length))
                            .ToList()
                            is { Count: > 0 } have
                        && have.All(h => !VpuRemix.SizeFits(h.len, need))
                            ? $"It was made from a table of about {VpuRemix.SizeText(need)}; "
                                + string.Join(
                                    ", ",
                                    have.Select(h => $"{Shown(h.b)} is {VpuRemix.SizeText(h.len)}")
                                )
                                + ", so it's for another table or version. "
                            : "";
                    throw new VpuRemix.MismatchException(
                        $"The VPU Remix patch doesn't fit {string.Join(" or ", bases.Select(Shown))}. "
                            + sizes
                            + "It only works on the exact version of the table it was made from, unchanged; another "
                            + "version (or one saved in VPX) gives a broken table, so nothing was installed. The "
                            + "remix's page names the version it needs (\"Original Table Version\")."
                            + link
                    );
                }

                // The table is made: the patches don't go into its folder.
                foreach (var d in difs)
                {
                    File.Delete(d);
                }
                remixNote = $" Made from {Shown(used)} with the remix's patch.";
                tables = [made];
            }
            if (tables.Count == 0)
            {
                throw new InvalidDataException(
                    $"No {tableExt} file in the download. It may be a patch or a media pack, not a table."
                );
            }

            var main = PickMainTable(tables, tf);
            var vpsRoms = VpsRomNames(game);
            // The script names the one ROM this table loads; fall back to VPS's list if it can't be read.
            // Originals that don't use PinMAME need no ROM even if they set cGameName.
            // VPS's "no ROM" tag on the table file settles it either way.
            var rom = isFp ? new VpxRomInfo(null, false) : RomDetector.Inspect(main);
            var noRom = rom.NoRomNeeded || VpsCatalog.HasFeature(tf, RomRequirements.NoRomFeature);
            List<string> romNames =
                noRom ? []
                : rom.RomName != null ? [rom.RomName]
                : vpsRoms;

            // A remix put in place of a table keeps that table beside it (Name.vpx.original), so it can go back;
            // the remix's updates are patched from it too. A remix replacing a remix keeps the original kept before.
            var remixInstall = !isFp && (remixNote != null || VpuRemix.IsRemix(tf));
            var carried =
                remixInstall && replacing != null && VpuRemix.KeptOriginal(replacing) != null
                    ? replacing.Manifest.RemixOriginal
                    : null;
            // Not for an update of a remix installed as a table of its own (it's no original), nor for a table
            // outside a folder of its own (the remix goes into a new folder; the original can't be kept with it).
            var keepable =
                remixInstall
                && carried == null
                && replacing != null
                && !VpuRemix.IsRemix(replacing.Manifest)
                && !(replacing.Manifest.TableFileId is { Length: > 0 } rid && rid == tf.Id)
                && File.Exists(replacing.TablePath);
            if (keepable && !CanKeepOriginal(replacing!, settings))
            {
                throw new InvalidOperationException(
                    $"{replacing!.Manifest.GameName} isn't in a folder by itself, so a remix can't replace it and "
                        + "keep the original. Install the remix as a new table instead; nothing was changed."
                );
            }
            // A remix over the original's file name overwrites it: put it back if the install fails partway.
            var overwrites =
                keepable
                && SamePath(
                    Path.Combine(replacing!.Folder, Path.GetFileName(main)),
                    replacing.TablePath
                );
            if (keepable)
            {
                status("Keeping the original table…");
                keptCopy = VpuRemix.KeptPath(replacing!.TablePath);
                var from = replacing.TablePath;
                var into = keptCopy;
                await Task.Run(
                    () =>
                    {
                        File.Copy(from, into, overwrite: true);
                        PinemhiTable.Keep(from, into, move: false);
                        if (VrDmdFix.HasBackup(from))
                        {
                            File.Copy(
                                VrDmdFix.BackupPath(from),
                                VrDmdFix.BackupPath(into),
                                overwrite: true
                            );
                        }
                    },
                    ct
                );
                carried = new RemixOriginal
                {
                    File = Path.GetFileName(keptCopy),
                    Manifest = ReadManifest(ManifestPathFor(from, false)) ?? replacing.Manifest,
                };
            }

            status("Installing files…");
            overwriting = overwrites; // from here a failure must put the original back, not delete its copy
            var installed = await Task.Run(
                () =>
                    isFp
                        ? InstallFp(staging, main, settings)
                        : InstallVpx(
                            staging,
                            main,
                            game,
                            vpsRoms.Union(romNames, StringComparer.OrdinalIgnoreCase).ToList(),
                            settings,
                            tf.Id,
                            replacing
                        ),
                ct
            ); // copying can take a while; keep it off the UI thread

            // The name as saved now, not as it was when the update started (a rename may have come in between).
            var name = NameAfterInstall(
                replacing == null
                    ? null
                    : ReadManifest(ManifestPathFor(replacing.TablePath, isFp))
                        ?? replacing.Manifest,
                game.Name
            );
            var manifest = new TableManifest
            {
                Engine = isFp ? TableManifest.FuturePinball : TableManifest.Vpx,
                GameId = game.Id,
                TrackUpdates = replacing?.Manifest.TrackUpdates ?? true,
                VrBackglass = replacing?.Manifest.VrBackglass,
                Pinemhi = replacing?.Manifest.Pinemhi,
                // An update keeps the name you gave the table.
                GameName = name.Name,
                OriginalName = name.Original,
                Manufacturer = game.Manufacturer,
                Year = game.Year,
                TableFileId = tf.Id,
                Version = tf.Version,
                Authors = tf.Authors ?? [],
                Features = VpuRemix.FeaturesOf(tf),
                SourceUrl = tf.Urls?.FirstOrDefault()?.Url,
                ImgUrl =
                    !string.IsNullOrWhiteSpace(tf.ImgUrl) ? tf.ImgUrl
                    : !string.IsNullOrWhiteSpace(game.ImgUrl) ? game.ImgUrl
                    : null,
                VpxFile = Path.GetFileName(installed.tablePath),
                RomNames = isFp ? [] : romNames,
                InstalledAt = DateTime.Now,
                SourceUpdatedAt = tf.UpdatedAt,
                PupName = rom.UsesPup ? rom.PupName ?? rom.GameName : null,
                // An update keeps the folder, so add-ons installed earlier stay tracked.
                PupPack = replacing?.Manifest.PupPack,
                AltColor = replacing?.Manifest.AltColor,
                AltSound = replacing?.Manifest.AltSound,
                Backglass = isFp ? null : KeptBackglass(replacing, installed.tablePath),
                RemixOriginal = carried,
                // An update (or a reinstall) into a folder of yours keeps it yours: Remove must still leave the folder.
                UserFolder =
                    !isFp
                    && (
                        replacing?.Manifest.UserFolder == true
                        || ReadManifest(Path.Combine(installed.folder, ManifestName))?.UserFolder
                            == true
                    ),
            };

            var table = new InstalledTable(manifest, installed.tablePath, installed.folder);
            // Ask PinMAME what the ROM really is (aliases, parent sets) before the manifest is saved.
            if (!isFp && !noRom)
            {
                await Task.Run(() => RomRequirements.Update(table, settings), ct);
            }
            else if (!isFp)
            {
                // Tables without a ROM (EMs, originals) are the ones that use PlayMusic most (Update does it too).
                await Task.Run(
                    () => TableMusic.FixLayout(installed.folder, installed.tablePath),
                    ct
                );
            }

            await File.WriteAllTextAsync(
                ManifestPathFor(installed.tablePath, isFp),
                JsonSerializer.Serialize(manifest, JsonDefaults.Indented),
                ct
            );
            // The kept original is recorded now: whatever happens next, it stays.
            var keptNow = keptCopy != null;
            keptCopy = null;
            // Everything's in place: the folder is no longer half-installed.
            if (!isFp)
            {
                File.Delete(Path.Combine(installed.folder, InstallingMarker));
            }

            // Updating: the new version usually has a new file name ("… v1.2.vpx"). Remove the old table file so
            // only one version shows up; ROMs, NVRAM and settings in the folder stay. Only now, once the new
            // version is complete: a step above failing must not leave neither version.
            if (
                replacing != null
                && !SamePath(replacing.TablePath, installed.tablePath)
                && Path.GetExtension(replacing.TablePath)
                    .Equals(tableExt, StringComparison.OrdinalIgnoreCase)
                && File.Exists(replacing.TablePath)
            )
            {
                File.Delete(replacing.TablePath);
                File.Delete(VrDmdFix.BackupPath(replacing.TablePath));
                PinemhiTable.Forget(replacing.TablePath);
                if (isFp && File.Exists(ManifestPathFor(replacing.TablePath, true)))
                {
                    File.Delete(ManifestPathFor(replacing.TablePath, true));
                }
            }
            if (replacing != null && !SamePath(replacing.TablePath, installed.tablePath))
            {
                KeepStatsAndCollections(
                    replacing.TablePath,
                    installed.tablePath,
                    settings.SourcePath
                );
                if (!isFp)
                {
                    KeepTableSettings(replacing.TablePath, installed.tablePath, settings);
                    table.InstallNote = MoveBackglass(replacing, table);
                }
            }
            // A table that isn't a remix replacing a remix in an original's place: the kept original goes.
            if (
                !remixInstall
                && replacing?.Manifest.RemixOriginal is { File.Length: > 0 } gone
                && Path.Combine(replacing.Folder, gone.File) is var goneFile
                && !SamePath(goneFile, installed.tablePath)
            )
            {
                DeleteKept(goneFile);
            }
            if (keptNow && carried != null)
            {
                table.InstallNote +=
                    $" The original {carried.Manifest.GameName} is kept beside it: MORE → VPU Remixes → Put the "
                    + "original back switches back.";
            }
            if (remixNote != null)
            {
                table.InstallNote += remixNote;
            }
            // A remix put over its base under the same file name: the VR DMD fix's backup is the base, not this.
            if (
                remixInstall
                && replacing != null
                && SamePath(replacing.TablePath, installed.tablePath)
            )
            {
                File.Delete(VrDmdFix.BackupPath(installed.tablePath));
                PinemhiTable.Forget(installed.tablePath);
            }
            return table;
        }
        catch when (keptCopy != null)
        {
            if (overwriting)
            {
                // The remix may already be over the original's file: the kept copy is the original now.
                RestoreKept(keptCopy, replacing!.TablePath);
            }
            else
            {
                DeleteKept(keptCopy); // nothing was replaced: the original is still in place
            }
            throw;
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

    /// <summary>
    /// Puts back the table a VPU Remix replaced (kept beside it as Name.vpx.original), with its manifest; the
    /// remix's file goes. Your name for the table, add-ons, ROMs, high scores, stats and settings stay, as for an
    /// update. Throws when there's nothing kept to put back.
    /// </summary>
    public static InstalledTable RevertRemix(InstalledTable remix, AppSettings settings)
    {
        if (remix.Manifest.RemixOriginal is not { } kept)
        {
            throw new InvalidOperationException(
                "This table isn't a VPU Remix in another table's place."
            );
        }

        var keptPath =
            VpuRemix.KeptOriginal(remix)
            ?? throw new FileNotFoundException(
                "The original table kept beside the remix is gone, so it can't be put back. Install it again "
                    + "from Get Tables."
            );
        var name = !string.IsNullOrEmpty(kept.Manifest.VpxFile)
            ? kept.Manifest.VpxFile
            : Path.GetFileName(keptPath)[..^VpuRemix.KeptSuffix.Length];
        var origPath = Path.Combine(remix.Folder, name);

        var current = ReadManifest(ManifestPathFor(remix.TablePath, false)) ?? remix.Manifest;
        var m = kept.Manifest;
        (m.GameName, m.OriginalName) = NameAfterInstall(current, m.OriginalName ?? m.GameName);
        // What belongs to the folder (add-ons, backglass) is as it is now, not as it was before the remix.
        m.PupPack = current.PupPack;
        m.AltColor = current.AltColor;
        m.AltSound = current.AltSound;
        m.Pinemhi = current.Pinemhi;
        m.Backglass = KeptBackglass(remix, origPath);
        m.VpxFile = name;
        m.RemixOriginal = null;

        // The remix's file (and a DMD fix's backup of it) goes; the original takes its place.
        // The original first: if it can't move (the table is open in VPX), nothing has changed.
        var same = SamePath(origPath, remix.TablePath);
        File.Move(keptPath, origPath, overwrite: true);
        if (!same)
        {
            PinemhiTable.Forget(remix.TablePath);
        }
        PinemhiTable.Keep(keptPath, origPath, move: true);
        if (File.Exists(VrDmdFix.BackupPath(keptPath)))
        {
            File.Move(
                VrDmdFix.BackupPath(keptPath),
                VrDmdFix.BackupPath(origPath),
                overwrite: true
            );
        }
        else if (same)
        {
            File.Delete(VrDmdFix.BackupPath(origPath)); // the remix's own, not the original's
        }
        if (!same)
        {
            File.Delete(VrDmdFix.BackupPath(remix.TablePath));
        }
        File.WriteAllText(
            ManifestPathFor(origPath, false),
            JsonSerializer.Serialize(m, JsonDefaults.Indented)
        );

        var table = new InstalledTable(m, origPath, remix.Folder);
        if (!same)
        {
            File.Delete(remix.TablePath);
            KeepStatsAndCollections(remix.TablePath, origPath, settings.SourcePath);
            KeepTableSettings(remix.TablePath, origPath, settings);
            table.InstallNote = MoveBackglass(remix, table);
        }
        return table;
    }

    /// <summary>
    /// Whether a remix can replace this table and keep it: only in a table folder of its own, where the remix goes
    /// too (a loose table in the tables folder gets a new folder for the remix).
    /// </summary>
    public static bool CanKeepOriginal(InstalledTable t, AppSettings settings) =>
        t is { IsVpx: true, SharedFolder: false }
        && Directory.Exists(t.Folder)
        && !settings.IsTablesRoot(t.Folder);

    /// <summary>A remix install that failed after it began writing over the original: the original goes back.</summary>
    static void RestoreKept(string kept, string tablePath)
    {
        try
        {
            File.Move(kept, tablePath, overwrite: true);
            PinemhiTable.Keep(kept, tablePath, move: true);
            if (File.Exists(VrDmdFix.BackupPath(kept)))
            {
                File.Move(
                    VrDmdFix.BackupPath(kept),
                    VrDmdFix.BackupPath(tablePath),
                    overwrite: true
                );
            }
            File.Delete(Path.Combine(Path.GetDirectoryName(tablePath)!, InstallingMarker));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The copy stays as Name.vpx.original: the original isn't lost.
        }
    }

    static void DeleteKept(string kept)
    {
        try
        {
            File.Delete(kept);
            File.Delete(VrDmdFix.BackupPath(kept));
            PinemhiTable.Forget(kept);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The backglass record an update keeps: the one this app installed, if it's still there. Under the new table
    /// name when the update brings one; <see cref="MoveBackglass"/> renames the file once the update is in place.
    /// (A reinstall under the same name doesn't overwrite it: see <see cref="InstallVpx"/>.)
    /// </summary>
    static InstalledAddon? KeptBackglass(InstalledTable? replacing, string newPath)
    {
        if (replacing == null || Backglasses.StateOf(replacing).Tracked is not { } rec)
        {
            return null;
        }

        return SamePath(replacing.TablePath, newPath)
            ? rec
            : new InstalledAddon
            {
                FileId = rec.FileId,
                Version = rec.Version,
                Authors = rec.Authors,
                Location = rec.Location,
                Folder = Path.GetFileName(Path.ChangeExtension(newPath, Backglasses.Ext)),
                SourceUrl = rec.SourceUrl,
                InstalledAt = rec.InstalledAt,
                SourceUpdatedAt = rec.SourceUpdatedAt,
            };
    }

    /// <summary>
    /// After an update to a new table file name (the old one is gone by now): the backglass is named like the table,
    /// so the one you had is renamed to match. One you installed here replaces any the update brought; one that
    /// came with the old table gives way to the update's own and is deleted with the old table. Never fails the
    /// install: returns what to tell you when the backglass couldn't follow.
    /// </summary>
    static string? MoveBackglass(InstalledTable replacing, InstalledTable table)
    {
        var oldB2s = Backglasses.PathFor(replacing);
        var newB2s = Backglasses.PathFor(table);
        if (!File.Exists(oldB2s) || SamePath(oldB2s, newB2s))
        {
            return null;
        }

        var yours = table.Manifest.Backglass != null;
        if (!yours && File.Exists(newB2s))
        {
            Addons.TryDeleteFile(oldB2s);
            return null;
        }

        try
        {
            Addons.MoveFileOver(oldB2s, newB2s);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (yours)
            {
                table.Manifest.Backglass = null;
                try
                {
                    SaveManifest(table);
                }
                catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException) { }
            }

            return $" Its backglass couldn't be renamed to {Path.GetFileName(newB2s)} (it may be open in VPX), so VPX "
                + $"won't find it: rename {Path.GetFileName(oldB2s)} yourself, or add it again from BACKGLASS on its card.";
        }
    }

    /// <summary>
    /// Favourites, plays and collections are kept by table path, and an update usually brings a new file name
    /// ("… v1.2.vpx"): move them to the new path so the update doesn't lose them. Files are only written when the
    /// old path is in them. Never fails the install.
    /// </summary>
    public static void KeepStatsAndCollections(string oldPath, string newPath, string? settingsPath)
    {
        try
        {
            var stats = PlayStats.PathBeside(settingsPath);
            if (PlayStats.Load(stats).Tables.ContainsKey(PlayStats.Key(oldPath)))
            {
                PlayStats.Mutate(st => st.MoveTable(oldPath, newPath), stats);
            }

            var collections = TableCollections.PathBeside(settingsPath);
            if (TableCollections.Load(collections).Collections.Any(c => c.Contains(oldPath)))
            {
                TableCollections.Mutate(c => c.MoveTable(oldPath, newPath), collections);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The table is updated either way; at worst its star and plays start again.
        }
    }

    /// <summary>
    /// What else is tied to a VPX table's file name, kept when an update brings a new one:
    /// <list type="bullet">
    /// <item>VPX's own settings for the table (<c>&lt;table&gt;.ini</c>: its VR height and render scale, and anything
    /// else set for it). Renamed to go with the new file; when the download brought an .ini of its own, that one
    /// stays and only gets the settings it doesn't have.</item>
    /// <item>"Don't ask again" for the PuP DMD fix (<see cref="AppSettings.DmdFixDeclined"/>).</item>
    /// </list>
    /// Never fails the install.
    /// </summary>
    /// <summary>
    /// A table's own settings that are yours, not the author's: its render scale (VR Table Manager's per-table scale)
    /// and where you placed it in VR (VR Table Manager's per-table height, and VPX's own saved table position).
    /// </summary>
    static readonly HashSet<(string Section, string Key)> YourTableSettings = new(
        [
            ("Player", "AAFactor"),
            ("PlayerVR", "TableX"),
            ("PlayerVR", "TableY"),
            ("PlayerVR", "TableZ"),
            ("PlayerVR", "Orientation"),
        ],
        IniFile.SectionKeyComparer.Instance
    );

    public static void KeepTableSettings(string oldPath, string newPath, AppSettings settings)
    {
        try
        {
            var oldIni = VpxGraphics.TableIniPath(oldPath);
            var newIni = VpxGraphics.TableIniPath(newPath);
            if (File.Exists(oldIni) && !SamePath(oldIni, newIni))
            {
                if (!File.Exists(newIni))
                {
                    File.Move(oldIni, newIni);
                }
                else
                {
                    MergeTableIni(oldIni, newIni);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The table is updated either way; at worst its VR height and render scale need setting again.
        }

        var declined = settings.DmdFixDeclined.FindIndex(p => SamePath(p, oldPath));
        if (declined >= 0)
        {
            settings.DmdFixDeclined[declined] = newPath;
            try
            {
                settings.Save();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Kept for this session; the question may come back after a restart.
            }
        }
    }

    /// <summary>
    /// The download's own table .ini (<paramref name="newIni"/>) stays, except your render scale and where you put the
    /// table in VR, which you set for this PC, and the settings it leaves empty; settings before any [section] heading
    /// aren't VPX's and are left out. <paramref name="oldIni"/> (yours) is deleted after.
    /// </summary>
    static void MergeTableIni(string oldIni, string newIni)
    {
        var theirs = IniFile.Read(newIni);
        foreach (
            var section in IniFile
                .Read(oldIni)
                .Where(kv =>
                    kv.Key.Section != ""
                    && kv.Value != ""
                    && (
                        YourTableSettings.Contains(kv.Key)
                        || string.IsNullOrEmpty(theirs.GetValueOrDefault(kv.Key))
                    )
                )
                .GroupBy(kv => kv.Key.Section, StringComparer.OrdinalIgnoreCase)
        )
        {
            IniFile.SetMany(newIni, section.Key, section.Select(kv => (kv.Key.Key, kv.Value)));
        }
        File.Delete(oldIni);
    }

    // ---- VPX ---------------------------------------------------------------

    static (string tablePath, string folder) InstallVpx(
        string staging,
        string main,
        VpsGame game,
        List<string> romNames,
        AppSettings settings,
        string tableFileId,
        InstalledTable? replacing
    )
    {
        var folder = TableFolderFor(game, tableFileId, settings, replacing);
        Directory.CreateDirectory(folder);
        // Flag the folder until the install completes (see InstalledTable.IsIncomplete).
        File.WriteAllText(
            Path.Combine(folder, InstallingMarker),
            JsonSerializer.Serialize(
                new InstallMarker(game.Id, tableFileId, game.Name, DateTime.Now),
                JsonDefaults.Indented
            )
        );

        // An update or reinstall goes into the folder the table is in. Your high scores and the machine's settings
        // (pinmame\nvram) stay as they are, whatever nvram the download brings; your table .ini is merged below.
        var nvramDir = Path.Combine(folder, "pinmame", "nvram");
        var keep = Directory.Exists(nvramDir)
            ? Directory
                .EnumerateFiles(nvramDir, "*", SearchOption.AllDirectories)
                .Select(Path.GetFullPath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;
        // A backglass you installed here stays over the one a reinstall under the same name brings.
        if (
            replacing != null
            && Backglasses.StateOf(replacing).Tracked != null
            && SamePath(replacing.TablePath, Path.Combine(folder, Path.GetFileName(main)))
        )
        {
            keep ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            keep.Add(Path.GetFullPath(Backglasses.PathFor(replacing)));
        }
        var tableIni = VpxGraphics.TableIniPath(Path.Combine(folder, Path.GetFileName(main)));
        string? yourIni = null;
        if (File.Exists(tableIni))
        {
            yourIni = Path.Combine(
                Path.GetTempPath(),
                "vrtm-ini-" + Guid.NewGuid().ToString("N")[..8] + ".ini"
            );
            File.Copy(tableIni, yourIni);
        }
        // False when your .ini couldn't be put back: then its copy in Temp stays, the only one left.
        var putBack = true;
        try
        {
            try
            {
                CopyInto(staging, main, folder, romNames, keep);
            }
            catch
            {
                putBack = PutBack(yourIni, tableIni); // the copy stopped partway: your .ini as it was
                throw;
            }
            // The download brought its own .ini under the same name: it gets your VR placement and render scale back.
            try
            {
                if (yourIni != null && !SameBytes(yourIni, tableIni))
                {
                    MergeTableIni(yourIni, tableIni);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                putBack = PutBack(yourIni, tableIni); // couldn't merge: your own .ini rather than failing the update
            }
        }
        finally
        {
            if (yourIni != null && !putBack)
            {
                // Somewhere you'll find it: beside the table, not in Temp.
                try
                {
                    File.Copy(yourIni, tableIni + ".yours", overwrite: true);
                    putBack = true;
                }
                catch { } // the copy beside the table failed too: the one in Temp stays
            }
            if (yourIni != null && putBack)
            {
                try
                {
                    File.Delete(yourIni);
                }
                catch { } // best-effort cleanup of a temp leftover
            }
        }

        AltPacks.FixLayout(folder);
        // A PuP pack that came in the table's archive gets its VR layout too, when it has one.
        var pupDir = Path.Combine(folder, PupPacks.FolderName);
        if (Directory.Exists(pupDir))
        {
            foreach (var pack in PupPacks.PackRoots(pupDir))
            {
                PupPackOptions.SetUpForVr(pack);
            }
        }

        return (Path.Combine(folder, Path.GetFileName(main)), folder);
    }

    /// <summary>Copies your saved table .ini back over the table's. False when it couldn't; never throws.</summary>
    static bool PutBack(string? yourIni, string tableIni)
    {
        if (yourIni == null || !File.Exists(yourIni))
        {
            return true;
        }

        try
        {
            File.Copy(yourIni, tableIni, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static bool SameBytes(string a, string b) =>
        File.Exists(a)
        && File.Exists(b)
        && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    /// <summary>Copies the pack's files into the table folder; files in <paramref name="keep"/> aren't overwritten.</summary>
    static void CopyInto(
        string staging,
        string main,
        string folder,
        List<string> romNames,
        HashSet<string>? keep
    )
    {
        // Everything next to the .vpx (b2s, ini, vbs, music/, pinmame/ …) comes along as-is.
        var contentRoot = Path.GetDirectoryName(main)!;
        CopyTree(contentRoot, folder, keep);

        // Cabinet-style packs spread files around (Tables/, VPinMAME/roms/, Music/); pull those in too.
        foreach (
            var dir in Directory.EnumerateDirectories(staging, "*", SearchOption.AllDirectories)
        )
        {
            if (
                dir.StartsWith(
                    contentRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                RelocateRomFolder(dir, contentRoot, folder, keep);
                continue;
            }
            var name = Path.GetFileName(dir).ToLowerInvariant();
            var target = name switch
            {
                "music" => Path.Combine(folder, "music"),
                // Where VPX 10.8.1's plugins look; colorizations are sorted into serum\ / vni\ below.
                "altsound" => Path.Combine(folder, AltPacks.SoundFolder),
                "altcolor" => Path.Combine(folder, "altcolor"),
                "serum" => Path.Combine(folder, AltPacks.SerumFolder),
                "vni" => Path.Combine(folder, AltPacks.VniFolder),
                "roms" => Path.Combine(folder, "pinmame", "roms"),
                "nvram" => Path.Combine(folder, "pinmame", "nvram"),
                "pupvideos" => Path.Combine(folder, PupPacks.FolderName),
                _ => null,
            };
            if (target != null)
            {
                CopyTree(dir, target, keep);
            }
        }

        // Loose ROM zips and backglasses anywhere in the pack.
        foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
        {
            if (
                file.StartsWith(
                    contentRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                continue;
            }

            var fn = Path.GetFileNameWithoutExtension(file);
            if (
                file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                && romNames.Contains(fn, StringComparer.OrdinalIgnoreCase)
            )
            {
                CopyFile(file, Path.Combine(folder, "pinmame", "roms", Path.GetFileName(file)));
            }
            else if (file.EndsWith(".directb2s", StringComparison.OrdinalIgnoreCase))
            {
                CopyFile(file, Path.Combine(folder, Path.GetFileName(file)), keep);
            }
        }

        // ROM zips that sat right next to the .vpx belong in pinmame/roms too.
        foreach (var zip in Directory.EnumerateFiles(folder, "*.zip"))
        {
            if (
                romNames.Contains(
                    Path.GetFileNameWithoutExtension(zip),
                    StringComparer.OrdinalIgnoreCase
                )
            )
            {
                MoveFile(zip, Path.Combine(folder, "pinmame", "roms", Path.GetFileName(zip)));
            }
        }
    }

    /// <summary>
    /// Where a VPX table installs: an update stays in the folder it's in (the catalog may have renamed the game
    /// since); the same table file again (a reinstall, or finishing a cut-off install) goes back into its folder;
    /// another table file of an installed game (its VR build beside the desktop one) gets a folder of its own,
    /// "Name (2)", so neither table's files or vrtm.json are overwritten.
    /// </summary>
    static string TableFolderFor(
        VpsGame game,
        string tableFileId,
        AppSettings settings,
        InstalledTable? replacing
    )
    {
        if (
            replacing is { IsVpx: true, SharedFolder: false }
            && Directory.Exists(replacing.Folder)
            && !settings.IsTablesRoot(replacing.Folder)
        )
        {
            return replacing.Folder; // stays in whichever table folder it's in
        }

        var baseName = SafeName(game.DisplayTitle);
        for (var n = 1; ; n++)
        {
            var name = n == 1 ? baseName : $"{baseName} ({n})";
            var folder = Path.Combine(settings.TablesDir, name);
            // A name another table folder already has is passed over too: backups know tables by folder name.
            if (
                settings
                    .AllTablesDirs.Where(d => d != settings.TablesDir)
                    .Any(d => Directory.Exists(Path.Combine(d, name)))
            )
            {
                continue;
            }
            if (!Directory.Exists(folder))
            {
                return folder;
            }

            var existing = ReadManifest(Path.Combine(folder, ManifestName));
            var owner = existing?.TableFileId ?? ReadMarker(folder)?.TableFileId;
            // A folder this app didn't make is only used when it's empty: Remove deletes the table's whole folder.
            var ours =
                (existing != null && !existing.UserFolder)
                || File.Exists(Path.Combine(folder, InstallingMarker));
            if (
                owner is { Length: > 0 } ? owner == tableFileId
                : ours ? !Directory.EnumerateFiles(folder, "*.vpx").Any()
                : !Directory.EnumerateFileSystemEntries(folder).Any()
            )
            {
                return folder;
            }
        }
    }

    /// <summary>
    /// A roms\ or nvram\ folder that came beside the .vpx (or in VPinMAME\ beside it) was copied with the table under
    /// the same path; PinMAME only looks in pinmame\roms and pinmame\nvram, so it's moved there.
    /// </summary>
    static void RelocateRomFolder(
        string dir,
        string contentRoot,
        string folder,
        HashSet<string>? keep
    )
    {
        var rel = Path.GetRelativePath(contentRoot, dir);
        var parts = rel.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var name = parts[^1].ToLowerInvariant();
        if (name is not ("roms" or "nvram"))
        {
            return;
        }

        if (
            parts.Length > 2
            || (parts.Length == 2 && parts[0].ToLowerInvariant() is not ("vpinmame" or "pinmame"))
        )
        {
            return;
        }

        var copied = Path.Combine(folder, rel);
        var target = Path.Combine(folder, "pinmame", name);
        if (SamePath(copied, target) || !Directory.Exists(copied))
        {
            return;
        }

        CopyTree(dir, target, keep);
        try
        {
            Directory.Delete(copied, recursive: true);
            if (parts.Length == 2)
            {
                Addons.DeleteIfEmpty(Path.GetDirectoryName(copied)!);
            }
        }
        catch (IOException)
        { /* the copy in pinmame\ is what counts */
        }
    }

    public static string AddRom(InstalledTable table, string romZip)
    {
        var dest = Path.Combine(table.Folder, "pinmame", "roms", Path.GetFileName(romZip));
        CopyFile(romZip, dest);
        return dest;
    }

    // ---- Future Pinball ----------------------------------------------------

    static (string tablePath, string folder) InstallFp(
        string staging,
        string main,
        AppSettings settings
    )
    {
        if (string.IsNullOrWhiteSpace(settings.FpDir) || !Directory.Exists(settings.FpDir))
        {
            throw new InvalidOperationException(
                "Set your Future Pinball folder on the Setup tab first."
            );
        }

        var tablesDir = Path.Combine(settings.FpDir, "Tables");
        var libsDir = Path.Combine(settings.FpDir, "Libraries");
        var contentRoot = Path.GetDirectoryName(main)!;

        foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".fpl")
            {
                CopyFile(file, Path.Combine(libsDir, Path.GetFileName(file)));
            }
            else if (
                Path.GetDirectoryName(file)!.Equals(contentRoot, StringComparison.OrdinalIgnoreCase)
            )
            {
                CopyFile(file, Path.Combine(tablesDir, Path.GetFileName(file))); // .fpt plus its .vbs/.ini/.directb2s
            }
        }

        foreach (
            var dir in Directory.EnumerateDirectories(staging, "*", SearchOption.AllDirectories)
        )
        {
            var name = Path.GetFileName(dir).ToLowerInvariant();
            if (name == "music")
            {
                CopyTree(dir, Path.Combine(settings.FpDir, "Music"));
            }
            else if (
                name == "cfg"
                && Path.GetFileName(Path.GetDirectoryName(dir))!
                    .Equals("BAM", StringComparison.OrdinalIgnoreCase)
            )
            {
                CopyTree(dir, Path.Combine(settings.FpDir, "BAM", "cfg"));
            }
        }

        return (Path.Combine(tablesDir, Path.GetFileName(main)), tablesDir);
    }

    // ---- Listing / removal -------------------------------------------------

    public static List<InstalledTable> Scan(AppSettings settings)
    {
        var result = new List<InstalledTable>();

        // Every table folder; one on a drive that isn't plugged in is passed over.
        foreach (var tablesDir in settings.AllTablesDirs.Where(Directory.Exists))
        {
            foreach (var folder in Directory.EnumerateDirectories(tablesDir))
            {
                if (ReadTableFolder(folder) is { } table)
                {
                    result.Add(table);
                }
            }
            // Loose .vpx files from a manual install (not in their own folder).
            foreach (var vpx in Directory.EnumerateFiles(tablesDir, "*.vpx"))
            {
                result.Add(LooseTable(vpx, tablesDir));
            }
        }

        var fpTables = Path.Combine(settings.FpDir, "Tables");
        if (!string.IsNullOrWhiteSpace(settings.FpDir) && Directory.Exists(fpTables))
        {
            foreach (var fpt in Directory.EnumerateFiles(fpTables, "*.fpt"))
            {
                result.Add(FpTable(fpt, fpTables));
            }
        }

        foreach (var engine in Engines.All)
        {
            try
            {
                result.AddRange(engine.ListExtraTables(settings));
            }
            catch
            { /* one engine failing to list shouldn't hide the rest */
            }
        }

        return result.OrderBy(t => t.Manifest.GameName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// One table read again where <see cref="Scan"/> found it: its folder, or for a table that shares a folder (a
    /// loose .vpx, a Future Pinball table) its file. Null when it's not there any more. Only for tables whose files
    /// this app manages: a store's games are listed by their engine.
    /// </summary>
    public static InstalledTable? Rescan(InstalledTable t)
    {
        if (t.IsVpx && !t.SharedFolder)
        {
            return Directory.Exists(t.Folder) ? ReadTableFolder(t.Folder) : null;
        }

        if (!File.Exists(t.TablePath))
        {
            return null;
        }

        return t.IsVpx ? LooseTable(t.TablePath, t.Folder) : FpTable(t.TablePath, t.Folder);
    }

    /// <summary>
    /// The same table as far as <see cref="Rescan"/> goes: the same folder for a VPX table with a folder to itself
    /// (its file may have a new name after an update), otherwise the same file.
    /// </summary>
    public static bool SameTable(InstalledTable a, InstalledTable b) =>
        a is { IsVpx: true, SharedFolder: false } && b is { IsVpx: true, SharedFolder: false }
            ? string.Equals(a.Folder, b.Folder, StringComparison.OrdinalIgnoreCase)
            : string.Equals(a.TablePath, b.TablePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>Each table once (see <see cref="SameTable"/>): an update's table before and after is often one table.</summary>
    public static List<InstalledTable> DistinctTables(IEnumerable<InstalledTable> tables)
    {
        var result = new List<InstalledTable>();
        foreach (var t in tables)
        {
            if (!result.Any(r => SameTable(r, t)))
            {
                result.Add(t);
            }
        }
        return result;
    }

    /// <summary>The table in a VPX table folder, or null when there's none.</summary>
    static InstalledTable? ReadTableFolder(string folder)
    {
        if (TableImport.IsPartial(folder))
        {
            return null;
        }

        var m = ReadManifest(Path.Combine(folder, ManifestName));
        var vpx =
            m != null && File.Exists(Path.Combine(folder, m.VpxFile))
                ? Path.Combine(folder, m.VpxFile)
                : Directory.EnumerateFiles(folder, "*.vpx").FirstOrDefault();
        if (vpx == null && ReadMarker(folder) is { } cut)
        {
            // Install cut off before the table file was copied: still list it, so it can be reinstalled.
            return new InstalledTable(
                new TableManifest
                {
                    GameId = cut.GameId,
                    TableFileId = cut.TableFileId,
                    GameName = cut.GameName,
                },
                folder,
                folder
            );
        }
        if (vpx == null)
        {
            return null;
        }

        m ??= new TableManifest
        {
            GameName = Path.GetFileName(folder),
            VpxFile = Path.GetFileName(vpx),
        };
        return new InstalledTable(m, vpx, folder);
    }

    /// <summary>A .vpx straight in a tables folder, not in a table folder.</summary>
    static InstalledTable LooseTable(string vpx, string tablesDir) =>
        new(
            new TableManifest
            {
                GameName = Path.GetFileNameWithoutExtension(vpx),
                VpxFile = Path.GetFileName(vpx),
            },
            vpx,
            tablesDir
        )
        {
            SharedFolder = true,
        };

    /// <summary>A Future Pinball table in FP's Tables folder, with the manifest beside it if there is one.</summary>
    static InstalledTable FpTable(string fpt, string fpTables) =>
        new(
            ReadManifest(ManifestPathFor(fpt, true))
                ?? new TableManifest
                {
                    Engine = TableManifest.FuturePinball,
                    GameName = Path.GetFileNameWithoutExtension(fpt),
                    VpxFile = Path.GetFileName(fpt),
                },
            fpt,
            fpTables
        )
        {
            SharedFolder = true,
        };

    /// <summary>
    /// Whether <see cref="Remove"/> takes a VPX table's whole folder: only one this app made for that table. A loose
    /// table's folder is the tables folder itself, whatever vrtm.json may be lying in it.
    /// </summary>
    public static bool RemovesFolder(InstalledTable table) =>
        table is { IsVpx: true, SharedFolder: false }
        && File.Exists(Path.Combine(table.Folder, ManifestName))
        && !table.Manifest.UserFolder;

    public static void Remove(InstalledTable table)
    {
        if (!Engines.For(table.Manifest.Engine).ManagesFiles)
        {
            throw new InvalidOperationException(
                "This game belongs to a store; uninstall it there."
            );
        }

        if (table.IsIncomplete && SamePath(table.TablePath, table.Folder))
        {
            // Cut off before the table file arrived; the marker shows this app created the folder.
            LobbyFiles.RemoveTableCaches(table);
            Directory.Delete(table.Folder, recursive: true);
            return;
        }
        if (
            table.IsVpx
            && Path.GetFullPath(table.Folder)
                != Path.GetFullPath(Path.GetDirectoryName(table.TablePath)!)
        )
        {
            throw new InvalidOperationException("Unexpected table layout; not removing.");
        }

        LobbyFiles.RemoveTableCaches(table);

        if (RemovesFolder(table))
        {
            Directory.Delete(table.Folder, recursive: true); // folder was created by this app
        }
        else
        {
            File.Delete(table.TablePath);
            File.Delete(VrDmdFix.BackupPath(table.TablePath)); // no-op when there's none
            PinemhiTable.Forget(table.TablePath);
            var manifest = ManifestPathFor(table.TablePath, !table.IsVpx);
            if (File.Exists(manifest))
            {
                File.Delete(manifest);
            }
        }
    }

    // ---- Helpers -----------------------------------------------------------

    static string ManifestPathFor(string tablePath, bool isFp) =>
        isFp
            ? Path.ChangeExtension(tablePath, ".vrtm.json")
            : Path.Combine(Path.GetDirectoryName(tablePath)!, ManifestName);

    /// <summary>Rewrites a table's vrtm.json (e.g. after narrowing its ROM name).</summary>
    public static void SaveManifest(InstalledTable table)
    {
        var path = ManifestPathFor(table.TablePath, !table.IsVpx);
        // The first vrtm.json in a VPX folder this app didn't make (installs and imports write their own, not
        // through here): marked as yours, so Remove leaves the folder.
        if (table.IsVpx && !table.SharedFolder && !File.Exists(path))
        {
            table.Manifest.UserFolder = true;
        }
        File.WriteAllText(path, JsonSerializer.Serialize(table.Manifest, JsonDefaults.Indented));
    }

    /// <summary>
    /// The name a freshly installed table gets: the catalog's, except that an update keeps the name you gave the
    /// table (and the catalog's latest name becomes the one to go back to).
    /// </summary>
    public static (string Name, string? Original) NameAfterInstall(
        TableManifest? replacing,
        string catalogName
    ) =>
        replacing?.OriginalName != null && replacing.GameName != catalogName
            ? (replacing.GameName, catalogName)
            : (catalogName, null);

    /// <summary>
    /// Whether the table's name (or catalog link) can be changed: it needs a manifest of its own to keep it in. A
    /// VPX table in a folder of its own can: one you set up by hand gets a vrtm.json marked as yours
    /// (<see cref="TableManifest.UserFolder"/>), so Remove still leaves the folder. Loose .vpx files and store games
    /// have nowhere to keep it. A Future Pinball table's manifest sits beside the .fpt.
    /// </summary>
    public static bool CanRename(InstalledTable table) =>
        File.Exists(table.TablePath) // not removed meanwhile (no stray manifest beside a deleted .fpt)
        && !table.IsIncomplete
        && table.Manifest.Engine switch
        {
            TableManifest.Vpx => !table.SharedFolder
                && SamePath(table.Folder, Path.GetDirectoryName(table.TablePath)!)
                // A folder of yours holding several tables: which one it "is" isn't clear, so no manifest goes in.
                && (
                    File.Exists(ManifestPathFor(table.TablePath, false))
                    || !Directory.EnumerateFiles(table.Folder, "*.vpx").Skip(1).Any()
                ),
            TableManifest.FuturePinball => true,
            _ => false,
        };

    /// <summary>
    /// Renames the table and saves its manifest. A blank name, or the name it had before, puts the original back.
    /// Returns false when nothing changed.
    /// </summary>
    public static bool Rename(InstalledTable table, string? name)
    {
        if (!CanRename(table))
        {
            throw new InvalidOperationException(
                "This table has no vrtm.json to keep a new name in."
            );
        }

        var m = table.Manifest;
        var original = m.OriginalName ?? m.GameName;
        var clean = string.Join(
            ' ',
            (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        );
        var (newName, newOriginal) =
            clean == "" || clean == original ? (original, (string?)null) : (clean, original);
        if (newName == m.GameName && newOriginal == m.OriginalName)
        {
            return false;
        }

        var (oldName, oldOriginal) = (m.GameName, m.OriginalName);
        (m.GameName, m.OriginalName) = (newName, newOriginal);
        try
        {
            SaveManifest(table);
        }
        catch
        {
            // Not saved: keep showing the name that's on disk.
            (m.GameName, m.OriginalName) = (oldName, oldOriginal);
            throw;
        }
        return true;
    }

    /// <summary>The ROM sets the catalog lists for a game (*.BIN entries are Stern firmware files, not PinMAME ROM names).</summary>
    public static List<string> VpsRomNames(VpsGame game) =>
        (game.RomFiles ?? [])
            .Select(r => r.Version)
            .OfType<string>()
            .Where(v =>
                !string.IsNullOrWhiteSpace(v)
                && !v.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
            )
            .Distinct()
            .ToList();

    /// <summary>
    /// ⋯ → Fix table match…: links the table to the catalog game and table file (version) you picked, as if it
    /// had been installed from them: it gets that game's ROM, add-ons, picture and rules, and update checks
    /// compare against that version. The files on disk stay as they are; a name you gave the table stays.
    /// Picking the version it's already linked to saves only that version's current number, which ends a wrong
    /// update prompt. Needs a manifest to keep the link in (<see cref="CanRename"/>). Returns false when nothing changed.
    /// <paramref name="script"/> is what <see cref="RomDetector.Inspect"/> read from the table (slow on big
    /// tables, so read beforehand off the UI thread); without it the ROMs aren't looked at.
    /// </summary>
    public static bool Relink(
        InstalledTable table,
        VpsGame game,
        VpsTableFile tf,
        VpxRomInfo? script = null
    )
    {
        if (!CanRename(table))
        {
            throw new InvalidOperationException(
                "This table has no vrtm.json to keep the catalog link in."
            );
        }

        var m = table.Manifest;
        if (m.GameId == game.Id && m.TableFileId == tf.Id)
        {
            var (version, updatedAt) = (m.Version, m.SourceUpdatedAt);
            if (version == tf.Version && updatedAt == tf.UpdatedAt)
            {
                return false;
            }

            (m.Version, m.SourceUpdatedAt) = (tf.Version, tf.UpdatedAt);
            try
            {
                SaveManifest(table);
            }
            catch
            {
                // Not saved: keep showing what's on disk.
                (m.Version, m.SourceUpdatedAt) = (version, updatedAt);
                throw;
            }
            return true;
        }

        var before = JsonSerializer.Serialize(m, JsonDefaults.Indented);
        // A table never matched (or matched to another game) carries that one's name: take the new game's,
        // unless you renamed it yourself.
        var renamed = m.OriginalName != null;
        (m.GameName, m.OriginalName) = renamed ? (m.GameName, game.Name) : (game.Name, null);
        if (m.GameName == m.OriginalName)
        {
            m.OriginalName = null;
        }

        m.GameId = game.Id;
        m.Manufacturer = game.Manufacturer;
        m.Year = game.Year;
        m.TableFileId = tf.Id;
        m.Version = tf.Version;
        m.Authors = tf.Authors ?? [];
        m.Features = VpuRemix.FeaturesOf(tf);
        m.SourceUrl = tf.Urls?.FirstOrDefault()?.Url;
        m.ImgUrl =
            !string.IsNullOrWhiteSpace(tf.ImgUrl) ? tf.ImgUrl
            : !string.IsNullOrWhiteSpace(game.ImgUrl) ? game.ImgUrl
            : null;
        // The version you picked is the one you have: newer catalog versions of it show as updates.
        m.SourceUpdatedAt = tf.UpdatedAt;
        // Linked by hand: the automatic matching for imported tables leaves it alone.
        m.CatalogLink = Math.Max(m.CatalogLink, CatalogLink.Version);
        // ROMs, as installing works them out: the one the script names stays. A script that doesn't name one
        // gets the new game's catalog list, instead of the wrongly matched game's (or none, when it wasn't in
        // the catalog). A ROM set up as an alias (Stern game code) is the one it plays: left as it is.
        if (script != null && table.IsVpx)
        {
            if (script.NoRomNeeded || RomRequirements.TaggedNoRom(m))
            {
                m.RomNames = [];
                m.RomParents = [];
                m.RomAlias = null;
            }
            else if (script.RomName == null && m.RomAlias == null)
            {
                m.RomNames = VpsRomNames(game);
                m.RomParents = [];
            }
        }
        try
        {
            SaveManifest(table);
        }
        catch
        {
            // Not saved: keep showing what's on disk.
            var old = JsonSerializer.Deserialize<TableManifest>(before)!;
            foreach (var p in typeof(TableManifest).GetProperties().Where(p => p.CanWrite))
            {
                p.SetValue(m, p.GetValue(old));
            }
            throw;
        }
        return true;
    }

    static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The table with its manifest as saved now (a rename or job may have saved it since the scan), or the table
    /// itself when it has none.
    /// </summary>
    public static InstalledTable Fresh(InstalledTable t) =>
        ReadManifest(ManifestPathFor(t.TablePath, !t.IsVpx)) is { } m
            ? new InstalledTable(m, t.TablePath, t.Folder) { SharedFolder = t.SharedFolder }
            : t;

    static TableManifest? ReadManifest(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<TableManifest>(File.ReadAllText(path))
                : null;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or NotSupportedException
            )
        {
            return null;
        }
    }

    static string PickMainTable(List<string> tables, VpsTableFile tf)
    {
        if (tables.Count == 1)
        {
            return tables[0];
        }

        var wantVr = VpsCatalog.HasFeature(tf, "VR");
        bool IsVrName(string p) =>
            Path.GetFileNameWithoutExtension(p).Contains("VR", StringComparison.Ordinal);
        return tables.FirstOrDefault(p => IsVrName(p) == wantVr) ?? tables[0];
    }

    static bool IsArchive(string path) =>
        ArchiveExts.Contains(Path.GetExtension(path).ToLowerInvariant());

    static bool LooksLikeRom(string path, VpsGame game) =>
        game.RomFiles?.Any(r =>
            string.Equals(
                r.Version,
                Path.GetFileNameWithoutExtension(path),
                StringComparison.OrdinalIgnoreCase
            )
        ) == true;

    static List<string> Find(string root, string pattern) =>
        Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories).ToList();

    static void Unpack(string file, string staging)
    {
        if (IsArchive(file))
        {
            Extract(file, staging);
        }
        else
        {
            File.Copy(file, Path.Combine(staging, Path.GetFileName(file)));
        }
    }

    public static void Extract(string archivePath, string destDir, string? password = null)
    {
        Directory.CreateDirectory(destDir);
        // "D:\" or a folder typed with a trailing backslash already ends in one; a second would refuse every entry.
        var full = Path.GetFullPath(destDir);
        var root = Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar;
        // 7-Zip unpacks a .tar.gz only to the inner .tar, so gzip stays with SharpCompress, which reads through both.
        var encrypted = false;
        if (
            !Path.GetExtension(archivePath).Equals(".gz", StringComparison.OrdinalIgnoreCase)
            && TryNative7Zip(archivePath, destDir, root, password, out encrypted)
        )
        {
            return;
        }
        if (encrypted && string.IsNullOrEmpty(password))
        {
            throw new ArchivePasswordRequiredException(archivePath);
        }

        try
        {
            using var archive = ArchiveFactory.OpenArchive(
                archivePath,
                new ReaderOptions { Password = password }
            );
            encrypted |= archive.IsEncrypted || archive.Entries.Any(e => e.IsEncrypted);
            if (encrypted && string.IsNullOrEmpty(password))
            {
                throw new ArchivePasswordRequiredException(archivePath);
            }

            // 7z (and solid RAR) packs many files into one compressed stream. Opening entries one by one
            // makes each restart that stream from the top, so a big table pack takes hours; read it once, in order.
            if (archive.IsSolid || archive.Type == ArchiveType.SevenZip)
            {
                using var reader = archive.ExtractAllEntries();
                while (reader.MoveToNextEntry())
                {
                    if (Target(reader.Entry, destDir, root) is not { } dest)
                    {
                        continue;
                    }

                    using var src = reader.OpenEntryStream();
                    using var dst = File.Create(dest);
                    src.CopyTo(dst);
                }
                return;
            }

            foreach (var entry in archive.Entries)
            {
                if (Target(entry, destDir, root) is not { } dest)
                {
                    continue;
                }

                using var src = entry.OpenEntryStream();
                using var dst = File.Create(dest);
                src.CopyTo(dst);
            }
        }
        catch (Exception e)
            when (e is not ArchivePasswordRequiredException
                && (
                    IsPasswordFailure(e)
                    || (
                        encrypted
                        && password != null
                        && e is (InvalidDataException or InvalidOperationException)
                    )
                )
            )
        {
            throw new ArchivePasswordRequiredException(archivePath, password != null, e);
        }
    }

    /// <summary>
    /// Unpacks with the bundled 7-Zip library (SevenZipExtractor's 7z.dll), several times faster than
    /// SharpCompress's managed LZMA decoder (a 330 MB table pack: ~1 s against ~10 s) and one pass over
    /// solid archives. False if it can't open or finish the archive, so the caller falls back.
    /// </summary>
    static bool TryNative7Zip(
        string archivePath,
        string destDir,
        string root,
        string? password,
        out bool encrypted
    )
    {
        encrypted = false;
        try
        {
            using var archive = new SevenZipExtractor.ArchiveFile(archivePath, password ?? "");
            encrypted = archive.Entries.Any(e => e.IsEncrypted);
            if (encrypted && string.IsNullOrEmpty(password))
            {
                return false;
            }
            archive.Extract(e => Target(e.IsFolder, e.FileName, destDir, root));
            return true;
        }
        catch (Exception e)
        {
            if (IsPasswordFailure(e))
            {
                encrypted = true;
                if (password != null)
                {
                    throw new ArchivePasswordRequiredException(archivePath, incorrect: true, e);
                }
            }
            return false;
        }
    }

    static bool IsPasswordFailure(Exception e) =>
        e
            is System.Security.Cryptography.CryptographicException
                or SharpCompress.Common.CryptographicException
        || e.Message.Contains("password", StringComparison.OrdinalIgnoreCase)
        || e.Message.Contains("encrypted", StringComparison.OrdinalIgnoreCase);

    static string? Target(IEntry entry, string destDir, string root) =>
        Target(entry.IsDirectory, entry.Key, destDir, root);

    /// <summary>Where an entry lands under <paramref name="destDir"/>, its folder created; null for folders and path-traversal entries.</summary>
    static string? Target(bool isFolder, string? key, string destDir, string root)
    {
        if (isFolder || string.IsNullOrEmpty(key))
        {
            return null;
        }

        var dest = Path.GetFullPath(Path.Combine(destDir, key));
        if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        return dest;
    }

    static void CopyTree(string src, string dest, HashSet<string>? keep = null)
    {
        foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
        {
            CopyFile(file, Path.Combine(dest, Path.GetRelativePath(src, file)), keep);
        }
    }

    /// <summary>Copies over what's there, except a file in <paramref name="keep"/> (full paths), which stays as it is.</summary>
    static void CopyFile(string src, string dest, HashSet<string>? keep = null)
    {
        if (keep?.Contains(Path.GetFullPath(dest)) == true)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(src, dest, overwrite: true);
    }

    static void MoveFile(string src, string dest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Move(src, dest, overwrite: true);
    }

    public static string SafeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        return name.Trim().TrimEnd('.');
    }
}
