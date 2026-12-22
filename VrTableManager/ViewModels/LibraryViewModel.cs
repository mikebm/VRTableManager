using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// My Tables: the installed tables, their cards and what the cards do that is not playing, ROMs, add-ons or lobby media.
public sealed partial class LibraryViewModel(MainViewModel app) : ChildViewModel(app)
{
    readonly List<InstalledTable> _refreshQueued = [];

    /// <summary>
    /// <see cref="RefreshTable"/> once the current work is done, for every table that asked meanwhile. The ROM
    /// recheck calls this: a refresh starts that recheck itself, so a direct call would nest one in another.
    /// </summary>
    internal void RefreshTableSoon(InstalledTable table)
    {
        _refreshQueued.Add(table);
        if (_refreshQueued.Count > 1)
        {
            return;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(
            () =>
            {
                var tables = TableInstaller.DistinctTables(_refreshQueued).ToArray();
                _refreshQueued.Clear();
                RefreshTable(tables);
            },
            Avalonia.Threading.DispatcherPriority.Background
        );
    }

    /// <summary>Greys the table's card buttons while a job has the table (see <see cref="AppStatus"/>).</summary>
    internal void SetBusy(string tablePath, bool on)
    {
        foreach (
            var i in _allInstalled.Where(i =>
                string.Equals(i.Table.TablePath, tablePath, StringComparison.OrdinalIgnoreCase)
            )
        )
        {
            i.IsBusy = on;
        }
    }

    // ---- My tables -------------------------------------------------------------

    public ObservableCollection<InstalledItem> Installed { get; } = [];

    public string[] InstalledFilters { get; } =
    [
        "All",
        "Favourites",
        UpdatesFilter,
        "Most played",
        "Recently played",
        NotTrackedFilter,
        LinkedFilter,
        UnlinkedFilter,
    ];

    /// <summary>The filter that shows only tables with a newer version (the updates banner's SHOW THEM).</summary>
    const string UpdatesFilter = "Updates";

    /// <summary>Tables linked to a catalog version, whether or not they're tracked for updates.</summary>
    const string LinkedFilter = "Linked";

    /// <summary>Tables update checks can't compare (no catalog version): AUTO-LINK's SHOW THEM, to fix by hand.</summary>
    const string UnlinkedFilter = "Not linked";

    /// <summary>Catalog-linked tables whose update tracking is turned off.</summary>
    const string NotTrackedFilter = "Not tracked";

    [RelayCommand]
    void ShowTableUpdates()
    {
        // All of them, as the banner counts them: no search, engine or other filter narrowing the list.
        _refillingChoices = true;
        InstalledSearch = "";
        InstalledEngine = InstalledEngines[0];
        _refillingChoices = false;
        ClearInstalledFilters();
        InstalledFilter = UpdatesFilter;
    }

    [ObservableProperty]
    public partial string InstalledFilter { get; set; } = "All";

    [ObservableProperty]
    public partial string InstalledEmptyText { get; set; } = "";

    [ObservableProperty]
    public partial int InstalledTotal { get; set; }

    /// <summary>"48 of 312 tables" while the search or a filter hides some, else "312 tables".</summary>
    [ObservableProperty]
    public partial string InstalledShownText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsInstalledNarrowed { get; set; }

    partial void OnInstalledFilterChanged(string value)
    {
        // Kept in settings, like the Collection filter, so My Tables opens on it next time.
        if (value != null && Settings.LibraryFilter != value)
        {
            Settings.LibraryFilter = value;
            Settings.Save();
        }
        InstalledFilterChanged(value);
    }

    List<InstalledItem> _allInstalled = [];

    /// <summary>Every installed table, whatever My Tables' search and filters show (empty until the first scan is in).</summary>
    internal IReadOnlyList<InstalledItem> AllInstalled => _allInstalled;
    PlayStats _stats = new();

    /// <summary>The play counts, favourites and last-played times (read from the stats file).</summary>
    internal PlayStats Stats => _stats;

    /// <summary>Changes the stats file and keeps the result as the current stats. Throws if the file can't be written.</summary>
    internal void MutateStats(Action<PlayStats> change) => _stats = PlayStats.Mutate(change);

    /// <summary>False until the first scan is in: My Tables says it's loading, and nothing is filtered.</summary>
    [ObservableProperty]
    public partial bool IsLoaded { get; set; }

    // Asynchronously: the catalog's work mustn't run in the middle of the scan that completes this.
    readonly TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes with the first scan, for what needs the list of tables at startup.</summary>
    internal Task Ready => _loaded.Task;

    int _scanGeneration;

    /// <summary>
    /// The startup scan: the folders and each table's files are read in the background, so the window is up and
    /// responding meanwhile. A <see cref="RefreshInstalled"/> in that time is newer, and this one is dropped.
    /// </summary>
    internal async Task LoadInstalledAsync()
    {
        var generation = _scanGeneration;
        try
        {
            var (found, sizes) = await Task.Run(() => (ReadLibrary(), TableSizes.Load()));
            StartupLog.Mark($"read {found.Count} tables");
            _savedSizes ??= sizes; // a scan meanwhile may have loaded them already, and counted more
            if (generation == _scanGeneration)
            {
                ShowLibrary(found);
                StartupLog.Mark("My Tables filled");
            }
        }
        finally
        {
            // Also after a scan that failed (which is reported): the catalog mustn't wait for ever.
            IsLoaded = true;
            _loaded.TrySetResult();
            App.Couch.Refresh(); // or it stays on "Loading your tables…" when the scan failed
        }
    }

    /// <summary>What a card shows that takes reading the table's folder.</summary>
    sealed record CardFiles(
        InstalledTable Table,
        IReadOnlyDictionary<AddonKind, AddonState> Addons,
        (string? Card, string? Playfield, string? Backglass, string? Wheel) Artwork,
        double? Scale,
        double? VrHeight,
        bool AttractAudio,
        bool LobbyVideoFile,
        bool LoadingVideoFile,
        bool WheelArtFile,
        bool DmdFix
    );

    /// <summary>The disk half of a rescan. Safe off the UI thread: it touches no view model.</summary>
    List<CardFiles> ReadLibrary() => TableInstaller.Scan(Settings).Select(ReadCard).ToList();

    CardFiles ReadCard(InstalledTable t) =>
        new(
            t,
            Enum.GetValues<AddonKind>()
                .ToDictionary(k => k, k => Services.Addons.StateOf(t, k, Settings)),
            (
                UserArtwork.Key(t, UserArtwork.Kind.Card),
                UserArtwork.Key(t, UserArtwork.Kind.Playfield),
                UserArtwork.Key(t, UserArtwork.Kind.Backglass),
                UserArtwork.Key(t, UserArtwork.Kind.Wheel)
            ),
            t.IsVpx ? VpxGraphics.ReadTableScale(t.TablePath) : null,
            t.IsVpx ? VrFit.ReadTableHeight(t.TablePath) : null,
            t.IsVpx && MediaPackAudio.Existing(t.Folder) != null,
            t.HasOwnFolder && LobbyVideo.Existing(t.Folder) != null,
            t.IsVpx && LoadingVideo.Own(t) != null,
            t.HasOwnFolder && WheelArt.Saved(t.Folder) != null,
            t.IsVpx && VrDmdFix.HasBackup(t.TablePath)
        );

    /// <summary>
    /// Reads every table again. For changes to the whole library (the table folders, a restore); a change to one
    /// table goes through <see cref="RefreshTable"/>. Sizes are counted only for tables that have none saved.
    /// </summary>
    internal void RefreshInstalled() => RefreshInstalled(countAllSizes: false);

    /// <summary>RESCAN: every table read again, and every table's size counted again.</summary>
    [RelayCommand]
    void Rescan() => RefreshInstalled(countAllSizes: true);

    void RefreshInstalled(bool countAllSizes)
    {
        if (App.IsLoadingSettings)
        {
            return;
        }

        ShowLibrary(ReadLibrary(), countAllSizes);
        _loaded.TrySetResult();
    }

    /// <summary>
    /// Reads these tables again after this app changed them (installed, removed, an add-on or ROM, played), instead
    /// of reading every table: their cards update, come or go. Pass the table before and after when its file moved
    /// (an update, a remix put back). A store's game has no files here to read, so it takes a full scan.
    /// </summary>
    internal void RefreshTable(params InstalledTable?[] tables)
    {
        if (App.IsLoadingSettings)
        {
            return;
        }

        var changed = tables.OfType<InstalledTable>().ToList();
        if (!IsLoaded || changed.Any(t => !t.EngineInfo.ManagesFiles))
        {
            // Before the first scan is in, it may have read this table's folder already: read them all.
            RefreshInstalled();
            return;
        }

        // Once each: an update's table before and after is usually the same folder.
        var found = TableInstaller.DistinctTables(
            changed.Select(TableInstaller.Rescan).OfType<InstalledTable>()
        );
        var cards = found.Select(ReadCard).ToList();
        _stats = PlayStats.Load();

        // Out go the cards of what was there; in go what's there now, keeping a card when it's the same table.
        var before = _allInstalled
            .Where(i => changed.Concat(found).Any(t => TableInstaller.SameTable(i.Table, t)))
            .ToList();
        var items = cards
            .Select(f =>
            {
                var item =
                    before.FirstOrDefault(i => TableInstaller.SameTable(i.Table, f.Table))
                    ?? new InstalledItem(f.Table, App);
                item.Rescanned(f.Table);
                ApplyCard(item, f);
                return item;
            })
            .ToList();
        _allInstalled =
        [
            .. _allInstalled
                .Except(before)
                .Concat(items)
                .OrderBy(i => i.Table.Manifest.GameName, StringComparer.OrdinalIgnoreCase),
        ];
        foreach (var gone in before.Except(items))
        {
            Sizes.Remove(gone.Table.TablePath);
        }

        ShowCollections(); // a new card's collection menu
        ShowInstalled();
        App.Couch?.Refresh();
        ShowSizes();
        _ = ReadScoresAsync(items);
        _ = CountSizesAsync(items, isRescan: false);
        StartLinking();
    }

    /// <summary>
    /// After the VR lobby or for couch mode: plays and favourites may have changed, the table folders haven't. A
    /// table played meanwhile is read again (its high scores, and VPX may have saved settings next to it).
    /// </summary>
    internal void RefreshStats()
    {
        if (!IsLoaded)
        {
            return; // the first scan reads them
        }

        var was = _stats;
        _stats = PlayStats.Load();
        var played = _allInstalled
            .Where(i =>
                was.LastPlayedOf(i.Table.TablePath) != _stats.LastPlayedOf(i.Table.TablePath)
            )
            .Select(i => i.Table)
            .ToArray();
        foreach (var item in _allInstalled)
        {
            item.ApplyStats(_stats);
        }

        if (played.Length > 0)
        {
            RefreshTable(played);
        }
        else
        {
            FilterInstalled(); // the orders by plays, and the collection counts
            App.Couch?.Refresh();
        }
    }

    /// <summary>The UI half of a rescan: the cards for what <see cref="ReadLibrary"/> found.</summary>
    void ShowLibrary(List<CardFiles> found, bool countAllSizes = false)
    {
        _scanGeneration++;
        // Re-read stats every time: the VR lobby and its launcher write them too.
        _stats = PlayStats.Load();
        // Tables found again keep their item (and so their card): a rescan runs after every table you play, install
        // or fix, and building 300 cards afresh each time is what made a big library slow.
        var before = new Dictionary<string, InstalledItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var old in _allInstalled)
        {
            before.TryAdd(old.Table.TablePath, old);
        }
        var cards = found
            .Select(f =>
            {
                if (before.Remove(f.Table.TablePath, out var kept))
                {
                    kept.Rescanned(f.Table);
                    return (Item: kept, Files: f);
                }
                return (Item: new InstalledItem(f.Table, App), Files: f);
            })
            .ToList();
        _allInstalled = cards.Select(c => c.Item).ToList();
        IsLoaded = true;
        LoadCollections();
        _ = EnsurePinemhiListAsync();
        foreach (var (item, files) in cards)
        {
            ApplyCard(item, files);
        }
        ShowInstalled();
        App.Couch?.Refresh(); // not built yet while this one loads

        // Sizes as saved, but tables gone are dropped. Counted: every table on RESCAN, else the ones without a size.
        var paths = _allInstalled
            .Select(i => i.Table.TablePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in Sizes.Keys.Where(p => !paths.Contains(p)).ToList())
        {
            Sizes.Remove(gone);
        }
        ShowSizes();
        _ = ReadScoresAsync(_allInstalled);
        var toCount = countAllSizes
            ? _allInstalled
            : _allInstalled.Where(i => !Sizes.ContainsKey(i.Table.TablePath)).ToList();
        _ = CountSizesAsync(toCount, isRescan: countAllSizes);
        StartLinking();
    }

