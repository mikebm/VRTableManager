using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using VrTableManager.Models;

namespace VrTableManager.Services;

/// <summary>
/// The code pinemhi.com gives for a table without a ROM (its "rom-less code snippets"): lines for the table's script
/// that hand its score to romsub.exe. It's fetched for one game when that table is switched on or launched, and kept
/// for a week; the lines go into the script copy <see cref="VrRoomSwitch"/> plays beside the table, between markers,
/// so they come out again cleanly. Nothing of PINemHi's is bundled with the app.
/// </summary>
public static partial class PinemhiRomless
{
    const string Site = "https://www.pinemhi.com/";
    const string Begin = "' VR Table Manager: PINemHi code for a table without a ROM (begin)";
    const string End = "' VR Table Manager: PINemHi code for a table without a ROM (end)";
    static readonly TimeSpan ListAge = TimeSpan.FromDays(7);
    static readonly TimeSpan CodeAge = TimeSpan.FromDays(7);

    public const string NotListed = "pinemhi.com has no code for this table.";
    public const string NoAnswer = "Couldn't get PINemHi's code from pinemhi.com.";
    public const string NotUsable =
        "pinemhi.com's code for this table isn't in a form this app can add.";

    /// <param name="Sub">The Sub the line is in, or null for the script's top level.</param>
    /// <param name="Anchor">The script line the code goes after (a line of its own, such as "Loadhs").</param>
    /// <param name="Code">The lines to add, with no line endings.</param>
    public sealed record Part(string? Sub, string Anchor, string Code);

    /// <param name="Game">The site's name for the game.</param>
    /// <param name="Rom">The name the table gives romsub.exe: the score file's name.</param>
    public sealed record Snippet(string Game, string Rom, IReadOnlyList<Part> Parts);

    static string CodeDir => Path.Combine(AppSettings.DataDir, "pinemhi-code");

    /// <summary>
    /// The site's name for a table without a ROM, from the list kept on disk; null when there's no list yet or the
    /// table isn't on it. Never asks the site.
    /// </summary>
    public static string? ListedName(TableManifest m)
    {
        var names = Listed();
        return names.Count == 0
            ? null
            : WorldScores
                .Matches(names, WorldScores.Names(m.MatchName, m.Manufacturer, m.Year))
                .FirstOrDefault();
    }

    // The list is read once per change to its file, not once per table: the library asks about every table at once.
    static readonly object ListLock = new();
    static (DateTime Stamp, IReadOnlyList<string> Games) listCache;

