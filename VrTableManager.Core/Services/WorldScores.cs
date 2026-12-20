using System.Net;
using System.Text.RegularExpressions;

namespace VrTableManager.Services;

/// <summary>A game's world top 10, or why there isn't one.</summary>
/// <param name="Fetched">When pinemhi.com was asked; null when there's only a <paramref name="Note"/>.</param>
/// <param name="Game">What the site calls the game the rows are for.</param>
public sealed record WorldBoard(
    IReadOnlyList<ScoreRow> Rows,
    DateTime? Fetched,
    string Note,
    string Game = ""
);

/// <summary>
/// The world top 10 from pinemhi.com's public score search, which needs no account and no PINemHi install. One
/// table is looked up, and only when its scores are opened; answers are kept for a while so that reopening doesn't
/// ask again. There's no official API: this reads the site's pages.
/// </summary>
public static partial class WorldScores
{
    const string Site = "https://www.pinemhi.com/";
    public const string NoList = "PINemHi has no world scores for this table.";
    public const string NoAnswer = "Couldn't get the world scores from pinemhi.com.";
    public const string NoScores = "No scores for this table on pinemhi.com yet.";

    static readonly TimeSpan BoardAge = TimeSpan.FromHours(6);
    static readonly TimeSpan GamesAge = TimeSpan.FromDays(7);

    /// <summary>Gets a page: a POST when there's a form, else a GET.</summary>
    public delegate Task<string> Fetch(string url, IReadOnlyDictionary<string, string>? form);

    public static async Task<WorldBoard> LookupAsync(
        AppSettings s,
        InstalledTable table,
        Fetch? fetch = null
    )
    {
        fetch ??= Download;
        try
        {
            var dir = Path.Combine(AppSettings.DataDir, "world-scores");
            Directory.CreateDirectory(dir);
            var (list, _) = await Cached(
                Path.Combine(dir, "games.html"),
                GamesAge,
                () => fetch(Site + "hiscore_search.php", null),
                html => Games(html).Count > 0
            );
            var roms = table.Manifest.RomNames.ToList();
            var original =
                table.Manifest.Manufacturer == "Original"
                || table.Manifest.MatchName.Contains("(Original", StringComparison.Ordinal);
            var games = Games(list);
            var sure = Matches(games, Names(s, table))
                .Select(g => (Game: g, Loose: false))
                .ToList();
            // A shorter name ("TRON Legacy" for "Disney TRON Legacy") counts only when the board's ROMs are ours.
            var loose =
                roms.Count == 0
                    ? []
                    : Matches(games, Shorter(table.Manifest.MatchName))
                        .Except(sure.Select(x => x.Game))
                        .Take(3)
                        .Select(g => (Game: g, Loose: true));
            foreach (var (game, guess) in sure.Concat(loose))
            {
                var (page, at) = await Cached(
                    Path.Combine(dir, Key(game) + ".html"),
                    BoardAge,
                    () =>
                        fetch(
                            Site + "hiscores_result.php",
                            new Dictionary<string, string>
                            {
                                ["top"] = "10",
                                ["game"] = game,
                                ["user"] = "all",
                                ["multi"] = "no",
                            }
                        ),
                    IsBoard
                );
                var (rows, theirs) = Parse(page);
                // Two games can share a name (Stern's Batman and Data East's): the ROMs tell them apart.
                if (
                    guess
                        ? !SameGame(roms, theirs)
                        : roms.Count > 0 && theirs.Count > 0 && !SameGame(roms, theirs)
                )
                {
                    continue;
                }

                // An original that shares a real machine's name ("AC/DC") mustn't show that machine's scores; the
                // site tags its own originals with a plain word, real machines with PinMAME ROMs.
                if (original && roms.Count == 0 && theirs.Any(r => r.Contains('_')))
                {
                    continue;
                }

                return rows.Count > 0 ? new(rows, at, "", game) : new([], null, NoScores);
            }

            return new([], null, NoList);
        }
        catch (Exception e)
            when (e
                    is HttpRequestException
                        or OperationCanceledException
                        or IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
            )
        {
            return new([], null, NoAnswer);
        }
    }

