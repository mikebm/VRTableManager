using System.Globalization;
using System.Text.RegularExpressions;

namespace VrTableManager.Services;

/// <summary>
/// One line of a board, taken apart for the manager's scores window. A line with neither a rank nor a value is a
/// heading or a note.
/// </summary>
/// <param name="Note">The date, or what the entry is champion of.</param>
public sealed record ScoreRow(string Rank, string Name, string Value, string Note)
{
    public bool IsHeading => Rank.Length == 0 && Value.Length == 0 && Note.Length == 0;

    public bool IsChampion => Rank == ScoreRows.ChampionMark;

    /// <summary>A line under a heading saying what it covers.</summary>
    public string Hint { get; init; } = "";
}

/// <summary>Rows from a table's own high scores, and from the text boards PINemHi downloads.</summary>
public static partial class ScoreRows
{
    public const string ChampionMark = "★";

    public const string ModeHeading = "Mode champions";
    public const string ModeHint = "The best at one thing on this table, such as a single mode.";

    /// <summary>
    /// The table's own entries: the grand champion, the ranked list counted from 1st, then the other titles under a
    /// heading of their own. Some are known by initials only and have no score.
    /// </summary>
    public static IReadOnlyList<ScoreRow> Local(IReadOnlyList<HighScore> scores)
    {
        List<ScoreRow> rows = [];
        List<ScoreRow> titles = [];
        var rank = 0;
        foreach (var s in scores)
        {
            var name = s.Initials.Trim().ToUpperInvariant();
            var value = s.Score > 0 ? s.Score.ToString("N0", CultureInfo.InvariantCulture) : "";
            var champion = s.Label.Contains("champ", StringComparison.OrdinalIgnoreCase);
            if (champion && s.Label.Contains("grand", StringComparison.OrdinalIgnoreCase))
            {
                rows.Add(new(ChampionMark, name, value, s.Label));
            }
            else if (champion || s.Score <= 0)
            {
                titles.Add(new("", name, value, s.Label));
            }
            else
            {
                rows.Add(new((++rank).ToString(CultureInfo.InvariantCulture), name, value, ""));
            }
        }

        if (titles.Count > 0)
        {
            rows.Add(new("", ModeHeading, "", "") { Hint = ModeHint });
            rows.AddRange(titles);
        }

        return rows;
    }

    /// <summary>A downloaded board's lines; one that isn't an entry is shown as it is, as a heading.</summary>
    public static IReadOnlyList<ScoreRow> Board(IReadOnlyList<string> lines)
    {
        List<ScoreRow> rows = [];
        foreach (var line in lines.Select(l => l.Trim()))
        {
            // "<<< Attack From Mars >>>": the window already says which table it is.
            if (line.Length == 0 || line.StartsWith("<<<", StringComparison.Ordinal))
            {
                continue;
            }

            if (Scored().Match(line) is { Success: true } s)
            {
                rows.Add(
                    new(s.Groups[1].Value, s.Groups[3].Value, s.Groups[2].Value, s.Groups[4].Value)
                );
            }
            else if (Cup().Match(line) is { Success: true } c)
            {
                rows.Add(new(c.Groups[1].Value, c.Groups[2].Value, c.Groups[3].Value, ""));
            }
            else
            {
                rows.Add(new("", line, "", ""));
            }
        }

        return rows;
    }

    // 1   586.805.900      PLAYER  2026-12-12 07:52:19   (rank, score, name, date)
    [GeneratedRegex(
        @"^(\d+)\s+(\d[\d.,]*)\s+(.+?)\s+(\d{4}-\d\d-\d\d)(?:\s+\d\d:\d\d(?::\d\d)?)?$"
    )]
    private static partial Regex Scored();

    // 1    ALE 54 (VPA Team)      20.180 Points
    [GeneratedRegex(@"^(\d+)\s+(.+?)\s{2,}(\d[\d.,]* Points)$")]
    private static partial Regex Cup();
}
