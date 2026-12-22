using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// Setup → VPX: where VPX and the tables are, installing VPX builds, and its settings files.
public sealed partial class VpxViewModel(MainViewModel app) : ChildViewModel(app)
{
    // ---- Folders and which builds to offer ----

    [ObservableProperty]
    public partial string VpxDir { get; set; } = "";

    /// <summary>Every table folder, the install one first (<see cref="AppSettings.AllTablesDirs"/>).</summary>
    public ObservableCollection<TableFolderRow> TableFolders { get; } = [];

    [ObservableProperty]
    public partial bool VpxUseNightlyBuilds { get; set; }

    [ObservableProperty]
    public partial string VpxStatus { get; set; } = "";

    /// <summary>Why the VPX install folder can't be used, or "".</summary>
    [ObservableProperty]
    public partial string VpxDirWarning { get; set; } = "";

    [ObservableProperty]
    public partial bool CanCopyFromOldVpx { get; set; }

    string _oldVpxDir = "";

    /// <summary>Says when <paramref name="dir"/> holds VPX older than 10.9, and offers to copy its tables.</summary>
    string? WarnIfOldVpx(string dir)
    {
        var old = VpxSetup.OldVersion(dir);
        _oldVpxDir = old == null ? "" : dir;
        CanCopyFromOldVpx = old != null && TableImport.FindTablesDir(dir) != null;
        VpxDirWarning =
            old == null
                ? ""
                : $"{dir} has VPX {old}. VR Table Manager needs 10.9 or later. Choose an empty or new folder, so that install stays as it is.";
        return old;
    }

    partial void OnVpxDirChanged(string value)
    {
        // A newly chosen old install isn't saved. One saved before stays, with the warning.
        if (WarnIfOldVpx(value) != null && value != Settings.VpxDir)
        {
            VpxDirWarning += $" Not saved: still using {Settings.VpxDir}.";
            return;
        }
        SaveSetting(s => s.VpxDir = value);
        App.Graphics.LoadGraphics();
        App.RefreshSetupStatus();
        App.Library.RefreshInstalled();
    }

    /// <summary>Saves the table folders (<paramref name="install"/> first, the one new tables go into) and lists them again.</summary>
    void SaveTableFolders(string install, IEnumerable<string> others)
    {
        SaveSetting(s =>
        {
            s.TablesDir = install;
            s.OtherTablesDirs = [.. others];
        });
        ShowTableFolders(Settings);
        App.RefreshSetupStatus();
        App.Library.RefreshInstalled();
    }

    void ShowTableFolders(AppSettings s)
    {
        TableFolders.Clear();
        foreach (var d in s.AllTablesDirs)
        {
            TableFolders.Add(
                new TableFolderRow(
                    d,
                    IsInstallFolder: TableFolders.Count == 0,
                    Missing: !Directory.Exists(d),
                    CanRemove: s.AllTablesDirs.Count > 1,
                    Loose: TableImport.LooseTables(d).Count
                )
            );
        }
    }

    /// <summary>Looks at the folders again, after you've changed them outside the app.</summary>
    internal void RefreshFolderWarnings()
    {
        WarnIfOldVpx(Settings.VpxDir);
        ShowTableFolders(Settings);
    }

    partial void OnVpxUseNightlyBuildsChanged(bool value) =>
        SaveSetting(s => s.VpxUseNightlyBuilds = value);

    internal override void LoadSettings(AppSettings s)
    {
        VpxDir = s.VpxDir;
        ShowTableFolders(s);
        VpxUseNightlyBuilds = s.VpxUseNightlyBuilds;
    }

    internal void RefreshStatus() =>
        VpxStatus = Engines.For(TableManifest.Vpx).DescribeSetup(Settings);

    // ---- Installing VPX ----

    [ObservableProperty]
    public partial string LatestVpx { get; set; } = "";

    [ObservableProperty]
    public partial bool IsInstallingVpx { get; set; }

    [ObservableProperty]
    public partial double VpxProgress { get; set; }