    static IReadOnlyList<string> Listed()
    {
        var file = Path.Combine(CodeDir, "games.html");
        try
        {
            if (!File.Exists(file))
            {
                return [];
            }

            var stamp = File.GetLastWriteTimeUtc(file);
            lock (ListLock)
            {
                if (listCache.Stamp != stamp)
                {
                    listCache = (stamp, Games(File.ReadAllText(file)));
                }

                return listCache.Games;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Gets the site's list of games if the copy kept is older than a week (one request, not per table).</summary>
    public static async Task<bool> EnsureListAsync(WorldScores.Fetch? fetch = null)
    {
        var file = Path.Combine(CodeDir, "games.html");
        if (File.Exists(file) && DateTime.Now - File.GetLastWriteTime(file) < ListAge)
        {
            return false;
        }

        Directory.CreateDirectory(CodeDir);
        await WorldScores.Cached(
            file,
            ListAge,
            () => (fetch ?? WorldScores.Download)(Site + "code.php", null),
            html => Games(html).Count > 0
        );
        return true;
    }

    /// <summary>
    /// The code for a table without a ROM: the site's list, then the game's code, each fetched when its copy is older
    /// than a week. With the reason when there isn't any.
    /// </summary>
    public static async Task<(Snippet? Code, string? Reason)> LookupAsync(
        TableManifest m,
        WorldScores.Fetch? fetch = null
    )
    {
        fetch ??= WorldScores.Download;
        try
        {
            await EnsureListAsync(fetch);
            var list = await File.ReadAllTextAsync(Path.Combine(CodeDir, "games.html"));
            var game = WorldScores
                .Matches(Games(list), WorldScores.Names(m.MatchName, m.Manufacturer, m.Year))
                .FirstOrDefault();
            if (game == null)
            {
                return (null, NotListed);
            }

            var (html, _) = await WorldScores.Cached(
                Path.Combine(CodeDir, WorldScores.Key(game) + ".html"),
                CodeAge,
                () =>
                    fetch(
                        Site + "code_show.php",
                        new Dictionary<string, string> { ["gamename"] = game }
                    ),
                page => Parse(page) != null
            );
            return Parse(html) is { } code ? (code, null) : (null, NotUsable);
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
            return (null, NoAnswer);
        }
    }

    /// <summary>
    /// The code on one game's page: each instruction ("Insert the code below after line 1078 Loadhs", or "… in Sub
    /// Table1_Exit after the Savehs line") with the lines under it. Null when the page doesn't have that shape, or the
    /// lines can't go into a script as they are.
    /// </summary>
    public static Snippet? Parse(string html)
    {
        var start = html.IndexOf("class=\"code-container\"", StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        start = html.IndexOf('>', start) + 1;
        var end = html.IndexOf("</body>", start, StringComparison.Ordinal);
        var inner = html[start..(end < 0 ? html.Length : end)];
        var close = inner.LastIndexOf("</div>", StringComparison.Ordinal);
        if (close >= 0)
        {
            inner = inner[..close];
        }

        var game = Title().Match(html) is { Success: true } t
            ? WebUtility.HtmlDecode(t.Groups[1].Value).Trim()
            : "";
        List<Part> parts = [];
        string? sub = null,
            anchor = null;
        var code = new StringBuilder();
        void Flush()
        {
            if (anchor != null)
            {
                parts.Add(new(sub, anchor, Trimmed(code.ToString())));
            }

            code.Clear();
        }

        // Text, then a span, then the text under it, and so on. An instruction starts a part; any other span is code.
        var pieces = Span().Split(inner);
        for (var i = 1; i < pieces.Length; i += 2)
        {
            var span = Plain(pieces[i]);
            if (Instruction().Match(span) is { Success: true } m)
            {
                Flush();
                sub = m.Groups["sub"].Success ? m.Groups["sub"].Value : null;
                anchor = m.Groups["anchor"].Value;
            }
            else
            {
                code.Append(span);
            }

            if (i + 1 < pieces.Length)
            {
                code.Append(Plain(pieces[i + 1]));
            }
        }

        Flush();

        if (parts.Count == 0 || parts.Any(p => p.Code.Length == 0 || p.Code.Any(c => c > 127)))
        {
            return null;
        }

        var all = string.Join("\n", parts.Select(p => p.Code));
        return Pinemhi.RomlessNameIn(all) is { } rom ? new(game, rom, parts) : null;
    }

    /// <summary>The script with the code in it, or without any when <paramref name="code"/> is null.</summary>
    public static string WithScript(string script, Snippet? code) =>
        TryWithScript(script, code, out _);

    /// <summary>
    /// The script with each part after its line. All of them or none: when a line isn't in the script,
    /// <paramref name="missing"/> says which and the script is returned as it was.
    /// </summary>
    public static string TryWithScript(string script, Snippet? code, out string? missing)
    {
        missing = null;
        script = Without(script);
        if (code == null)
        {
            return script;
        }

        var ending = script.Contains("\r\n", StringComparison.Ordinal) ? "\r" : "";
        var lines = script.Split('\n').ToList();
        foreach (var part in code.Parts)
        {
            var at = FindAnchor(lines, part);
            if (at < 0)
            {
                missing = part.Anchor;
                return script;
            }

            // The part that runs on the way out reads Score(0), which some tables have cleared by then.
            string[] first =
                part.Sub != null && KeepsLastScore(script)
                    ? ["If Score(0) = 0 Then Score(0) = LastScore(0) ' the finished game's score"]
                    : [];
            List<string> block = [Begin, .. first, .. part.Code.Split('\n'), End];
            lines.InsertRange(at + 1, block.Select(l => l + ending));
        }

        return string.Join("\n", lines);
    }

    /// <summary>The script without the code this app put in it.</summary>
    public static string Without(string script) =>
        Regex.Replace(
            script,
            $@"^[ \t]*{Regex.Escape(Begin)}\r?\n.*?^[ \t]*{Regex.Escape(End)}\r?\n",
            "",
            RegexOptions.Multiline | RegexOptions.Singleline
        );

    /// <summary>
    /// The script keeps the last finished game's scores in <c>LastScore()</c>, starting at 0 each time the table is
    /// opened (not a saved value, which could be an old game's).
    /// </summary>
    static bool KeepsLastScore(string script) =>
        DimLastScore().IsMatch(script)
        && ClearLastScore().IsMatch(script)
        && !LoadLastScore().IsMatch(script);

    [GeneratedRegex(
        @"^[ \t]*Dim[ \t]+LastScore[ \t]*\(",
        RegexOptions.IgnoreCase | RegexOptions.Multiline
    )]
    private static partial Regex DimLastScore();

    [GeneratedRegex(
        @"^[ \t]*LastScore\(\w+\)[ \t]*=[ \t]*0\b",
        RegexOptions.IgnoreCase | RegexOptions.Multiline
    )]
    private static partial Regex ClearLastScore();

    [GeneratedRegex(@"LastScore\([^)]*\)[ \t]*=[^\r\n']*LoadValue", RegexOptions.IgnoreCase)]
    private static partial Regex LoadLastScore();

    static int FindAnchor(List<string> lines, Part part)
    {
        var from = 0;
        var to = lines.Count;
        if (part.Sub is { } sub)
        {
            var head = lines.FindIndex(l =>
                Regex.IsMatch(
                    l,
                    $@"^\s*(Private\s+|Public\s+)?Sub\s+{Regex.Escape(sub)}\b",
                    RegexOptions.IgnoreCase
                )
            );
            if (head < 0)
            {
                return -1;
            }

            // "after the Sub Table1_Exit": the code goes right under the Sub line.
            if (
                Regex.IsMatch(part.Anchor, $@"^sub\s+{Regex.Escape(sub)}$", RegexOptions.IgnoreCase)
            )
            {
                return head;
            }

            var tail = lines.FindIndex(
                head,
                l => Regex.IsMatch(l, @"^\s*End\s+Sub\b", RegexOptions.IgnoreCase)
            );
            from = head;
            to = tail < 0 ? lines.Count : tail;
        }

        for (var i = from; i < to; i++)
        {
            if (string.Equals(lines[i].Trim(), part.Anchor, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    static string Plain(string html) =>
        WebUtility.HtmlDecode(Tag().Replace(html, "")).Replace("\r\n", "\n").Replace('\r', '\n');

    static string Trimmed(string code) => code.Trim('\n', ' ', '\t');

    static IReadOnlyList<string> Games(string html) =>
        GameList().Match(html) is { Success: true } list
            ?
            [
                .. Option()
                    .Matches(list.Groups[1].Value)
                    .Select(m => WebUtility.HtmlDecode(m.Groups[2].Value)),
            ]
            : [];

    [GeneratedRegex("<select name=\"gamename\">(.*?)</select>", RegexOptions.Singleline)]
    private static partial Regex GameList();

    [GeneratedRegex("<option value=([\"'])(.*?)\\1")]
    private static partial Regex Option();

    [GeneratedRegex("<h2 class=\"box-title\">([^<]*)</h2>")]
    private static partial Regex Title();

    [GeneratedRegex("<span[^>]*>(.*?)</span>", RegexOptions.Singleline)]
    private static partial Regex Span();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(
        "insert the code below(?: in sub (?<sub>\\w+))? after (?:the )?(?:line \\d+ )?(?<anchor>sub\\s+\\w+|\\w+)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex Instruction();
}