    internal static async Task<string> Download(
        string url,
        IReadOnlyDictionary<string, string>? form
    )
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var response =
            form == null
                ? await Http.Client.GetAsync(url, limit.Token)
                : await Http.Client.PostAsync(url, new FormUrlEncodedContent(form), limit.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(limit.Token);
    }

    /// <summary>A result page with a board on it, and rows that can be read if it has any.</summary>
    static bool IsBoard(string html)
    {
        var board = Board().Match(html);
        return board.Success
            && (
                !board.Value.Contains("<td", StringComparison.Ordinal) || Parse(html).Rows.Count > 0
            );
    }

    /// <summary>The copy on disk while it's fresh, else a new one; an old copy serves when the site doesn't.</summary>
    internal static async Task<(string Text, DateTime At)> Cached(
        string file,
        TimeSpan age,
        Func<Task<string>> get,
        Func<string, bool> good
    )
    {
        string? old = null;
        var at = DateTime.MinValue;
        try
        {
            if (File.Exists(file))
            {
                var text = await File.ReadAllTextAsync(file);
                if (good(text))
                {
                    (old, at) = (text, File.GetLastWriteTime(file));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { /* ask again */
        }

        if (old != null && DateTime.Now - at < age)
        {
            return (old, at);
        }

        try
        {
            var text = await get();
            if (!good(text))
            {
                throw new InvalidDataException(
                    "pinemhi.com answered with a page that isn't scores."
                );
            }

            await Keep(file, text);
            return (text, DateTime.Now);
        }
        catch (Exception e)
            when (old != null
                && e is HttpRequestException or OperationCanceledException or InvalidDataException
            )
        {
            return (old, at);
        }
    }

    /// <summary>Writes a whole copy or none; not being able to isn't a reason to lose the answer.</summary>
    static async Task Keep(string file, string text)
    {
        var temp = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temp, text);
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception d) when (d is IOException or UnauthorizedAccessException)
            { /* left behind */
            }
        }
    }

    /// <summary>The games in the search form's list, as the site spells them.</summary>
    public static IReadOnlyList<string> Games(string html) =>
        GameList().Match(html) is { Success: true } list
            ?
            [
                .. Option()
                    .Matches(list.Groups[1].Value)
                    .Select(m => WebUtility.HtmlDecode(m.Groups[2].Value)),
            ]
            : [];

    /// <summary>The first table of a result page (the rest are special titles), and the ROMs in it.</summary>
    public static (IReadOnlyList<ScoreRow> Rows, IReadOnlyList<string> Roms) Parse(string html)
    {
        List<ScoreRow> rows = [];
        List<string> roms = [];
        var table = Board().Match(html);
        foreach (Match row in Row().Matches(table.Value))
        {
            var cells = Cell()
                .Matches(row.Groups[1].Value)
                .Select(c => WebUtility.HtmlDecode(Tag().Replace(c.Groups[1].Value, "")).Trim())
                .ToList();
            // Pos, score, name, ROM, date; the heading row has no <td>.
            if (cells.Count == 5)
            {
                rows.Add(new(cells[0], cells[2], cells[1], cells[4].Split(' ')[0]));
                roms.Add(cells[3]);
            }
        }

        return (rows, roms);
    }

    /// <summary>What the table might be called on the site, likeliest first.</summary>
    static IEnumerable<string> Names(AppSettings s, InstalledTable table)
    {
        // PINemHi's own name for the ROM, when it's installed: "Attack From Mars (1.13b / S1.1)".
        if (s.PinemhiDir.Length > 0)
        {
            var titles = Pinemhi.Titles(s.PinemhiDir);
            foreach (var rom in table.Manifest.RomNames)
            {
                if (titles.TryGetValue(rom, out var title))
                {
                    yield return Version().Replace(title, "");
                }
            }
        }

        var m = table.Manifest;
        foreach (var name in Names(m.MatchName, m.Manufacturer, m.Year))
        {
            yield return name;
        }
    }

