namespace VrTableManager.Services;

/// <summary>
/// The settings in PINemHi's own pinemhi.ini that Setup → Leaderboards lets the player change, so they needn't edit the
/// file: which score lists its popup shows and how many scores, the friends whose scores it lists, and its hotkeys.
/// </summary>
public static class PinemhiOptions
{
    public const int MaxFriends = 9;
    public const int MaxTop = 99;

    /// <summary>[online]: the lists the popup can show (1 on, 0 off).</summary>
    public static readonly (string Key, string Label)[] Lists =
    [
        ("personal_scores", "Your top scores on the table"),
        ("personal_special_scores", "Your special scores on the table"),
        ("best_scores", "The best scores on the table"),
        ("friend_scores", "Best scores from you and your friends"),
        ("cup_scores", "Cup standings and your place in them"),
        ("badges", "Badges you've earned on the table"),
    ];

    /// <summary>[online]: how the dates on the lists are shown (1 on, 0 off).</summary>
    public static readonly (string Key, string Label)[] Dates =
    [
        ("nodatetime", "Scores without date and time"),
        ("notime", "Scores without the time"),
    ];

    /// <summary>[keys]: PINemHi's hotkeys (a letter, F5, Joy1…).</summary>
    public static readonly (string Key, string Label)[] Keys =
    [
        ("key", "Show the popup, press again for the next list (in a game)"),
        ("challengekey", "Start the challenges (outside a game)"),
        ("weeklychallengekey", "The week's challenge and its standings"),
        ("5min_key", "5-minute mode on or off (outside a game)"),
        ("send_button", "Send the score now, without quitting the table"),
        ("pinupsystem_exit_key", "The exit key of PinUP System, if that's your front end"),
    ];

    public static string Get(string dir, string section, string key) =>
        Pinemhi.Setting(dir, section, key);

    public static string Friend(string dir, int slot) => Get(dir, "friends", $"friend{slot}");

    /// <summary>The number of scores each list shows, or null when the file has none a person would accept.</summary>
    public static int? ParseTop(string text) =>
        int.TryParse(text.Trim(), out var n) && n is >= 1 and <= MaxTop ? n : null;

    /// <summary>A friend's name as the file can hold it: one line, with nothing that reads as a comment or a value.</summary>
    public static string CleanName(string name) =>
        new string(
            name.Where(c => !char.IsControl(c) && c is not ('=' or ';' or '[' or ']')).ToArray()
        ).Trim();

    /// <summary>A hotkey as the file can hold it: one word.</summary>
    public static string CleanKey(string key) =>
        new string(
            key.Where(c => !char.IsControl(c) && c is not ('=' or ';' or '[' or ']')).ToArray()
        ).Trim();

    /// <summary>
    /// Writes the lists, dates and number of scores, the friends (the ones left blank are emptied) and, unless
    /// <paramref name="keys"/> is null, the hotkeys. A key left empty keeps the one the file has.
    /// </summary>
    public static void Save(
        string dir,
        IReadOnlyDictionary<string, bool> online,
        int top,
        IReadOnlyList<string> friends,
        IReadOnlyDictionary<string, string>? keys
    )
    {
        List<(string, string)> values =
        [
            .. online.Select(x => (x.Key, x.Value ? "1" : "0")),
            ("top", top.ToString()),
        ];
        Pinemhi.SetSettings(dir, "online", values);

        // A name only once, and in its own slot from the top: the file has no gaps for the program to stumble on.
        var names = friends
            .Select(CleanName)
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxFriends)
            .ToList();
        Pinemhi.SetSettings(
            dir,
            "friends",
            Enumerable
                .Range(1, MaxFriends)
                .Select(i => ($"friend{i}", i <= names.Count ? names[i - 1] : ""))
        );

        if (keys != null)
        {
            Pinemhi.SetSettings(
                dir,
                "keys",
                keys.Select(x => (x.Key, CleanKey(x.Value))).Where(x => x.Item2.Length > 0)
            );
        }
    }
}
