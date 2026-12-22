using System.Text.Json;
using VrTableManager.Models;

namespace VrTableManager.Services;

/// <summary>What a table's card shows that takes reading the table's folder.</summary>
public sealed record CardFiles(
    InstalledTable Table,
    TableOnDisk Facts,
    IReadOnlyDictionary<AddonKind, AddonState> Addons,
    CardArtwork Artwork,
    double? Scale,
    double? VrHeight,
    bool AttractAudio,
    bool LobbyVideoFile,
    bool LoadingVideoFile,
    bool WheelArtFile,
    bool DmdFix
);

/// <summary>The art keys of your own pictures for a table (null = none).</summary>
public sealed record CardArtwork(string? Card, string? Playfield, string? Backglass, string? Wheel);

/// <summary>One card as it was last shown.</summary>
/// <param name="Picture">The card's picture, shown until the catalog has loaded.</param>
public sealed record SavedCard(
    CardFiles Files,
    string? Picture,
    string TopScore,
    string MoreScores
);

/// <summary>
/// The cards My Tables last showed, kept in table-list.json. The next start shows them at once while the table
/// folders are read, which can take minutes on a slow hard drive.
/// </summary>
public static class TableListCache
{
    /// <summary>Bump when a card needs something the saved file doesn't have: older files are then ignored.</summary>
    const int Version = 1;

    static string FilePath => Path.Combine(AppSettings.DataDir, "table-list.json");

    sealed record Entry(
        TableManifest Manifest,
        string TablePath,
        string Folder,
        bool SharedFolder,
        SavedCardDetails Card
    );

    sealed record SavedCardDetails(
        TableOnDisk Facts,
        Dictionary<AddonKind, AddonState> Addons,
        CardArtwork Artwork,
        double? Scale,
        double? VrHeight,
        bool AttractAudio,
        bool LobbyVideoFile,
        bool LoadingVideoFile,
        bool WheelArtFile,
        bool DmdFix,
        string? Picture,
        string TopScore,
        string MoreScores
    );

    sealed record Saved(int Version, List<string> Folders, List<Entry> Tables);

    /// <summary>The folders the list was read from: a list from other folders isn't shown.</summary>
    static List<string> FoldersOf(AppSettings s) => [.. s.AllTablesDirs, s.FpDir];

    /// <summary>The file's text. Made where the cards are (they change there), then written with <see cref="Write"/>.</summary>
    public static string Serialize(AppSettings s, IEnumerable<SavedCard> cards) =>
        JsonSerializer.Serialize(
            new Saved(
                Version,
                FoldersOf(s),
                cards
                    .Select(c =>
                    {
                        var f = c.Files;
                        return new Entry(
                            f.Table.Manifest,
                            f.Table.TablePath,
                            f.Table.Folder,
                            f.Table.SharedFolder,
                            new(
                                f.Facts,
                                new(f.Addons),
                                f.Artwork,
                                f.Scale,
                                f.VrHeight,
                                f.AttractAudio,
                                f.LobbyVideoFile,
                                f.LoadingVideoFile,
                                f.WheelArtFile,
                                f.DmdFix,
                                c.Picture,
                                c.TopScore,
                                c.MoreScores
                            )
                        );
                    })
                    .ToList()
            )
        );

    /// <summary>A failed write only means the next start waits for the folders to be read.</summary>
    public static void Write(string json)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            SafeFile.WriteAllText(FilePath, json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The saved cards; empty when there are none, they're from other table folders or an older version, or the
    /// file can't be read. Their tables answer from what was saved, without touching the table folders.
    /// </summary>
    public static List<SavedCard> Load(AppSettings s)
    {
        try
        {
            if (
                !File.Exists(FilePath)
                || JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)) is not { } saved
                || saved.Version != Version
                || !saved.Folders.SequenceEqual(FoldersOf(s), StringComparer.OrdinalIgnoreCase)
            )
            {
                return [];
            }

            return saved
                .Tables.Select(e =>
                {
                    var c = e.Card;
                    var table = new InstalledTable(e.Manifest, e.TablePath, e.Folder)
                    {
                        SharedFolder = e.SharedFolder,
                        Saved = c.Facts,
                    };
                    var files = new CardFiles(
                        table,
                        c.Facts,
                        c.Addons,
                        c.Artwork,
                        c.Scale,
                        c.VrHeight,
                        c.AttractAudio,
                        c.LobbyVideoFile,
                        c.LoadingVideoFile,
                        c.WheelArtFile,
                        c.DmdFix
                    );
                    return new SavedCard(files, c.Picture, c.TopScore, c.MoreScores);
                })
                .ToList();
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or ArgumentException
                        or NullReferenceException
            )
        {
            return [];
        }
    }
}
