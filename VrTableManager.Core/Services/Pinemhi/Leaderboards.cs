using System.Globalization;
using VrTableManager.Lobby;

namespace VrTableManager.Services;

/// <summary>One board of a table's scores, to show in the lobby or the manager.</summary>
/// <param name="Updated">When PINemHi last downloaded it; null for the table's own scores.</param>
public sealed record LeaderboardPage(string Title, IReadOnlyList<string> Lines, DateTime? Updated)
{
    /// <summary>The table's own entries, all of them; empty for PINemHi's boards, which are only text.</summary>
    public IReadOnlyList<ScoreRow> Rows { get; init; } = [];
}

/// <summary>
/// A table's boards: the scores in its own memory, then what PINemHi's monitor last downloaded for its ROM.
/// Nothing is fetched here; PINemHi's files change when a game is played.
/// </summary>
public static class Leaderboards
{
    public const string LocalTitle = "On this PC";

    static readonly (string Folder, string Title)[] Online =
    [
        ("TOP10_Personal", "PINemHi: your best"),
        ("TOP10_Best", "PINemHi: world best"),
        ("TOP10_Friends", "PINemHi: friends"),
        ("TOP10_Cup", "PINemHi: cup standings"),
        ("TOP10_Personal_5min", "PINemHi: your best, 5 minutes"),
        ("TOP10_Best_5min", "PINemHi: world best, 5 minutes"),
        ("TOP10_Friends_5min", "PINemHi: friends, 5 minutes"),
        ("TOP10_Cup_5min", "PINemHi: cup standings, 5 minutes"),
        ("TOP10_Personal_Specials", "PINemHi: your specials"),
    ];

    /// <summary>Every board there is for a table; empty when there's nothing to show. Reads files.</summary>
    public static IReadOnlyList<LeaderboardPage> Read(AppSettings s, InstalledTable table)
    {
        List<LeaderboardPage> pages = [];
        var scores = table.IsVpx ? HighScores.Read(table) : [];
        if (LobbyText.HighScoreLines(scores) is { Count: > 0 } local)
        {
            pages.Add(new(LocalTitle, local, null) { Rows = ScoreRows.Local(scores) });
        }

        pages.AddRange(PinemhiPages(s, table));
        return pages;
    }

    /// <summary>PINemHi's boards for a table it's in use for; none otherwise.</summary>
    public static IReadOnlyList<LeaderboardPage> PinemhiPages(AppSettings s, InstalledTable table)
    {
        if (!Pinemhi.Shows(s, table))
        {
            return [];
        }

        List<LeaderboardPage> pages = [];
        var boards = Pinemhi.BoardsDir(s.PinemhiDir);
        var names = table.Manifest.RomNames.ToList();
        if (Pinemhi.RomlessName(table.TablePath) is { } romless)
        {
            names.Add(romless);
        }

        foreach (var (folder, title) in Online)
        {
            var cup = folder.Contains("Cup", StringComparison.Ordinal);
            var files = cup
                ? [Path.Combine(boards, folder, "cup.txt")]
                : names.Select(r => Path.Combine(boards, folder, r + ".txt"));
            var file = files
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (file != null && Lines(file) is { Count: > 0 } lines)
            {
                pages.Add(new(title, lines, File.GetLastWriteTime(file)));
            }
        }

        return pages;
    }

    /// <summary>"updated 12 Dec 18:50", or nothing for the table's own scores.</summary>
    public static string When(LeaderboardPage page) =>
        page.Updated is { } at
            ? "updated " + at.ToString("d MMM HH:mm", CultureInfo.InvariantCulture)
            : "";

    /// <summary>A board's text without its "PINEMHI ONLINE LEADERBOARD" heading and blank ends.</summary>
    internal static IReadOnlyList<string> Lines(string file)
    {
        string text;
        try
        {
            text = PlayStats.ReadShared(file) ?? ""; // the monitor may be writing it
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        if (text.Contains("NOT SUPPORTED", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var lines = text.ReplaceLineEndings("\n")
            .Split('\n')
            .Select(l => l.TrimEnd())
            .SkipWhile(l => l.Length == 0 || l.StartsWith("PINEMHI", StringComparison.Ordinal))
            .ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }
}
