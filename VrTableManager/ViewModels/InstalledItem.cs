using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

public sealed partial class InstalledItem : ObservableObject
{
    public InstalledItem(InstalledTable table, MainViewModel? owner = null)
    {
        Table = table;
        Owner = owner;
        VrBackglassChoices =
        [
            new(
                this,
                "Automatic (off for VR tables)",
                null,
                "Adds it for desktop and cabinet tables, and leaves it off for tables tagged VR or Hybrid, which usually have a backbox built in. Setup can turn this off, and then VPX's own Add Backglass setting decides."
            ),
            new(
                this,
                "On",
                true,
                "Always adds it. For a table with no backbox in the headset, so you see no backglass, and on many older tables no scores. VPX places it low over the playfield."
            ),
            new(
                this,
                "Off",
                false,
                "Never adds it. For a table that already has a backbox or DMD the extra panel gets in front of."
            ),
        ];
        ScaleChoices =
        [
            new(this, "Same as all tables", null),
            .. new[] { 0.6, 0.7, 0.8, 0.9, 1.1, 1.2, 1.3 }.Select(s => new TableScaleChoice(
                this,
                $"{s * 100:0}%",
                s
            )),
        ];
        Pup = new AddonSlot(this, AddonKind.Pup);
        Colour = new AddonSlot(this, AddonKind.AltColor);
        Sound = new AddonSlot(this, AddonKind.AltSound);
        Backglass = new AddonSlot(this, AddonKind.Backglass);
    }

    public InstalledTable Table { get; private set; }

    /// <summary>
    /// A rescan found this table again: take its fresh details but keep this item, so its card (and its picture)
    /// stays as it is instead of every card in My Tables being thrown away and built again.
    /// </summary>
    public void Rescanned(InstalledTable table)
    {
        if (ReferenceEquals(table, Table))
        {
            return;
        }

        Table = table;
        OnPropertyChanged(string.Empty); // everything read from Table may have changed
    }

    /// <summary>For the card's menu: flyouts sit outside the window's visual tree, so they bind commands through this.</summary>
    public MainViewModel? Owner { get; }
    public bool IsVpx => Table.IsVpx;
    public bool CanTrackUpdates => CanRename && Table.Manifest.TableFileId != "";
    public bool IsUpdateTrackingOff =>
        Table.Manifest.TableFileId != "" && !Table.Manifest.TrackUpdates;
    public bool IsUnlinked => Table.Manifest.TableFileId == "" && Table.EngineInfo.ManagesFiles;
    public string UpdateTrackingMenuHeader =>
        Table.Manifest.TrackUpdates ? "Turn off update tracking" : "Turn on update tracking";

    public void UpdateTrackingChanged()
    {
        OnPropertyChanged(nameof(UpdateTrackingMenuHeader));
        OnPropertyChanged(nameof(IsUpdateTrackingOff));
    }

    /// <summary>A VPX table in its own folder: a lobby video is kept per folder, and loose .vpx files share one.</summary>
    public bool CanHaveLobbyVideo => Table.HasOwnFolder;

    /// <summary>MORE → Get all VR lobby media: the playfield video, loading video, attract audio and wheel in one go.</summary>
    public bool CanGetLobbyMedia => Table.HasOwnFolder;

    /// <summary>The VR lobby shows this table on the generic cabinet rather than the one built into its file.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(GenericCabinetMenuHeader))]
    public partial bool LobbyGenericCabinet { get; set; }

    public string GenericCabinetMenuHeader =>
        LobbyGenericCabinet
            ? "Use the table's VR cabinet in the VR lobby"
            : "Use the generic cabinet in the VR lobby";

    // ---- Disk use and per-table render scale ----

    [ObservableProperty, NotifyPropertyChangedFor(nameof(DiskInfo))]
    public partial long SizeBytes { get; set; }