    /// <summary>"Batman (66 Premium) (Stern 2016)": "Batman (Stern)", "Batman 66", "Batman".</summary>
    public static IEnumerable<string> Names(
        string tableName,
        string? maker = null,
        int? year = null
    )
    {
        var name = tableName.Split('(')[0].Trim();
        var notes = Note().Matches(tableName).Select(m => m.Groups[1].Value.Trim()).ToList();
        // A catalog table is named "World Cup Soccer", with its maker and year kept apart.
        if (maker is { Length: > 0 } && maker != "Original")
        {
            notes.Add($"{maker} {year}".Trim());
        }

        foreach (var note in notes)
        {
            if (Maker().Match(note) is { Success: true } m && m.Groups[1].Value != "Original")
            {
                yield return $"{name} ({m.Groups[1].Value})";
            }
        }

        foreach (var note in notes)
        {
            var first = note.Split(' ')[0];
            if (first.Length is 1 or 2 && first.All(char.IsAsciiDigit))
            {
                yield return $"{name} {first}";
            }
        }

        // "World Cup Soccer (Bally 1994)" is "World Cup Soccer 94" there.
        foreach (var note in notes)
        {
            if (Maker().IsMatch(note))
            {
                yield return $"{name} {note[^2..]}";
            }
        }

        yield return name;
    }

    /// <summary>The name with words left off either end, longest first.</summary>
    static IEnumerable<string> Shorter(string tableName)
    {
        var words = tableName.Split('(')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var length = words.Length - 1; length > 0; length--)
        {
            for (var start = 0; start + length <= words.Length; start++)
            {
                yield return string.Join(' ', words.Skip(start).Take(length));
            }
        }
    }

    /// <summary>The site's games that the names mean, in the names' order. Whole names only, never a guess.</summary>
    public static IEnumerable<string> Matches(
        IReadOnlyList<string> games,
        IEnumerable<string> names
    )
    {
        Dictionary<string, string> byKey = [];
        foreach (var game in games)
        {
            byKey.TryAdd(Key(game), game);
        }

        return names.Select(Key).Where(byKey.ContainsKey).Distinct().Select(k => byKey[k]);
    }

    /// <summary>"The Addams Family" and "Addams Family, The" are one key; so are "&amp;" and "and".</summary>
    internal static string Key(string name)
    {
        var text = Article().Replace(name.Trim().ToLowerInvariant(), "").Replace("&", "and");
        return new([.. text.Where(char.IsLetterOrDigit)]);
    }

    /// <summary>ROM names of one game start alike: afm_113b, afm_10.</summary>
    static bool SameGame(IReadOnlyList<string> mine, IReadOnlyList<string> theirs)
    {
        static string Family(string rom) => rom.Split('_')[0].ToLowerInvariant();
        var families = mine.Select(Family).ToHashSet();
        return theirs.Any(r => families.Contains(Family(r)));
    }

    [GeneratedRegex("<select name=\"game\">(.*?)</select>", RegexOptions.Singleline)]
    private static partial Regex GameList();

    [GeneratedRegex("<option value=([\"'])(.*?)\\1")]
    private static partial Regex Option();

    [GeneratedRegex("<table class=\"leaderboard-table\">.*?</table>", RegexOptions.Singleline)]
    private static partial Regex Board();

    [GeneratedRegex("<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline)]
    private static partial Regex Row();

    [GeneratedRegex("<td[^>]*>(.*?)</td>", RegexOptions.Singleline)]
    private static partial Regex Cell();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s*\([^()]*\)$")]
    private static partial Regex Version();

    [GeneratedRegex(@"\(([^()]*)\)")]
    private static partial Regex Note();

    [GeneratedRegex(@"^(.+?)\s+(?:19|20)\d\d$")]
    private static partial Regex Maker();

    [GeneratedRegex(@"^the\s+|,\s*the$")]
    private static partial Regex Article();
}
