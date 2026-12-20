using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.Lobby;

/// <summary>
/// Which pictures and sounds the VR lobby's cabinets use. Pure lookups (no Godot), so they're
/// tested with plain dotnet.
/// </summary>
public static class LobbyArt
{
    /// <summary>The game's backglass: the first backglass file with a picture, else the game's own image (also a backglass on VPS).</summary>
    public static string? BackglassUrl(VpsGame g) =>
        // A "FullDMD" listing's picture is mostly a photo of a backbox front, its display cut off along the bottom
        // (White Water's), so any other listing's picture comes first.
        g.B2sFiles?.Where(f => !string.IsNullOrWhiteSpace(f.ImgUrl))
            .OrderBy(f => f.Features?.Contains("FullDMD") == true)
            .Select(f => f.ImgUrl)
            .FirstOrDefault()
        ?? (string.IsNullOrWhiteSpace(g.ImgUrl) ? null : g.ImgUrl);

    /// <summary>VPS game id → backglass picture url, for every game that has one.</summary>
    public static Dictionary<string, string> BackglassIndex(IEnumerable<VpsGame> games)
    {
        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var g in games)
        {
            if (!string.IsNullOrEmpty(g.Id) && BackglassUrl(g) is { } url)
            {
                index.TryAdd(g.Id, url);
            }
        }