    /// <summary>This table's own render scale (its .ini), or null for the global one.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DiskInfo), nameof(ScaleMenuHeader))]
    public partial double? TableScale { get; set; }
    public IReadOnlyList<TableScaleChoice> ScaleChoices { get; }
    public string ScaleMenuHeader =>
        TableScale is { } s
            ? $"Render scale: {s * 100:0}% (this table)"
            : "Render scale: same as all tables";

    public IReadOnlyList<VrBackglassChoice> VrBackglassChoices { get; }
    public string VrBackglassMenuHeader =>
        Table.Manifest.VrBackglass switch
        {
            true => "VR backglass: on",
            false => "VR backglass: off",
            null => "VR backglass: automatic",
        };

    public void VrBackglassChanged() => OnPropertyChanged(nameof(VrBackglassMenuHeader));

    /// <summary>The height this table keeps for itself in VR (cm, its .ini's TableZ), or null (VrFit.KeepTableHeight).</summary>
    [
        ObservableProperty,
        NotifyPropertyChangedFor(nameof(DiskInfo), nameof(HasVrHeight), nameof(VrHeightMenuHeader))
    ]
    public partial double? TableVrHeight { get; set; }
    public bool HasVrHeight => TableVrHeight != null;
    public string VrHeightMenuHeader =>
        TableVrHeight is { } h ? $"Clear its VR height ({VrHeightText(h)})" : "";

    static string VrHeightText(double cm) =>
        cm >= 0 ? $"{Math.Round(cm):0} cm higher" : $"{Math.Round(-cm):0} cm lower";

    /// <summary>"GRAND CHAMPION  ABC  1,234,567,890" from the table's NVRAM, or "" (no ROM, never played, no map).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHighScore))]
    public partial string TopScore { get; set; } = "";

    /// <summary>The rest of the table (ranks 1–4), for the tooltip.</summary>
    [ObservableProperty]
    public partial string MoreScores { get; set; } = "";
    public bool HasHighScore => TopScore != "";

    /// <summary>"1.2 GB · renders at 80%"</summary>
    public string DiskInfo =>
        string.Join(
            " · ",
            new[]
            {
                SizeBytes > 0 ? DiskUsage.Format(SizeBytes) : null,
                TableScale is { } s ? $"renders at {s * 100:0}%" : null,
                TableVrHeight is { } h ? $"sits {VrHeightText(h)} in VR" : null,
            }.Where(x => x != null)
        );
    public string Title => Table.Manifest.GameName;

    /// <summary>⋯ → Rename…: tables with a manifest of their own to keep the name in (see TableInstaller.CanRename).</summary>
    public bool CanRename => IsChecked && TableInstaller.CanRename(Table);