    [RelayCommand]
    public async Task CheckVpxUpdateAsync()
    {
        try
        {
            var releases = await VpxSetup.FindReleasesAsync(
                CancellationToken.None,
                Settings.VpxUseNightlyBuilds
            );
            var (text, hasUpdate) = VpxSetup.DescribeUpdate(
                releases,
                VpxSetup.InstalledVersion(Settings),
                Settings.VpxKeptBuild
            );
            LatestVpx =
                VpxSetup.WhyNotInstallInto(Settings.VpxDir)
                ?? (hasUpdate ? $"{text} ({releases.Latest!.Size / 1_048_576} MB)" : text);
        }
        catch (Exception e)
        {
            LatestVpx = "Couldn't check GitHub: " + e.Message;
        }
    }

    CancellationTokenSource? _vpxInstallCts;

    /// <summary>The bar can't show progress (checking GitHub, extracting): it just shows activity.</summary>
    [ObservableProperty]
    public partial bool VpxProgressUnknown { get; set; }

    [RelayCommand]
    void CancelVpxInstall() => _vpxInstallCts?.Cancel();

    /// <summary>The build list: releases and (with nightly builds on) recent nightlies, to go back to an older one.</summary>
    public ObservableCollection<VpxBuildChoice> VpxBuilds { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallChosenVpxCommand))]
    public partial VpxBuildChoice? ChosenVpxBuild { get; set; }

    [ObservableProperty]
    public partial bool HasVpxBuilds { get; set; }

    [RelayCommand]
    async Task LoadVpxBuildsAsync()
    {
        LatestVpx = "Getting the list of VPX builds from GitHub…";
        try
        {
            await RefreshVpxBuildsAsync();
            LatestVpx = HasVpxBuilds
                ? $"{VpxBuilds.Count} builds. Pick one and click INSTALL THIS BUILD."
                    + (
                        Settings.VpxUseNightlyBuilds
                            ? ""
                            : " Turn on nightly builds below to list those too."
                    )
                : "No VPX builds found for this OS.";
        }
        catch (Exception e)
        {
            LatestVpx = "Couldn't check GitHub: " + e.Message;
        }
    }

    async Task RefreshVpxBuildsAsync()
    {
        var builds = await VpxSetup.FindBuildsAsync(
            CancellationToken.None,
            Settings.VpxUseNightlyBuilds
        );
        VpxBuilds.Clear();
        foreach (var b in builds)
        {
            VpxBuilds.Add(b);
        }
        HasVpxBuilds = VpxBuilds.Count > 0;
        MarkInstalledVpxBuild();
        ChosenVpxBuild = VpxBuilds.FirstOrDefault(b => b.Installed) ?? VpxBuilds.FirstOrDefault();
    }

    /// <summary>Marks which build in the list is the installed one (after the list loads, and after an install).</summary>
    void MarkInstalledVpxBuild()
    {
        var installed = VpxSetup.InstalledVersion(Settings);
        var chosen = ChosenVpxBuild;
        for (var i = 0; i < VpxBuilds.Count; i++)
        {
            var b = VpxBuilds[i];
            var now = VpxSetup.IsInstalled(b, installed);
            if (b.Installed != now)
            {
                VpxBuilds[i] = b with { Installed = now };
                if (ReferenceEquals(b, chosen))
                {
                    ChosenVpxBuild = VpxBuilds[i];
                }
            }
        }
    }

    bool CanInstallChosenVpx() => ChosenVpxBuild != null;

    /// <summary>The installed build can be picked too: installing it again repairs a damaged VPX folder.</summary>
    public string ChosenVpxButtonText =>
        ChosenVpxBuild is { Installed: true } ? "REINSTALL THIS BUILD" : "INSTALL THIS BUILD";

    partial void OnChosenVpxBuildChanged(VpxBuildChoice? value) =>
        OnPropertyChanged(nameof(ChosenVpxButtonText));

    /// <summary>
    /// Installs the build picked from the list, older or newer, and keeps it: newer builds aren't offered as
    /// updates until INSTALL / UPDATE VPX is clicked.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanInstallChosenVpx))]
    Task InstallChosenVpxAsync() =>
        RunVpxInstallAsync(async ct =>
        {
            if (ChosenVpxBuild is not { } build)
            {
                return null;
            }
            LatestVpx = $"Finding the download for {build.Label}…";
            if (await VpxSetup.ResolveAsync(build, ct) is not { } rel)
            {
                LatestVpx =
                    "GitHub no longer has that nightly's download (they expire after a while). Pick a newer one.";
                return null;
            }
            Settings.VpxKeptBuild = rel.Tag;
            Settings.Save();
            return rel;
        });

    [RelayCommand]
    internal Task InstallVpxAsync() =>
        RunVpxInstallAsync(async ct =>
        {
            // The newest build again: a build picked from the list stops being kept.
            if (Settings.VpxKeptBuild != null)
            {
                Settings.VpxKeptBuild = null;
                Settings.Save();
            }
            LatestVpx = "Checking GitHub for the newest VPX build…";
            var releases = await VpxSetup.FindReleasesAsync(ct, Settings.VpxUseNightlyBuilds);
            var installed = VpxSetup.InstalledVersion(Settings);
            var (text, hasUpdate) = VpxSetup.DescribeUpdate(releases, installed);
            // Only install what's offered; never an older build over a newer install.
            if (releases.Latest is not { } rel || (installed != null && !hasUpdate))
            {
                LatestVpx = text;
                return null;
            }
            return rel;
        });

    /// <summary>Installs the build <paramref name="pick"/> chooses (null: nothing to install; it says why).</summary>
    async Task RunVpxInstallAsync(Func<CancellationToken, Task<VpxRelease?>> pick)
    {
        if (IsInstallingVpx)
        {
            return; // UPDATE ALL while an install from the VPX section runs: one at a time into the VPX folder
        }

        IsInstallingVpx = true;
        VpxProgress = 0;
        VpxProgressUnknown = true;
        using var cts = _vpxInstallCts = new CancellationTokenSource();
        try
        {
            if (await pick(cts.Token) is not { } rel)
            {
                return;
            }
            var progress = new Progress<double>(p =>
            {
                VpxProgressUnknown = false;
                VpxProgress = p * 100;
            });
            await VpxSetup.InstallAsync(
                Settings,
                rel,
                progress,
                s =>
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        LatestVpx = s;
                        if (s.StartsWith("Extracting"))
                        {
                            VpxProgressUnknown = true;
                        }
                    }),
                cts.Token
            );
            if (HasVpxBuilds)
            {
                try
                {
                    await RefreshVpxBuildsAsync();
                }
                catch (Exception e)
                {
                    LatestVpx =
                        $"Installed {rel.Tag}. Couldn't refresh the build list: {e.Message}";
                    return;
                }
            }
            LatestVpx =
                $"Installed {rel.Tag}."
                + (
                    Settings.VpxKeptBuild == rel.Tag
                        ? " Newer builds won't be offered as updates until you click INSTALL / UPDATE VPX."
                        : ""
                );
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            LatestVpx = "Install cancelled.";
        }
        catch (Exception e)
        {
            LatestVpx =
                "Install failed: "
                + e.Message
                + e switch
                {
                    UnauthorizedAccessException =>
                        $" Windows didn't allow writing to {Settings.VpxDir}. Pick a folder you own (Browse), or allow VR Table Manager in Windows Security → Ransomware protection → Controlled folder access.",
                    IOException
                        when e.HResult
                            is unchecked((int)0x80070020)
                                or unchecked((int)0x80070021) =>
                        " A VPX file is in use: close VPX (and the VR lobby) and try again.",
                    HttpRequestException or TimeoutException =>
                        " If it keeps failing, download the Windows BGFX zip yourself from github.com/vpinball/vpinball/releases, unzip it into a folder and choose that folder above.",
                    _ => "",
                };
        }
        finally
        {
            _vpxInstallCts = null;
            VpxProgressUnknown = false;
            IsInstallingVpx = false;
            MarkInstalledVpxBuild();
            App.RefreshSetupStatus();
            await App.Updates.CheckUpdatesAsync();
        }
    }

    [RelayCommand]
    async Task BrowseVpxDirAsync()
    {
        if (await Ui.PickFolderAsync("VPX install folder") is not { } d)
        {
            return;
        }

        VpxDir = d;
        if (
            _oldVpxDir == d
            && CanCopyFromOldVpx
            && await Ui.ConfirmAsync(
                "That's an older VPX",
                $"{VpxDirWarning}\n\nIts tables can be copied into {Settings.TablesDir}, one folder each. {d} isn't changed.",
                "Copy tables"
            )
        )
        {
            await CopyTablesAsync(d);
        }
    }

    [RelayCommand]
    Task CopyFromOldVpxAsync() => CopyTablesAsync(_oldVpxDir);

    [ObservableProperty]
    public partial string TableFoldersStatus { get; set; } = "";

    /// <summary>Adds a table folder. Its tables show up in My Tables and the VR lobby; new installs still go where they did.</summary>
    [RelayCommand]
    async Task AddTableFolderAsync()
    {
        if (await Ui.PickFolderAsync("Another folder for VPX tables") is not { } d)
        {
            return;
        }

        var s = Settings;
        if (WhyNotAFolder(d) is { } why)
        {
            TableFoldersStatus = why;
            return;
        }

        // Loose tables in the folder itself, or in its Tables folder when it's a VPX install.
        var found = TableImport.FindTablesDir(d) ?? d;
        var tables = TableImport.LooseTables(d).Count > 0 ? d : found;
        var loose = TableImport.LooseTables(tables);
        if (loose.Count > 0)
        {
            TableFoldersStatus =
                $"Not added: {(loose.Count == 1 ? "1 table is" : $"{loose.Count} tables are")} loose in that folder.";
            var names =
                string.Join("\n", loose.Take(8).Select(f => "• " + f))
                + (loose.Count > 8 ? $"\n• …and {loose.Count - 8} more" : "");
            if (
                await Ui.ConfirmAsync(
                    "One folder per table",
                    $"These tables are loose in {tables}:\n\n{names}\n\nVR Table Manager needs a separate folder for each table. It can copy them into {s.TablesDir}, one folder each. {tables} isn't changed.\n\nOr move each table into a folder yourself and add this folder again.",
                    "Copy tables"
                )
            )
            {
                TableFoldersStatus = "";
                await CopyTablesAsync(tables, exact: true);
            }
            return;
        }

        var added = "";
        // A VPX install folder with its tables in Tables: that's the folder to list.
        if (found != d && TableImport.TableFolders(d).Count == 0)
        {
            d = found;
            if (WhyNotAFolder(d) is { } whyNot)
            {
                TableFoldersStatus = whyNot;
                return;
            }
            added = $"Added {d}, where the tables are.";
        }

        TableFoldersStatus = added;
        SaveTableFolders(s.TablesDir, [.. s.OtherTablesDirs, d]);
    }

    /// <summary>Why a picked folder can't join the table folders, or null.</summary>
    string? WhyNotAFolder(string d)
    {
        if (Settings.IsTablesRoot(d))
        {
            return "That folder is already in the list.";
        }

        // A folder inside another (or around one) would list its tables twice, or a table folder as a table.
        return Settings.AllTablesDirs.FirstOrDefault(t => Inside(d, t) || Inside(t, d)) is { } clash
            ? $"That folder is inside {clash}, or holds it. Pick a folder beside the others."
            : null;

        static bool Inside(string folder, string root) =>
            Path.GetFullPath(folder)
                .TrimEnd('\\', '/')
                .StartsWith(
                    Path.GetFullPath(root).TrimEnd('\\', '/') + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                );
    }

    /// <summary>New tables (downloads and copies from another install) go into this folder from now on.</summary>
    [RelayCommand]
    void MakeInstallFolder(TableFolderRow row)
    {
        var s = Settings;
        if (TableImport.LooseTables(row.Path).Count > 0)
        {
            TableFoldersStatus =
                "That folder has loose tables. Copy them into table folders first.";
            ShowTableFolders(s);
            return;
        }
        TableFoldersStatus = "";
        SaveTableFolders(
            row.Path,
            s.AllTablesDirs.Where(d =>
                !string.Equals(d, row.Path, StringComparison.OrdinalIgnoreCase)
            )
        );
    }

    /// <summary>Takes a folder off the list. Nothing is deleted: its tables just stop showing until it's added again.</summary>
    [RelayCommand]
    void RemoveTableFolder(TableFolderRow row)
    {
        var rest = Settings
            .AllTablesDirs.Where(d =>
                !string.Equals(d, row.Path, StringComparison.OrdinalIgnoreCase)
            )
            .ToList();
        if (rest.Count == 0)
        {
            return; // there's always one to install into
        }
        // Taking the install folder off: new tables go into the first other folder that's there right now.
        var install = row.IsInstallFolder
            ? rest.FirstOrDefault(d => Directory.Exists(d) && TableImport.LooseTables(d).Count == 0)
                ?? rest.FirstOrDefault(Directory.Exists)
            : Settings.TablesDir;
        if (install == null)
        {
            TableFoldersStatus =
                "None of the other folders are there right now (a drive that isn't plugged in?), so new tables would have nowhere to go. Plug it in or add another folder first.";
            return;
        }
        TableFoldersStatus =
            $"Took {row.Path} off the list. Its tables are still on disk; ADD TABLE FOLDER brings them back.";
        SaveTableFolders(
            install,
            rest.Where(d => !string.Equals(d, install, StringComparison.OrdinalIgnoreCase))
        );
    }

    [RelayCommand]
    void OpenTableFolder(TableFolderRow row) => App.OpenFolder(row.Path);

    [ObservableProperty]
    public partial string ImportStatus { get; set; } = "";

    /// <summary>Copies the tables of another VPX install (its folder or its Tables folder) into the tables folder.</summary>
    [RelayCommand]
    async Task ImportTablesAsync()
    {
        if (await Ui.PickFolderAsync("Another VPX install, or its Tables folder") is { } src)
        {
            await CopyTablesAsync(src);
        }
    }

    /// <summary>A listed folder's loose tables, copied into folders of their own.</summary>
    [RelayCommand]
    Task CopyLooseTablesAsync(TableFolderRow row) => CopyTablesAsync(row.Path, exact: true);

    static bool SamePath(string a, string b) =>
        string.Equals(
            Path.GetFullPath(a).TrimEnd('\\', '/'),
            Path.GetFullPath(b).TrimEnd('\\', '/'),
            StringComparison.OrdinalIgnoreCase
        );

    /// <summary>
    /// A listed folder is copied whole and comes off the list, so say so when it also has tables that are fine.
    /// False when there's nothing to copy or the answer is no.
    /// </summary>
    async Task<bool> ConfirmCopyListedAsync(string tables)
    {
        var loose = TableImport.LooseTables(tables).Count;
        if (loose == 0)
        {
            ImportStatus = "Those tables are already in My Tables, one folder each.";
            return false;
        }

        var foldered = TableImport.TableFolders(tables).Count;
        return foldered == 0
            || await Ui.ConfirmAsync(
                "Copy the whole folder?",
                $"{tables} has {loose} loose and {foldered} in table folders. All of them are copied, and then this folder comes off the list. Nothing in it is deleted.\n\nIf only a few are loose, it's quicker to move those into folders yourself.",
                "Copy all"
            );
    }

    /// <summary>For copying out of the install folder itself. False when nothing usable was picked.</summary>
    async Task<bool> ChooseNewInstallFolderAsync(string old)
    {
        if (
            !await Ui.ConfirmAsync(
                "Choose a new table folder",
                $"Tables install into {old}, so they can't be copied into it. Choose a new or empty folder. The copies go there, and so do new installs.",
                "Choose folder"
            ) || await Ui.PickFolderAsync("New folder for VPX tables") is not { } d
        )
        {
            return false;
        }

        // Another folder already in the list will do too.
        var listed = Settings.IsTablesRoot(d) && !SamePath(d, old);
        if (!listed && WhyNotAFolder(d) is { } why)
        {
            ImportStatus = why;
            return false;
        }
        if (TableImport.LooseTables(d).Count > 0)
        {
            ImportStatus = "That folder has loose tables too. Choose a new or empty one.";
            return false;
        }
        SaveTableFolders(d, Settings.AllTablesDirs.Where(t => !SamePath(t, d)).ToList());
        return true;
    }

    bool _copying;

    /// <summary>One copy at a time: two could write the same table.</summary>
    async Task CopyTablesAsync(string src, bool exact = false)
    {
        if (_copying)
        {
            ImportStatus = "Tables are already being copied.";
            return;
        }

        _copying = true;
        var copied = 0;
        // One VR patch list for the whole copy, after the offer to link.
        App.Play.HoldVrPatchCheck = true;
        try
        {
            try
            {
                copied = await CopyAsync(src, exact);
            }
            finally
            {
                _copying = false;
            }
            await OfferToLinkAsync(copied);
        }
        finally
        {
            App.Play.HoldVrPatchCheck = false;
            App.Play.CheckQueuedVrPatchesSoon();
        }
    }

    /// <summary>Copies them and returns how many; 0 also when you said no or it failed.</summary>
    async Task<int> CopyAsync(string src, bool exact)
    {
        // A listed folder with loose tables is the one meant, not a Tables folder inside it.
        exact |= Settings.IsTablesRoot(src) && TableImport.LooseTables(src).Count > 0;
        if ((exact ? src : TableImport.FindTablesDir(src)) is not { } tables)
        {
            ImportStatus = "No .vpx tables in that folder or its Tables folder.";
            return 0;
        }
        if (Settings.IsTablesRoot(tables) && !await ConfirmCopyListedAsync(tables))
        {
            return 0;
        }
        // Tables can't be copied into the folder they're in: a new install folder first.
        var before = (Install: Settings.TablesDir, Others: Settings.OtherTablesDirs.ToList());
        var newFolder = SamePath(tables, Settings.TablesDir);
        if (newFolder && !await ChooseNewInstallFolderAsync(tables))
        {
            return 0;
        }
        var listed = Settings.IsTablesRoot(tables);
        var job = new JobItem(
            "Copy tables from " + Path.GetFileName(src.TrimEnd(Path.DirectorySeparatorChar))
        );
        App.Downloads.Jobs.Insert(0, job);
        ImportStatus = "Copying tables…";
        var copied = 0;
        var moves = new List<(string From, string To)>();
        try
        {
            var r = await Task.Run(() =>
                TableImport.Import(
                    tables,
                    Settings,
                    job.Report,
                    job.Cts.Token,
                    exact: true,
                    moved: (from, to) => moves.Add((from, to))
                )
            );
            copied = r.Copied.Count;
            foreach (var folder in r.Changed)
            {
                App.Play.QueueVrPatchCheck(folder);
            }
            var text =
                $"✓ Copied {r.Copied.Count} table{(r.Copied.Count == 1 ? "" : "s")}."
                + (r.Skipped.Count > 0 ? $" {r.Skipped.Count} already here, left as they are." : "")
                + (
                    r.Filled.Count > 0
                        ? $" Added what {r.Filled.Count} of those {(r.Filled.Count == 1 ? "was" : "were")} missing (PuP pack, backglass, ROM) from the install."
                        : ""
                )
                + (r.Failed.Count > 0 ? $" Couldn't copy: {string.Join("; ", r.Failed)}" : "")
                + (r.Notes.Count > 0 ? $" Check: {string.Join(" ", r.Notes)}" : "");
            if (r.NotCopied.Count > 0)
            {
                text +=
                    $" Not copied, because a different table has that folder name: {string.Join(", ", r.NotCopied)}."
                    + (listed ? $" {tables} stays on the list." : "");
            }
            // Every table is in a folder now. The old folder comes off the list, or they'd show twice.
            if (listed && r.Failed.Count == 0 && r.NotCopied.Count == 0)
            {
                SaveTableFolders(
                    Settings.TablesDir,
                    Settings.OtherTablesDirs.Where(d => !SamePath(d, tables)).ToList()
                );
                text += $" {tables} is off the list now. Nothing in it was deleted.";
            }
            job.Finish(text, error: r.Copied.Count == 0 && r.Failed.Count > 0);
            ImportStatus = text;
        }
        catch (OperationCanceledException)
        {
            job.Finish("Cancelled", error: true);
            ImportStatus = "Cancelled.";
        }
        catch (Exception e)
        {
            job.Finish("Couldn't copy tables: " + e.Message, error: true);
            ImportStatus = "Couldn't copy tables: " + e.Message;
        }
        finally
        {
            if (moves.Count > 0)
            {
                SaveSetting(s =>
                {
                    foreach (var (from, to) in moves)
                    {
                        s.MoveTablePaths(from, to);
                    }
                });
            }
            // Nothing went into the new install folder: back to the one before.
            if (newFolder && moves.Count == 0)
            {
                SaveTableFolders(before.Install, before.Others);
                ImportStatus += $" Tables still install into {before.Install}.";
            }
            App.Library.RefreshInstalled();
        }
        return copied;
    }

    async Task OfferToLinkAsync(int copied)
    {
        // Copied tables have no catalog version, so no update checks: offer to link them.
        if (
            copied > 0
            && App.Catalog.AllGames.Count > 0
            && await Ui.ChoiceAsync(
                "Link the copied tables?",
                $"Copied tables aren't linked to the catalog, so they aren't checked for updates. AUTO-LINK links each "
                    + "one it's sure of to its catalog version, from the author and version in its file name and "
                    + "Table Info, and lists the rest for you to link with ⋯ → Fix table match…. You can run it later "
                    + "from Setup → Updates.",
                ["AUTO-LINK", "NOT NOW"]
            ) == 0
        )
        {
            await App.Library.AutoLinkTablesAsync();
        }
    }

    [RelayCommand]
    void OpenVpxFolder() => App.OpenFolder(Settings.VpxDir);

    /// <summary>What happened when opening a settings file (shown under the buttons).</summary>
    [ObservableProperty]
    public partial string SettingsFilesStatus { get; set; } = "";

    /// <summary>The player's own VPinballX.ini: the bottom layer for both VR and desktop play.</summary>
    [RelayCommand]
    void OpenOwnVpxIni()
    {
        if (VpxIniLayers.BasePath(Settings) is { } ini)
        {
            SettingsFilesStatus = "";
            Ui.OpenExternal(ini);
        }
        else
        {
            SettingsFilesStatus =
                "VPX hasn't saved settings yet. Start VPinballX.exe on its own once (not from here) and it creates VPinballX.ini.";
        }
    }

    [RelayCommand]
    void OpenVrIni()
    {
        var ini = VpxSetup.VrIniPath(Settings);
        if (!File.Exists(ini))
        {
            VpxSetup.EnsureVrIni(Settings);
        }

        Ui.OpenExternal(ini);
    }

    [RelayCommand]
    void OpenCabinetIni()
    {
        var ini = VpxSetup.CabinetIniPath(Settings);
        if (!File.Exists(ini))
        {
            VpxSetup.EnsureCabinetIni(Settings);
        }

        Ui.OpenExternal(ini);
    }

    [RelayCommand]
    void OpenDesktopIni()
    {
        var ini = VpxSetup.DesktopIniPath(Settings);
        if (!File.Exists(ini))
        {
            VpxSetup.EnsureDesktopIni(Settings);
        }

        Ui.OpenExternal(ini);
    }
}

/// <summary>
/// A row in Setup's table folder list: where it is, whether new tables install into it, whether it's there right now
/// (a drive that isn't plugged in), and whether it can be taken off the list (not the only one).
/// </summary>
public sealed record TableFolderRow(
    string Path,
    bool IsInstallFolder,
    bool Missing,
    bool CanRemove,
    int Loose
)
{
    public bool CanMakeInstallFolder => !IsInstallFolder && !Missing && Loose == 0;

    public bool HasLooseTables => Loose > 0;

    public string LooseWarning =>
        (Loose == 1 ? "1 table is" : $"{Loose} tables are")
        + " loose in this folder. VR Table Manager needs a folder for each table.";

    /// <summary>The install folder is made on the first install, so only another missing folder says NOT FOUND.</summary>
    public bool ShowNotFound => !IsInstallFolder && Missing;
}
