using Godot;
using VrTableManager.Lobby;
using VrTableManager.Services;

namespace VrLobby;

// The selected table's scores under its stats: its own (from the .nv file), and for tables using PINemHi the boards
// PINemHi last downloaded, one at a time.
public sealed partial class Main
{
    const float ScorePageSeconds = 8;
    const int ScoreBoardLines = 10;
    const int LocalScoreSize = 32;
    const int BoardScoreSize = 22;

    // Per table id. .nv files only change while a table runs (StartPlaying drops that table's entry); PINemHi's
    // files can arrive a little after, so a table's boards are read again each time they come round.
    readonly Dictionary<string, IReadOnlyList<LeaderboardPage>> _scorePages = [];
    int _scorePage;
    double _scorePageTime;
    string _scoreTable = "";
    int _scoreRereads; // of a table with no more than one page, waiting for PINemHi's download
    SystemFont? _boardFont;

    /// <summary>
    /// The page showing: Grand Champion and the top four, or one of PINemHi's boards. Read off the main thread (a
    /// map plus up to 128 KB of NVRAM, and PINemHi's files) and remembered per table; nothing for tables with
    /// neither.
    /// </summary>
    void ShowScores(LobbyTable t)
    {
        _scores.Text = "";
        _scoresPanel.Visible = false;
        if (!Settings.LobbyShowTableDetails || t.Engine != VrTableManager.Models.TableManifest.Vpx)
        {
            return;
        }

        if (t.Id != _scoreTable)
        {
            _scoreTable = t.Id;
            _scorePage = 0;
            _scorePageTime = 0;
            _scoreRereads = 0;
        }

        if (_scorePages.TryGetValue(t.Id, out var pages))
        {
            PlaceScores(pages);
            return;
        }

        ReadScores(t);
    }

    void ReadScores(LobbyTable t)
    {
        var id = t.Id;
        var settings = Settings;
        Task.Run(() => Leaderboards.Read(settings, t.Source))
            .ContinueWith(task =>
            {
                if (!IsInstanceValid(this))
                {
                    return;
                }

                var result = task.IsCompletedSuccessfully ? task.Result : [];
                Callable
                    .From(() =>
                    {
                        _scorePages[id] = result;
                        if (Shown.Count > 0 && Shown[Selected].Id == id)
                        {
                            PlaceScores(result);
                        }
                    })
                    .CallDeferred();
            });
    }

    /// <summary>Moves to the next board, when there's more than one (left stick click, Ctrl+L, or every few seconds).</summary>
    public void NextScorePage()
    {
        _scorePageTime = 0;
        if (Shown.Count == 0 || !_scorePages.TryGetValue(Shown[Selected].Id, out var pages))
        {
            return;
        }

        if (pages.Count < 2)
        {
            // PINemHi may still have been downloading this table's boards when they were last read.
            if (_scoreRereads < 8 && Pinemhi.Shows(Settings, Shown[Selected].Source))
            {
                _scoreRereads++;
                ReadScores(Shown[Selected]);
            }

            return;
        }

        _scorePage = (_scorePage + 1) % pages.Count;
        PlaceScores(pages);
        if (_scorePage == 0)
        {
            ReadScores(Shown[Selected]);
        }
    }

    void TickScores(double delta)
    {
        if (_playing || _launching || !Settings.LobbyShowTableDetails)
        {
            return;
        }

        _scorePageTime += delta;
        if (_scorePageTime >= ScorePageSeconds)
        {
            NextScorePage();
        }
    }

    void PlaceScores(IReadOnlyList<LeaderboardPage> pages)
    {
        if (!Settings.LobbyShowTableDetails || pages.Count == 0)
        {
            _scores.Text = "";
            _scoresPanel.Visible = false;
            return;
        }

        var page = pages[_scorePage % pages.Count];
        if (page.Updated == null)
        {
            _scores.Font = _dmdFont;
            _scores.FontSize = LocalScoreSize;
            _scores.Text = string.Join("\n", page.Lines);
        }
        else
        {
            // Columns of a fixed width font; every line padded alike so centred text stays in its columns.
            _boardFont ??= new SystemFont
            {
                FontNames = ["Consolas", "DejaVu Sans Mono", "monospace"],
            };
            var lines = page
                .Lines.Where(l => l.Length > 0 && !l.StartsWith("<<<", StringComparison.Ordinal))
                .Take(ScoreBoardLines)
                .Prepend(page.Title.ToUpperInvariant())
                .ToList();
            var width = lines.Max(l => l.Length);
            _scores.Font = _boardFont;
            _scores.FontSize = BoardScoreSize;
            _scores.Text = string.Join("\n", lines.Select(l => l.PadRight(width, ' ')));
        }

        _scoresPanel.Visible = true;
        // Just under however many lines the stats text wrapped to, on a dark DMD-glass panel so the
        // lamps on the far wall don't run through the dots.
        var statusSize = (_status.Font ?? ThemeDB.FallbackFont).GetMultilineStringSize(
            _status.Text,
            HorizontalAlignment.Center,
            _status.Width,
            _status.FontSize
        );
        _scores.Position =
            _status.Position + Vector3.Down * (statusSize.Y * _status.PixelSize + 0.035f);
        var size =
            (_scores.Font ?? ThemeDB.FallbackFont).GetMultilineStringSize(
                _scores.Text,
                HorizontalAlignment.Center,
                -1,
                _scores.FontSize
            ) * _scores.PixelSize;
        ((QuadMesh)_scoresPanel.Mesh).Size = size + new Vector2(0.06f, 0.025f);
        _scoresPanel.Position = _scores.Position + new Vector3(0, -size.Y / 2, -0.004f);
    }
}