    /// <summary>What a scan read for one card, onto the card.</summary>
    void ApplyCard(InstalledItem item, CardFiles files)
    {
        item.ApplyStats(_stats);
        item.IsBusy = App.Status.IsBusy(item.Table.TablePath); // keep a running fetch's button greyed after a rescan
        (item.UserCard, item.UserPlayfield, item.UserBackglass, item.UserWheel) = files.Artwork;
        item.Compact = IsCompactCards;
        item.RefreshPinemhi(Settings);
        App.Addons.RefreshAddonState(item, files.Addons);
        if (item.Table.IsVpx)
        {
            item.LobbyGenericCabinet = Settings.IsGenericCabinetTable(item.Table.TablePath);
            item.TableScale = files.Scale;
            item.TableVrHeight = files.VrHeight;
            item.HasAttractAudio = files.AttractAudio;
            item.HasLobbyVideo = files.LobbyVideoFile;
            item.HasLoadingVideo = files.LoadingVideoFile;
            item.HasWheelArt = files.WheelArtFile;
            item.HasDmdFix = files.DmdFix;
            item.FixPromptsOff = !Settings.OfferTableFixes;
            item.DmdFixDeclined = Settings.DmdFixDeclined.Contains(
                item.Table.TablePath,
                StringComparer.OrdinalIgnoreCase
            );
            item.AttractAudioSources = App.Media.AttractAudioSourcesFor(item.Table);
            item.WheelArtSources = App.Media.WheelArtSourcesFor(item.Table);
        }
    }

