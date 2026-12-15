using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

/// <summary>One board in the scores window. The world one is filled in once pinemhi.com has answered.</summary>
public sealed partial class ScoreBoard(string tab, string updated, IReadOnlyList<ScoreRow> rows)
    : ObservableObject
{
    public string Tab { get; } = tab;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUpdated))]
    public partial string Updated { get; set; } = updated;

    [ObservableProperty]
    public partial IReadOnlyList<ScoreRow> Rows { get; set; } = rows;

    public bool HasUpdated => Updated.Length > 0;
}

/// <summary>A table's scores window: its boards, one to a tab.</summary>
public sealed record ScoresViewModel(string Table, IReadOnlyList<ScoreBoard> Boards, string Footer)
{
    const string WorldTab = "WORLD TOP 10";

    public bool HasBoards => Boards.Count > 0;
    public bool NoBoards => Boards.Count == 0;
    public bool HasFooter => Footer.Length > 0;

    /// <param name="world">
    /// The table is one to look up: there's a world tab, showing PINemHi's downloaded board until the answer comes.
    /// </param>
    public static ScoresViewModel From(
        string table,
        IReadOnlyList<LeaderboardPage> pages,
        string footer,
        bool world
    )
    {
        List<ScoreBoard> boards =
        [
            .. pages.Select(p => new ScoreBoard(
                // "PINemHi: your best" → "YOUR BEST"; its "world best" is the world tab.
                p.Title == "PINemHi: world best"
                    ? WorldTab
                    : p.Title[(p.Title.IndexOf(':') + 1)..].Trim().ToUpperInvariant(),
                Leaderboards.When(p),
                p.Updated == null ? p.Rows : ScoreRows.Board(p.Lines)
            )),
        ];
        if (world && boards.All(b => b.Tab != WorldTab))
        {
            // Second, after the table's own scores when it has some.
            boards.Insert(
                Math.Min(1, boards.Count),
                new(WorldTab, "", [new("", "Looking it up on pinemhi.com…", "", "")])
            );
        }

        return new(table, boards, footer);
    }

    /// <summary>pinemhi.com's answer; a failure leaves an earlier download on show.</summary>
    public void SetWorld(WorldBoard world)
    {
        if (Boards.FirstOrDefault(b => b.Tab == WorldTab) is not { } board)
        {
            return;
        }

        if (world.Fetched is { } at)
        {
            board.Rows = world.Rows;
            // The game is named: a retheme shows the machine whose ROM it plays.
            board.Updated =
                $"{world.Game} on pinemhi.com, "
                + at.ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
        }
        else if (!board.HasUpdated)
        {
            board.Rows = [new("", world.Note, "", "")];
        }
    }
}