        return index;
    }

    static bool IsStoreGame(LobbyTable t) => !Engines.For(t.Engine).ManagesFiles;

    /// <summary>
    /// Picture for the cabinet's playfield: the table's own image (VPS table shots are portrait).
    /// Store games (Pinball FX / M) only have a landscape store header, which goes on the backglass instead.
    /// </summary>
    public static string? PlayfieldUrl(LobbyTable t) =>
        IsStoreGame(t) || string.IsNullOrWhiteSpace(t.ImgUrl) ? null : t.ImgUrl;

    /// <summary>Art key for a playfield read straight out of the table file (see <see cref="Services.VpxImages"/>).</summary>
    public const string VpxScheme = "vpx:";

    /// <summary>
    /// Where the cabinet's playfield comes from: a picture you chose (<see cref="UserArtwork"/>) first; then the
    /// table's own .vpx (full resolution, real top-down art) when there is one, as "vpx:&lt;path&gt;"; otherwise
    /// the VPS picture. The VPS picture stays the fallback (<see cref="PlayfieldUrl"/>) for tables whose file
    /// has no usable playfield image.
    /// </summary>
    public static string? PlayfieldSource(LobbyTable t) =>
        UserArtwork.Key(t.Source, UserArtwork.Kind.Playfield)
        ?? (
            t.Engine == TableManifest.Vpx
            && t.Source.TablePath.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)
            && File.Exists(t.Source.TablePath)
                ? VpxScheme + t.Source.TablePath
                : PlayfieldUrl(t)
        );

    /// <summary>Art key for the backglass picture inside the table's installed .directb2s (see <see cref="DirectB2s"/>).</summary>
    public const string B2sScheme = "b2s:";

    /// <summary>
    /// Picture for the backbox, or null to show a lit title plate, in this order:
    /// <list type="number">
    /// <item>a picture you chose (<see cref="UserArtwork"/>), which also replaces the backglass the table's own VR
    /// cabinet brings;</item>
    /// <item>the backglass picture in the table's installed .directb2s, as "b2s:&lt;path&gt;": the glass itself, made
    /// for the table you have;</item>
    /// <item>the catalog's backglass picture (<see cref="BackglassFallback"/>), which is often a photo or render of the
    /// whole backbox (frame, speaker panel and DMD), so on a cabinet's own backbox it showed a backbox inside a
    /// backbox (Star Trek: TNG, Twilight Zone);</item>
    /// <item>a store game's header picture.</item>
    /// </list>
    /// A table's own VR cabinet keeps the backglass printed on it unless you chose one (Cabinet.ShowReal).
    /// </summary>
    public static string? BackglassFor(LobbyTable t, IReadOnlyDictionary<string, string>? index)
    {
        if (UserArtwork.Key(t.Source, UserArtwork.Kind.Backglass) is { } mine)
        {
            return mine;
        }

        return InstalledB2s(t) is { } b2s ? B2sScheme + b2s : BackglassFallback(t, index);
    }

    /// <summary>The VPX table's .directb2s (beside it, named like it), when it's there.</summary>
    static string? InstalledB2s(LobbyTable t)
    {
        if (
            t.Engine != TableManifest.Vpx
            || !t.Source.TablePath.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)
        )
        {
            return null;
        }

        var path = Backglasses.PathFor(t.Source);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// The lobby shows this table on the generic cabinet rather than the VR cabinet built into its file: when that's
    /// chosen for every table (<see cref="AppSettings.LobbyGenericCabinets"/>), or for this one (My Tables).
    /// </summary>
    public static bool UsesGenericCabinet(LobbyTable t, AppSettings s) =>
        s.LobbyGenericCabinets || s.IsGenericCabinetTable(t.Source.TablePath);

    /// <summary>The backglass picture used when there's no .directb2s or it has none: the catalog's, or a store game's header.</summary>
    public static string? BackglassFallback(
        LobbyTable t,
        IReadOnlyDictionary<string, string>? index
    )
    {
        var gameId = t.Source.Manifest.GameId;
        if (
            index != null
            && !string.IsNullOrEmpty(gameId)
            && index.TryGetValue(gameId, out var url)
        )
        {
            return url;
        }

        return IsStoreGame(t) && !string.IsNullOrWhiteSpace(t.ImgUrl) ? t.ImgUrl : null;
    }

    static readonly string[] AudioExts = [".ogg", ".mp3", ".wav"];
    static readonly string[] Preferred = ["attract", "intro", "theme", "title", "main"];
    const long MaxAudioBytes = 20 * 1024 * 1024;

    /// <summary>The table's lobby video (medias\lobby-video: JPEG frames the lobby streams onto the playfield), or null.</summary>
    public static (string Folder, LobbyVideo.Info Info)? PlayfieldVideo(LobbyTable t) =>
        t.Engine == TableManifest.Vpx
        && !t.Source.SharedFolder
        && LobbyVideo.Existing(t.Source.Folder) is { } info
            ? (LobbyVideo.Folder(t.Source.Folder), info)
            : null;

    /// <summary>The game's logo shown over the selected cabinet (<see cref="WheelArt"/>), as an art key, or null.</summary>
    public static string? WheelFor(LobbyTable t) => WheelArt.Key(t.Source);

    /// <summary>What the loading screen plays while <paramref name="t"/> starts, or null (none, or turned off).</summary>
    public static LoadingVideo.Video? LoadingVideoFor(LobbyTable t, AppSettings s) =>
        s.LobbyLoadingVideos ? LoadingVideo.For(t.Source) : null;

    /// <summary>
    /// A short sound to play when the cabinet is selected: an .ogg/.mp3/.wav in the VPX table's own
    /// folder or its music/ subfolder (names with "attract", "intro", "theme"… first). Never for
    /// Future Pinball (its Tables folder is shared) or store games. Without such a file, the sound
    /// recorded from the table's ROM (<see cref="RomAudio"/>), at <paramref name="seconds"/> if there is one, else
    /// at another length. Null when there's nothing suitable.
    /// </summary>
    public static string? AttractSound(LobbyTable t, int seconds = RomAudio.DefaultSeconds) =>
        t.Engine != TableManifest.Vpx
            ? null
            : LooseSound(t.Source) ?? RomAudio.Cached(t.Source, seconds);

    /// <summary>A sound file of the table's own (a music folder, a media pack's attract.mp3), or null.</summary>
    public static string? LooseSound(InstalledTable t)
    {
        if (!t.IsVpx)
        {
            return null;
        }

        var folder = t.Folder;
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            return null;
        }
        // Loose .vpx files in the tables root share the folder with other tables: skip those too.
        if (
            !File.Exists(Path.Combine(folder, "vrtm.json"))
            && Directory.EnumerateFiles(folder, "*.vpx").Skip(1).Any()
        )
        {
            return null;
        }

        try
        {
            var candidates = new[] { folder, Path.Combine(folder, "music") }
                .Where(Directory.Exists)
                .SelectMany(d =>
                    Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Take(200)
                )
                .Where(f => AudioExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .Where(f => new FileInfo(f).Length is > 0 and < MaxAudioBytes)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return candidates
                .OrderBy(f => PreferenceRank(Path.GetFileNameWithoutExtension(f)))
                .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static int PreferenceRank(string name)
    {
        for (var i = 0; i < Preferred.Length; i++)
        {
            if (name.Contains(Preferred[i], StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return Preferred.Length;
    }
}