    /// <summary>The last scan's automatic game linking: AUTO-LINK waits for it, so the two don't both write vrtm.json.</summary>
    Task _gameLinking = Task.CompletedTask;

    /// <summary>Links after any pass still running, so two don't write the same vrtm.json.</summary>
    internal void StartLinking() => _gameLinking = LinkAfterAsync(_gameLinking);

    async Task LinkAfterAsync(Task previous)
    {
        await Task.WhenAny(previous); // however it ended; a failure is still reported as unobserved
        await LinkImportedTablesAsync();
    }

    /// <summary>
    /// Imported or older tables may have no catalog entry, so no picture, backglass, add-ons or rules: link the
    /// ones that can be matched surely (CatalogLink), once per table. Needs the catalog loaded.
    /// </summary>
    internal async Task LinkImportedTablesAsync()
    {
        if (App.Catalog.AllGames.Count == 0 || App.Catalog.IsAwaitingNewCatalog)
        {
            return;
        }

        var games = App.Catalog.AllGames;
        var tables = _allInstalled.Select(i => i.Table).ToList();
        var linked = await Task.Run(() =>
        {
            var changed = new List<InstalledTable>();
            foreach (var t in tables)
            {
                try
                {
                    if (CatalogLink.TryLink(t, games))
                    {
                        TableInstaller.SaveManifest(t);
                        if (t.Manifest.GameId != "")
                        {
                            changed.Add(t);
                        }
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Read-only folder or the file's in use: try again next time.
                }
            }
            return changed;
        });
        if (linked.Count == 0)
        {
            return;
        }

        ShowInstalled(); // add-ons, rules and the type / theme filters now know the game
    }

    public string[] InstalledEngines { get; } =
    ["All engines", "VPX", "Future Pinball", "Pinball FX", "Pinball M"];
    public string[] InstalledSorts { get; } = ["A–Z", "Recently installed", "Largest first"];

    [ObservableProperty]
    public partial string InstalledSearch { get; set; } = "";

    [ObservableProperty]
    public partial string InstalledEngine { get; set; } = "All engines";

    [ObservableProperty]
    public partial string InstalledSort { get; set; } = "A–Z";

    partial void OnInstalledSearchChanged(string value) => InstalledFilterChanged(value);

    [RelayCommand]
    void ClearInstalledSearch() => InstalledSearch = "";

    partial void OnInstalledEngineChanged(string value) => InstalledFilterChanged(value);

    partial void OnInstalledSortChanged(string value) => FilterInstalled();

    bool MatchesInstalledEngine(InstalledItem i) =>
        InstalledEngine switch
        {
            "VPX" => i.Table.Manifest.Engine == TableManifest.Vpx,
            "Future Pinball" => i.Table.Manifest.Engine == TableManifest.FuturePinball,
            "Pinball FX" => i.Table.Manifest.Engine == TableManifest.PinballFx,
            "Pinball M" => i.Table.Manifest.Engine == TableManifest.PinballM,
            _ => true,
        };

    /// <summary>Fills the My Tables grid from the scan, and refreshes what each table has waiting (updates, add-ons, rules).</summary>
    internal void ShowInstalled()
    {
        foreach (var item in _allInstalled)
        {
            item.PictureChanged(); // the catalog may have loaded or changed since the card was made
        }
        FilterInstalled();
        ApplyTableUpdates();
    }

    /// <summary>
    /// Makes the grid's list match <paramref name="shown"/> with as few changes as it takes: a card leaves only when its
    /// table does, so narrowing a search or a rescan doesn't rebuild the cards that stay.
    /// </summary>
    void SyncInstalled(List<InstalledItem> shown)
    {
        if (Installed.SequenceEqual(shown))
        {
            return;
        }

        var keep = shown.ToHashSet();
        for (var i = Installed.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(Installed[i]))
            {
                Installed.RemoveAt(i);
            }
        }
        for (var i = 0; i < shown.Count; i++)
        {
            if (i < Installed.Count && Installed[i] == shown[i])
            {
                continue;
            }

            var at = Installed.IndexOf(shown[i]);
            if (at > i)
            {
                Installed.Move(at, i);
            }
            else
            {
                Installed.Insert(i, shown[i]);
            }
        }
    }