    /// <summary>
    /// False while the card shows what was saved last time and the table's folder hasn't been read yet: only Play
    /// works, as anything that changes files could undo what changed since.
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanRename), nameof(CanTrackUpdates))]
    public partial bool IsChecked { get; set; } = true;

    /// <summary>The picture the card had last time, shown until the catalog has loaded.</summary>
    public string? SavedPicture { get; set; }

    /// <summary>What was last read from the table's folder, to save for the next start.</summary>
    public CardFiles? Files { get; set; }

    /// <summary>The table was renamed in place (same Table): show the new name.</summary>
    public void NameChanged() => OnPropertyChanged(nameof(Title));

    /// <summary>The ⋯ menu's Collections submenu: one tick per collection, then New collection….</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CollectionChoice> CollectionChoices { get; set; } = [];

    /// <summary>
    /// The card picture: yours (<see cref="UserArtwork"/>) when you chose one, else the catalog's picture of the
    /// game, else the one saved with the table (usually its version's), else any version's. The game's is looked up
    /// rather than saved: the VR lobby puts the saved picture on a playfield. A VPU remix skips the game's, so it
    /// doesn't look like the original.
    /// </summary>
    public string? ImgUrl =>
        UserCard
        ?? (VpuRemix.IsRemix(Table.Manifest) ? null : NotBlank(CatalogEntry?.ImgUrl))
        ?? (CatalogEntry == null ? SavedPicture : null)
        ?? NotBlank(Table.Manifest.ImgUrl)
        ?? CatalogEntry
            ?.TableFiles?.Select(f => NotBlank(f.ImgUrl))
            .FirstOrDefault(url => url != null);
    public bool HasImage => !string.IsNullOrEmpty(ImgUrl);

    VpsGame? CatalogEntry => Owner?.Catalog.CatalogGame(Table.Manifest.GameId);

    static string? NotBlank(string? url) => string.IsNullOrWhiteSpace(url) ? null : url;

    /// <summary>The catalog loaded, or the table was matched to a game: the card's picture may be another now.</summary>
    public void PictureChanged()
    {
        OnPropertyChanged(nameof(ImgUrl));
        OnPropertyChanged(nameof(HasImage));
    }

    // Your own pictures (art keys, null = none); set by the view model.
    [
        ObservableProperty,
        NotifyPropertyChangedFor(nameof(ImgUrl), nameof(HasImage), nameof(HasUserArtwork))
    ]
    public partial string? UserCard { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUserArtwork))]
    public partial string? UserPlayfield { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUserArtwork))]
    public partial string? UserBackglass { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUserArtwork))]
    public partial string? UserWheel { get; set; }
    public bool HasUserArtwork =>
        UserCard != null || UserPlayfield != null || UserBackglass != null || UserWheel != null;

    /// <summary>⋯ → Fix table match…: the manifest now names another catalog game, so its name, picture and the rest change.</summary>
    public void Relinked()
    {
        RefreshUserArtwork();
        OnPropertyChanged(string.Empty);
    }

    public void RefreshUserArtwork()
    {
        UserCard = UserArtwork.Key(Table, UserArtwork.Kind.Card);
        UserPlayfield = UserArtwork.Key(Table, UserArtwork.Kind.Playfield);
        UserBackglass = UserArtwork.Key(Table, UserArtwork.Kind.Backglass);
        UserWheel = UserArtwork.Key(Table, UserArtwork.Kind.Wheel);
    }

    public string EngineBadge =>
        Table.Manifest.Engine switch
        {
            TableManifest.FuturePinball => "FUTURE PINBALL",
            TableManifest.PinballFx => "PINBALL FX",
            TableManifest.PinballM => "PINBALL M",
            _ => "VPX",
        };
    public bool CanPlayDesktop =>
        Engines.For(Table.Manifest.Engine).SupportsDesktopMode && !Table.IsIncomplete;
    public bool CanRemove => Engines.For(Table.Manifest.Engine).ManagesFiles;

    /// <summary>The page the table was installed from (the author's post), when it was a web page.</summary>
    public string? SourcePage =>
        Uri.TryCreate(Table.Manifest.SourceUrl, UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            ? u.ToString()
            : null;
    public bool HasSourcePage => SourcePage != null;

    /// <summary>"Open its page on VPUniverse": names the site, since only some of them take ratings.</summary>
    public string SourcePageMenuHeader => $"Open its page on {SiteName(SourcePage)}";

    static string SiteName(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u))
        {
            return "the web";
        }

        var host = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? u.Host[4..]
            : u.Host;
        return host.ToLowerInvariant() switch
        {
            "vpuniverse.com" => "VPUniverse",
            "vpforums.org" => "VPForums",
            "pinballnirvana.com" => "Pinball Nirvana",
            "github.com" => "GitHub",
            _ => host,
        };
    }

    public string Subtitle
    {
        get
        {
            var engine = Engines.For(Table.Manifest.Engine).DisplayName;
            var version = (InstalledVersion ?? Table.Manifest.Version) is { } v ? $" · v{v}" : "";
            return $"{engine}{version} · {Table.Manifest.VpxFile}";
        }
    }

    /// <summary>See <see cref="TableUpdates.InstalledVersion"/>. Null until checked against the catalog.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Subtitle))]
    public partial string? InstalledVersion { get; set; }

    /// <summary>Hover on the subtitle: the full path of the table file, to tell copies in different folders apart.</summary>
    public string TablePathTip => Table.TablePath;

    /// <summary>
    /// "ROM mm_109c": the ROM this table loads (the one in its pinmame\roms when VPS listed several), so versions
    /// of one game in different folders can be told apart. "" for tables without a ROM.
    /// </summary>
    public string RomInfo
    {
        get
        {
            var names = Table.Manifest.RomNames;
            if (!Table.IsVpx || names.Count == 0)
            {
                return "";
            }

            var rom = Table.LoadedRom ?? string.Join(" / ", names);
            var alias = Table.Manifest.RomAlias is { Length: > 0 } a ? $" (as {a})" : "";
            return $"ROM {rom}{alias}";
        }
    }
    public bool HasRomInfo => RomInfo != "";

    public string RomStatus =>
        Table.MissingRoms.Count switch
        {
            0 => Table.Manifest.RomNames.Count > 0 ? "ROM ready" : "",
            1 => $"Needs ROM {Table.MissingRoms[0]}.zip",
            _ => "Needs one of these ROMs: "
                + string.Join(", ", Table.MissingRoms.Select(r => r + ".zip")),
        };

    /// <summary>The catalog's download for the missing ROM (set by the view model), if it has one.</summary>
    [
        ObservableProperty,
        NotifyPropertyChangedFor(
            nameof(CanGetRom),
            nameof(CanGetAllRoms),
            nameof(RomUnavailable),
            nameof(RomUnavailableText)
        )
    ]
    public partial VpsFile? RomSource { get; set; }

    /// <summary>A Stern machine: Get ROM tries Stern's own free game code first (set by the view model).</summary>
    [
        ObservableProperty,
        NotifyPropertyChangedFor(
            nameof(CanGetRom),
            nameof(RomUnavailable),
            nameof(RomUnavailableText)
        )
    ]
    public partial bool HasSternSource { get; set; }

    /// <summary>Needs a ROM nobody we know of offers.</summary>
    public bool RomUnavailable => NeedsRom && RomSource == null && !HasSternSource;

    public string RomUnavailableText =>
        !RomUnavailable
            ? ""
            : $"The catalog has no download for {string.Join(" / ", Table.MissingRoms.Select(r => r + ".zip"))}. "
                + "Some ROMs (often modified ones ending in c, like …hc) are made by players rather than published. "
                + "Search VPUniverse for it, or use Add ROM if you have the file.";

    /// <summary>ROM missing and the catalog has a download for it.</summary>
    public bool CanGetRom => NeedsRom && (RomSource != null || HasSternSource);

    /// <summary>ROM present; offer to fetch every version from its ROM page (clones need their parent).</summary>
    /// <remarks>
    /// Once PinMAME has checked the set (<see cref="RomRequirements"/>), a complete set needs nothing
    /// more and a missing parent shows as Needs ROM, so this is only for tables it couldn't check.
    /// </remarks>
    public bool CanGetAllRoms =>
        !NeedsRom && RomSource != null && Table.Manifest.RomCheck < RomRequirements.Version;

    public bool NeedsRom => Table.MissingRoms.Count > 0;

    /// <summary>Where the catalog has attract audio for this table (set by the view model); empty when it has none.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanGetAttractAudio))]
    public partial IReadOnlyList<MediaPackAudio.Source> AttractAudioSources { get; set; } = [];

    public bool CanGetAttractAudio => Table.IsVpx && AttractAudioSources.Count > 0;

    partial void OnAttractAudioSourcesChanged(IReadOnlyList<MediaPackAudio.Source> value) =>
        HasMediaPack = value.Any(s => !s.IsDirect);

    /// <summary>A music\attract.* is in the table folder (the VR lobby plays it when the cabinet is selected).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AttractAudioMenuHeader))]
    public partial bool HasAttractAudio { get; set; }

    public string AttractAudioMenuHeader =>
        HasAttractAudio
            ? "Replace attract audio (from media pack)"
            : "Get attract audio for the VR lobby";

    /// <summary>The catalog has a media pack for this table (its playfield video is the lobby video's first choice).</summary>
    [
        ObservableProperty,
        NotifyPropertyChangedFor(nameof(LobbyVideoMenuHeader), nameof(CanGetLoadingVideo))
    ]
    public partial bool HasMediaPack { get; set; }

    /// <summary>A loading video can be kept in this table's own folder (VPX tables in a folder of their own).</summary>
    public bool CanHaveLoadingVideo => Table.HasOwnFolder;

    /// <summary>medias\loading-video is in the table folder (the VR lobby plays it while the table starts).</summary>
    [
        ObservableProperty,
        NotifyPropertyChangedFor(nameof(LoadingVideoMenuHeader), nameof(OwnLoadingVideoMenuHeader))
    ]
    public partial bool HasLoadingVideo { get; set; }

    public bool CanGetLoadingVideo => CanHaveLoadingVideo && HasMediaPack;

    public string LoadingVideoMenuHeader =>
        HasLoadingVideo
            ? "Replace loading video (media pack)"
            : "Get a loading video for the VR lobby (media pack)";

    public string OwnLoadingVideoMenuHeader =>
        HasLoadingVideo ? "Use my own loading video instead…" : "Use my own loading video…";

    /// <summary>Where the catalog has wheel art for this table: its wheel art downloads, then its media packs (set by the view model).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanGetWheelArt))]
    public partial IReadOnlyList<(
        MediaPackAudio.Source Source,
        bool WheelPack
    )> WheelArtSources { get; set; } = [];

    public bool CanGetWheelArt => Table.HasOwnFolder && WheelArtSources.Count > 0;

    /// <summary>A medias\(Wheel) picture is in the table folder (the VR lobby shows it over the cabinet).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WheelArtMenuHeader))]
    public partial bool HasWheelArt { get; set; }

    public string WheelArtMenuHeader =>
        HasWheelArt ? "Replace wheel art (from the catalog)" : "Get wheel art for the VR lobby";

    /// <summary>medias\lobby-video is in the table folder (the VR lobby plays it on the table's cabinet while it's in view).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LobbyVideoMenuHeader))]
    public partial bool HasLobbyVideo { get; set; }

    /// <summary>Cards smaller than Large: only Play and MORE show, everything else is in MORE's menu (set by the view model).</summary>
    [ObservableProperty]
    public partial bool Compact { get; set; }

    /// <summary>The table's PuP DMD was fixed for VPX 10.8.1 and its original is kept (<see cref="VrDmdFix"/>).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApplyDmdFix))]
    public partial bool HasDmdFix { get; set; }

    /// <summary>The user undid the fix or said not to ask: the prompt is off, so MORE offers the fix instead.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApplyDmdFix))]
    public partial bool DmdFixDeclined { get; set; }

    /// <summary>The fix prompt is turned off in Setup, so MORE offers the fix for any VPX table.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApplyDmdFix))]
    public partial bool FixPromptsOff { get; set; }

    public bool CanApplyDmdFix => (DmdFixDeclined || FixPromptsOff) && !HasDmdFix;

    /// <summary>MORE → VPU Remixes: the catalog's remixes of this table (set by the view model once the catalog is in).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRemixChoices))]
    public partial IReadOnlyList<RemixChoice> RemixChoices { get; set; } = [];

    public bool HasRemixChoices => RemixChoices.Count > 0;

    /// <summary>A VPU Remix put in place of this table's original, which is kept beside it.</summary>
    public bool IsRemixInPlace => Table.Manifest.RemixOriginal != null;

    public string RevertRemixHeader =>
        Table.Manifest.RemixOriginal?.Manifest is { } o
            ? $"Put the original back ({o.GameName}"
                + (
                    string.IsNullOrWhiteSpace(o.Version)
                        ? ")"
                        : $" v{o.Version.Trim().TrimStart('v', 'V')})"
                )
            : "";

    public string LobbyVideoMenuHeader =>
        (HasLobbyVideo ? "Replace lobby video" : "Get a playfield video for the VR lobby")
        + (HasMediaPack ? " (media pack)" : " (record in VPX)");

    // ---- Add-ons: PuP pack, DMD colours, AltSound (each in its own folder of the table folder) ----

    public AddonSlot Pup { get; }
    public AddonSlot Colour { get; }
    public AddonSlot Sound { get; }
    public AddonSlot Backglass { get; }

    // Made once: a new list on every read would rebuild each card's add-on buttons whenever a rescan refreshes it.
    public IReadOnlyList<AddonSlot> Addons => field ??= [Pup, Colour, Sound, Backglass];

    /// <summary>Where to read the rules (set by the view model): The Pinball Primer, then instruction cards.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRules))]
    public partial IReadOnlyList<RuleChoice> Rules { get; set; } = [];

    public bool HasRules => Rules.Count > 0;

    /// <summary>Its install was cut off (app closed mid-copy): offer Reinstall instead of Play.</summary>
    public bool IsIncomplete => Table.IsIncomplete;

    /// <summary>A ROM fetch, update or reinstall for this table is running: its buttons are disabled.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }
    public bool CanPlay => !IsIncomplete;

    // ---- Favourites and play history (shared with the VR lobby through PlayStats) ----

    [ObservableProperty]
    public partial bool IsFavourite { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlayInfo))]
    public partial int Plays { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlayInfo))]
    public partial DateTime? LastPlayed { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlayInfo))]
    public partial double MinutesPlayed { get; set; }

    public void ApplyStats(PlayStats stats)
    {
        IsFavourite = stats.IsFavourite(Table.TablePath);
        Plays = stats.PlaysOf(Table.TablePath);
        LastPlayed = stats.LastPlayedOf(Table.TablePath);
        MinutesPlayed = stats.MinutesOf(Table.TablePath);
    }

    /// <summary>"Played 12× · 3 h 20 m · 2 days ago"</summary>
    public string PlayInfo
    {
        get
        {
            if (Plays == 0)
            {
                return LastPlayed is { } picked ? $"Picked {Ago(picked)}" : "Not played yet";
            }

            var parts = new List<string> { Plays == 1 ? "Played once" : $"Played {Plays}×" };
            if (MinutesPlayed >= 1)
            {
                parts.Add(
                    MinutesPlayed >= 60
                        ? $"{(int)(MinutesPlayed / 60)} h {(int)(MinutesPlayed % 60)} m"
                        : $"{(int)MinutesPlayed} m"
                );
            }

            if (LastPlayed is { } last)
            {
                parts.Add(Ago(last));
            }

            return string.Join(" · ", parts);
        }
    }

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 2 ? "just now"
            : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago"
            : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago"
            : d.TotalDays < 2 ? "yesterday"
            : d.TotalDays < 30 ? $"{(int)d.TotalDays} days ago"
            : t.ToString("d MMM yyyy");
    }

    /// <summary>Set by the view model when VPS lists a newer version of this table.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUpdate), nameof(UpdateLabel))]
    public partial TableUpdate? Update { get; set; }

    public bool HasUpdate => Update != null;
    public string UpdateLabel => Update is { } u ? $"New version: {u.Label}" : "";
}

/// <summary>A rules page in a table card's RULES menu.</summary>
public sealed record RuleChoice(InstalledItem Item, string Label, string Url);
