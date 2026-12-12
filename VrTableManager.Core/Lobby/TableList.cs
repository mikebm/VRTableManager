namespace VrTableManager.Lobby;

/// <summary>The lobby's table list: one row for every installed table, versions of the same game apart.</summary>
public static class TableList
{
    /// <summary>Between a table's name and what tells it from its other versions.</summary>
    const string Apart = "  ·  ";

    /// <summary>
    /// What each row says: the title with its maker and year. Tables that would read the same (versions of one game)
    /// add their version, or their file's name where the versions don't tell them apart.
    /// </summary>
    /// <param name="length">The most characters a row holds; the title is cut, never what tells rows apart.</param>
    public static List<string> Labels(IReadOnlyList<LobbyTable> tables, int length)
    {
        var names = tables.Select(Name).ToList();
        var same = Enumerable
            .Range(0, tables.Count)
            .GroupBy(i => names[i], StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1);
        var apart = new string[tables.Count];
        foreach (var group in same)
        {
            var versions = group.Select(i => tables[i].Source.Manifest.Version ?? "").ToList();
            var byVersion =
                versions.All(v => !string.IsNullOrWhiteSpace(v))
                && versions.Distinct(StringComparer.OrdinalIgnoreCase).Count() == versions.Count;
            foreach (var i in group)
            {
                apart[i] = byVersion ? "v" + tables[i].Source.Manifest.Version : Own(tables[i]);
            }
        }

        List<string> labels =
        [
            .. names.Select(
                (name, i) =>
                {
                    if (apart[i] is not { } more)
                    {
                        return Cut(name, length);
                    }

                    // Cut in the middle: who made a version is usually at the start of its file name, and its
                    // number at the end.
                    var room = Math.Max(length / 2, length - name.Length - Apart.Length);
                    if (more.Length > room)
                    {
                        more = more[..(room / 2)] + "…" + more[^(room - 1 - room / 2)..];
                    }

                    return Cut(name, length - more.Length - Apart.Length) + Apart + more;
                }
            ),
        ];

        // The same file name in two folders, or two that only differ where they were cut: numbered.
        foreach (
            var group in Enumerable
                .Range(0, labels.Count)
                .GroupBy(i => labels[i], StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .ToList()
        )
        {
            var n = 0;
            foreach (var i in group)
            {
                var number = $"  #{++n}";
                labels[i] = Cut(labels[i], length - number.Length) + number;
            }
        }

        return labels;
    }

    /// <summary>
    /// What's a version's own in its file name: without the title, maker and year its row already says.
    /// </summary>
    static string Own(LobbyTable t)
    {
        var file = Path.GetFileNameWithoutExtension(t.Id);
        var own = file;
        var year = t.Year > 0 ? t.Year.ToString() : "";
        foreach (var said in new[] { t.Title, $"({t.Manufacturer} {year})", t.Manufacturer, year })
        {
            if (!string.IsNullOrWhiteSpace(said))
            {
                own = own.Replace(said, " ", StringComparison.OrdinalIgnoreCase);
            }
        }

        own = string.Join(' ', own.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Replace("()", "")
            .Trim(' ', '-', '_', '.');
        return own == "" ? file : own;
    }

    static string Name(LobbyTable t)
    {
        var made = string.Join(
            " ",
            new[] { t.Manufacturer, t.Year > 0 ? t.Year.ToString() : "" }.Where(x =>
                !string.IsNullOrWhiteSpace(x)
            )
        );
        return made == "" ? t.Title : $"{t.Title} ({made})";
    }

    static string Cut(string text, int length) =>
        text.Length <= length ? text : text[..Math.Max(length - 1, 1)].TrimEnd() + "…";

    /// <summary>
    /// The table (index) on each of <paramref name="rows"/> rows, -1 for an empty one, with the selected table in the
    /// middle. A list that fills the rows goes round, like the ring; a shorter one shows each table once.
    /// </summary>
    public static int[] Window(int selected, int count, int rows)
    {
        var shown = new int[rows];
        for (var row = 0; row < rows; row++)
        {
            var i = selected + row - rows / 2;
            shown[row] =
                count >= rows ? (i % count + count) % count
                : i >= 0 && i < count ? i
                : -1;
        }

        return shown;
    }
}