    /// <summary>
    /// Fills the My Tables grid using the chosen search, filters and order. Typing in the search box runs this on
    /// every keystroke, so it leaves the update check alone, and the cards alone when the list hasn't changed.
    /// </summary>
    void FilterInstalled()
    {
        // Before the first scan there's nothing to filter, and counting an empty library would drop the saved
        // Collection choice.
        if (!IsLoaded)
        {
            return;
        }

        UpdateInstalledChoices();
        CountCollections();
        HasInstalledFilters =
            InstalledMakerFilter != TableFilters.AnyMaker
            || InstalledEraFilter != TableFilters.AnyEra
            || InstalledTypeFilter != TableFilters.AnyType
            || InstalledThemeFilter != TableFilters.AnyTheme
            || IsCollectionChosen;
        var search = TableSearch.Parse(InstalledSearch);
        var scores = new Dictionary<InstalledItem, double>();
        var pool = _allInstalled
            .Where(MatchesInstalledEngine)
            .Where(MatchesInstalledFilters)
            .Where(MatchesInstalledCollection)
            .Where(i => search == null || (scores[i] = search.Score(SearchEntryOf(i))) > 0)
            .ToList();
        IEnumerable<InstalledItem> q = InstalledFilter switch
        {
            "Favourites" when search != null => pool.Where(i => i.IsFavourite)
                .OrderByDescending(i => scores[i]),
            "Favourites" => pool.Where(i => i.IsFavourite)
                .OrderBy(i => LetterRails.SortKey(i.Title), StringComparer.OrdinalIgnoreCase),
            UpdatesFilter => pool.Where(i => i.HasUpdate)
                .OrderBy(i => LetterRails.SortKey(i.Title), StringComparer.OrdinalIgnoreCase),
            NotTrackedFilter => pool.Where(i => i.IsUpdateTrackingOff)
                .OrderBy(i => LetterRails.SortKey(i.Title), StringComparer.OrdinalIgnoreCase),
            LinkedFilter => pool.Where(i => i.Table.Manifest.TableFileId != "")
                .OrderBy(i => LetterRails.SortKey(i.Title), StringComparer.OrdinalIgnoreCase),
            UnlinkedFilter => pool.Where(IsUnlinked)
                .OrderBy(i => LetterRails.SortKey(i.Title), StringComparer.OrdinalIgnoreCase),
            "Most played" => pool.Where(i => i.Plays > 0)
                .OrderByDescending(i => i.Plays)
                .ThenByDescending(i => i.LastPlayed),
            "Recently played" => pool.Where(i => i.LastPlayed != null)
                .OrderByDescending(i => i.LastPlayed),
            _ => InstalledSort switch
            {
                "Recently installed" => pool.OrderByDescending(i => i.Table.Manifest.InstalledAt),
                "Largest first" => pool.OrderByDescending(i => i.SizeBytes),
                // Searching: best matches first.
                _ when search != null => pool.OrderByDescending(i => scores[i])
                    .ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase),
                _ => pool.OrderBy(
                    i => LetterRails.SortKey(i.Title),
                    StringComparer.OrdinalIgnoreCase
                ),
            },
        };
        var shown = q.ToList();
        SyncInstalled(shown);
        UpdateInstalledLetters(
            search == null
                && InstalledFilter switch
                {
                    "Favourites"
                    or UpdatesFilter
                    or NotTrackedFilter
                    or LinkedFilter
                    or UnlinkedFilter => true,
                    "Most played" or "Recently played" => false,
                    _ => InstalledSort == InstalledSorts[0],
                }
        );

        InstalledTotal = _allInstalled.Count;
        IsInstalledNarrowed = shown.Count != _allInstalled.Count;
        InstalledShownText =
            IsInstalledNarrowed ? $"{shown.Count} of {_allInstalled.Count} tables"
            : _allInstalled.Count == 1 ? "1 table"
            : $"{_allInstalled.Count} tables";
        InstalledEmptyText =
            Installed.Count > 0 || _allInstalled.Count == 0 ? ""
            : !_allInstalled.Any(MatchesInstalledCollection)
                ? InstalledCollectionChoice switch
                {
                    { IsSmart: true } c =>
                        $"Nothing in “{c.Name}” right now. It fills itself as your tables and plays change.",
                    { } c =>
                        $"Nothing in “{c.Name}” yet. Add tables from a card's ⋯ menu → Collections.",
                    _ => "",
                }
            : search != null || HasInstalledFilters || InstalledEngine != InstalledEngines[0]
                ? "No installed tables match the search and filters."
            : InstalledFilter switch
            {
                "Favourites" =>
                    "No favourites yet. Tap the ☆ on a table (or press the right grip on it in the VR lobby).",
                UpdatesFilter when App.Catalog.AllGames.Count == 0 =>
                    "Updates are checked once the catalog has loaded.",
                UpdatesFilter => "No tracked table has a newer version.",
                NotTrackedFilter => "Every catalog-linked table has update tracking turned on.",
                LinkedFilter => "No table is linked to a catalog version yet.",
                UnlinkedFilter =>
                    "Every table is linked to its catalog version, so all of them are checked for updates.",
                _ =>
                    "Nothing played yet. Your plays from here and from the VR lobby show up in this list.",
            };
        OnPropertyChanged(nameof(CanSaveSmart)); // follows the search and every filter
    }

    [RelayCommand]
    void ToggleFavourite(InstalledItem item)
    {
        var on = !item.IsFavourite;
        try
        {
            _stats = PlayStats.Mutate(st => st.SetFavourite(item.Table.TablePath, on));
        }
        catch (Exception e)
        {
            App.Status.Text = "Couldn't save the favourite: " + e.Message;
            return;
        }
        item.ApplyStats(_stats);
        CountCollections(); // Forgotten favourites, and saved ones that keep to favourites
        if (InstalledFilter != "Most played" && InstalledFilter != "Recently played")
        {
            FilterInstalled();
        }
    }

    [RelayCommand]
    void ToggleTableUpdateTracking(InstalledItem item)
    {
        if (item.IsBusy)
        {
            return;
        }

        var trackUpdates = item.Table.Manifest.TrackUpdates;
        item.Table.Manifest.TrackUpdates = !trackUpdates;
        try
        {
            TableInstaller.SaveManifest(item.Table);
        }
        catch (Exception e)
        {
            item.Table.Manifest.TrackUpdates = trackUpdates;
            App.Status.Text = "Couldn't save update tracking: " + e.Message;
            return;
        }

        item.UpdateTrackingChanged();
        ApplyTableUpdates();
    }

    [RelayCommand]
    void SetVrBackglass(VrBackglassChoice choice)
    {
        var item = choice.Item;
        if (item.IsBusy)
        {
            return;
        }

        var before = item.Table.Manifest.VrBackglass;
        item.Table.Manifest.VrBackglass = choice.Add;
        try
        {
            TableInstaller.SaveManifest(item.Table);
        }
        catch (Exception e)
        {
            item.Table.Manifest.VrBackglass = before;
            App.Status.Text = "Couldn't save the VR backglass choice: " + e.Message;
            return;
        }

        item.VrBackglassChanged();
    }

    [RelayCommand]
    void OpenTableFolder(InstalledItem item) => Ui.OpenExternal(item.Table.Folder);

    [RelayCommand]
    void OpenWithVisualPinball(InstalledItem item)
    {
        if (!item.Table.IsVpx)
        {
            return;
        }

        if (!File.Exists(item.Table.TablePath))
        {
            App.Status.Text =
                $"Couldn't open {item.Title} in Visual Pinball: the table file is missing.";
            return;
        }

        try
        {
            var exe = VpxSetup.FindExe(Settings);
            if (exe is null)
            {
                App.Status.Text =
                    "Couldn't open the table in Visual Pinball: it's not installed yet (Setup tab).";
                return;
            }

            var start = new ProcessStartInfo(exe)
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = false,
            };
            start.ArgumentList.Add("-edit");
            start.ArgumentList.Add(item.Table.TablePath);
            using var process =
                Process.Start(start)
                ?? throw new InvalidOperationException(
                    "Windows didn't start the Visual Pinball process."
                );
        }
        catch (Exception e)
        {
            App.Status.Text = $"Couldn't open {item.Title} in Visual Pinball: " + e.Message;
        }
    }

    /// <summary>
    /// ⋯ → Rename…: the name shown in My Tables and the VR lobby. It's kept in the table's vrtm.json; the catalog
    /// link (GameId), collections, play history and pictures don't go by the name, so they all stay.
    /// </summary>
    [RelayCommand]
    async Task RenameTable(InstalledItem item)
    {
        if (!item.CanRename)
        {
            return;
        }

        var shown = item.Table.Manifest;
        var message =
            shown.OriginalName != null && shown.OriginalName != shown.GameName
                ? $"A new name for “{shown.GameName}”. Leave it blank to go back to “{shown.OriginalName}”."
                : $"A new name for “{shown.GameName}”.";
        if (await Ui.AskTextAsync("Rename", message, shown.GameName, "RENAME") is not { } typed)
        {
            return;
        }

        // An update, add-on or ROM job on this table rewrites its vrtm.json from what it read at the start, which
        // would undo the new name: wait for it. A rescan may also have replaced the table while the box was open,
        // so everything below reads the current one.
        var table = item.Table;
        if (!App.Status.TryBeginBusy(table.TablePath))
        {
            App.Status.Text = $"“{table.Manifest.GameName}” is busy. Rename it once that's done.";
            return;
        }

        var old = table.Manifest.GameName;
        try
        {
            if (!item.CanRename || !TableInstaller.Rename(table, typed))
            {
                return;
            }
        }
        catch (Exception e)
        {
            App.Status.Text = $"Couldn't rename “{old}”: {e.Message}";
            return;
        }
        finally
        {
            App.Status.EndBusy(table.TablePath);
        }

        item.NameChanged();
        FilterInstalled(); // A–Z order and search go by the name
        App.Status.Text =
            table.Manifest.OriginalName == null
                ? $"“{old}” is back to “{table.Manifest.GameName}”."
                : $"Renamed “{old}” to “{table.Manifest.GameName}”.";
    }

    [RelayCommand]
    async Task RemoveAsync(InstalledItem item)
    {
        // A ROM fetch, update, add-on or recording for this table would write into the folder as it goes.
        var busyText =
            $"{item.Title} has a job running (see Downloads): wait for it, or cancel it, then remove the table.";
        if (App.Status.IsBusy(item.Table.TablePath))
        {
            App.Status.Text = busyText;
            return;
        }

        var what = TableInstaller.RemovesFolder(item.Table)
            ? $"the folder\n{item.Table.Folder}"
            : $"\n{item.Table.TablePath}";
        if (!await Ui.ConfirmAsync("Remove table", $"Delete {item.Title}?\n\nThis removes {what}"))
        {
            return;
        }

        if (App.Status.IsBusy(item.Table.TablePath))
        {
            App.Status.Text = busyText; // one started while you were asked
            return;
        }

        try
        {
            TableInstaller.Remove(item.Table);
            RefreshTable(item.Table);
            App.Catalog.ApplyFilter();
        }
        catch (Exception e)
        {
            App.Status.Text = "Couldn't remove: " + e.Message;
        }
    }

    /// <summary>Reinstalls a table whose install was cut off (INCOMPLETE on My Tables).</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    async Task ReinstallAsync(InstalledItem item)
    {
        var marker = item.Table.IncompleteInstall;
        var gameId = marker?.GameId ?? item.Table.Manifest.GameId;
        var fileId = marker?.TableFileId ?? item.Table.Manifest.TableFileId;
        var game = App.Catalog.AllGames.FirstOrDefault(g => g.Id == gameId);
        var tf = game?.TableFiles?.FirstOrDefault(f => f.Id == fileId);
        if (game == null || tf == null)
        {
            App.Status.Text =
                $"Couldn't find {item.Title} in the catalog to reinstall it. Remove it and install it again from Get Tables.";
            return;
        }
        // An interrupted update still has the old table file; replace it like a normal update.
        var replacing = File.Exists(item.Table.TablePath) ? item.Table : null;
        if (replacing != null)
        {
            await App.Catalog.InstallAsync(game, tf, replacing);
            return;
        }
        // Cut off before the table file arrived: nothing to replace, but still mark this card busy.
        if (!App.Status.TryBeginBusy(item.Table.TablePath))
        {
            return;
        }

        try
        {
            await App.Catalog.InstallAsync(game, tf);
        }
        finally
        {
            App.Status.EndBusy(item.Table.TablePath);
        }
    }

    [RelayCommand]
    void OpenRomFolder(InstalledItem item) =>
        App.OpenFolder(Path.Combine(item.Table.Folder, "pinmame", "roms"));

    [RelayCommand]
    void OpenNvramFolder(InstalledItem item) =>
        App.OpenFolder(Path.Combine(item.Table.Folder, "pinmame", "nvram"));

    [RelayCommand]
    void OpenTableIni(InstalledItem item)
    {
        var ini = VpxGraphics.TableIniPath(item.Table.TablePath);
        if (!File.Exists(ini))
        {
            try
            {
                File.WriteAllText(
                    ini,
                    "; Settings for this table only. They override VPX's own settings.\r\n"
                );
            }
            catch (Exception e)
            {
                App.Status.Text = $"Couldn't make {item.Title}'s settings file: " + e.Message;
                return;
            }
        }

        Ui.OpenExternal(ini);
    }

    [RelayCommand]
    void ClearTableCache(InstalledItem item)
    {
        var dir = Path.Combine(item.Table.Folder, "cache");
        var freed = Directory.Exists(dir) ? DiskUsage.SizeOf(dir) : 0;
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
        catch (Exception e)
        {
            App.Status.Text = "Couldn't clear the cache (is the table running?): " + e.Message;
            return;
        }
        App.Status.Text =
            $"Cleared {item.Title}'s texture cache ({DiskUsage.Format(freed)}). Its next start rebuilds it.";
        _ = CountSizesAsync([item], isRescan: false);
    }

    /// <summary>A PINemHi setting changed: the badges and menus say so.</summary>
    internal void RefreshPinemhi()
    {
        RefreshPinemhiBadges();
        _ = EnsurePinemhiListAsync();
    }

    void RefreshPinemhiBadges()
    {
        foreach (var item in _allInstalled)
        {
            item.RefreshPinemhi(Settings);
        }
    }

    /// <summary>
    /// The site's list of games that have code for a table without a ROM: one request, when it's a week old. The
    /// badges that depend on it are refreshed once it's in.
    /// </summary>
    async Task EnsurePinemhiListAsync()
    {
        if (!Settings.PinemhiEnabled)
        {
            return;
        }

        bool fetched;
        try
        {
            fetched = await PinemhiRomless.EnsureListAsync();
        }
        catch (Exception e)
            when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            return; // the badges wait for the next time
        }

        // Only a new list changes any badge; refreshing for a fresh one would ask again and loop.
        if (fetched)
        {
            RefreshPinemhiBadges();
        }
    }

    // ---- Disk use on the cards ---------------------------------------------------------------

    [ObservableProperty]
    public partial string InstalledSizeText { get; set; } = "";

    /// <summary>Each table's disk use by table file (see <see cref="TableSizes"/>), saved between starts.</summary>
    Dictionary<string, long> Sizes => _savedSizes ??= TableSizes.Load();

    // Read with the startup scan, off the UI thread; read here if a scan needs them first.
    Dictionary<string, long>? _savedSizes;

    Task _saving = Task.CompletedTask;

    /// <summary>Goes up with each RESCAN, which stops the counts started before it: it counts every table again.</summary>
    int _rescans;

    /// <summary>Numbers each count, and which count last started on a table: only that one's size is kept.</summary>
    int _counts;
    readonly Dictionary<string, int> _countFor = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The saved sizes onto the cards, and the total.</summary>
    void ShowSizes()
    {
        foreach (var item in _allInstalled)
        {
            item.SizeBytes = Sizes.GetValueOrDefault(item.Table.TablePath);
        }
        InstalledSizeText = DiskUsage.Format(_allInstalled.Sum(i => i.SizeBytes));
        if (InstalledSort == "Largest first")
        {
            FilterInstalled();
        }
    }

    /// <summary>
    /// Counts these tables' sizes and saves them. That's going through every file in each table's folder, so it runs
    /// at background disk priority: on a hard disk it would slow everything else down. The cards show the sizes every
    /// couple of seconds as they come in. A table counted again meanwhile keeps the newer count, and a table removed
    /// meanwhile gets no size back.
    /// </summary>
    async Task CountSizesAsync(IReadOnlyList<InstalledItem> items, bool isRescan)
    {
        var gen = isRescan ? ++_rescans : _rescans;
        var tables = items.Select(i => i.Table).Where(t => t.EngineInfo.ManagesFiles).ToList();
        if (tables.Count == 0)
        {
            return;
        }

        var count = ++_counts;
        foreach (var t in tables)
        {
            _countFor[t.TablePath] = count;
        }
        var batch = new Progress<List<(string Path, long Size)>>(counted =>
        {
            var listed = _allInstalled
                .Select(i => i.Table.TablePath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, size) in counted)
            {
                if (listed.Contains(path) && _countFor.GetValueOrDefault(path) == count)
                {
                    Sizes[path] = size;
                }
            }
            ShowSizes();
            var copy = new Dictionary<string, long>(Sizes, StringComparer.OrdinalIgnoreCase);
            _saving = _saving.ContinueWith(_ => TableSizes.Save(copy), TaskScheduler.Default); // in order
        });
        IProgress<List<(string Path, long Size)>> report = batch;
        await BackgroundIo.Run(() =>
        {
            var counted = new List<(string, long)>();
            var since = Environment.TickCount64;
            foreach (var t in tables)
            {
                if (Volatile.Read(ref _rescans) != gen)
                {
                    break; // RESCAN counts them all again
                }

                counted.Add((t.TablePath, DiskUsage.SizeOf(t, Settings)));
                if (Environment.TickCount64 - since >= 2000)
                {
                    report.Report(counted);
                    counted = [];
                    since = Environment.TickCount64;
                }
            }
            if (counted.Count > 0)
            {
                report.Report(counted);
            }
            return 0;
        });
    }

    /// <summary>Reads these tables' high scores in the background, for their cards.</summary>
    async Task ReadScoresAsync(IReadOnlyList<InstalledItem> items)
    {
        var vpx = items.Where(i => i.Table.IsVpx).ToList();
        var scores = await Task.Run(() =>
            vpx.Select(i => Lobby.LobbyText.HighScoreLines(HighScores.Read(i.Table))).ToList()
        );
        for (var i = 0; i < vpx.Count; i++)
        {
            vpx[i].TopScore = scores[i].FirstOrDefault() ?? "";
            vpx[i].MoreScores = scores[i].Count > 1 ? scores[i][1].Replace("  ·  ", "\n") : "";
        }
    }

    /// <summary>A desktop table has closed: its high scores and size may have changed.</summary>
    internal void TablePlayed(InstalledItem item)
    {
        _ = ReadScoresAsync([item]);
        _ = CountSizesAsync([item], isRescan: false);
    }

    /// <summary>Downloads the NVRAM maps the first time (and monthly), then shows the scores they unlock.</summary>
    internal async Task RefreshHighScoreMapsAsync()
    {
        var hadMaps = Directory.Exists(HighScores.MapsDir);
        if (await HighScores.EnsureMapsAsync(CancellationToken.None) && !hadMaps)
        {
            await ReadScoresAsync(_allInstalled);
        }
    }
}
