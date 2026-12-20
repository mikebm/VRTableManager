using Godot;
using VrTableManager.Lobby;
using VrTableManager.Services;

namespace VrLobby;

/// <summary>
/// The selected table's scores under its stats: its own (from the .nv file), and for tables using PINemHi the boards
/// PINemHi last downloaded, one at a time.
/// </summary>
public sealed class LobbyScores
{
    const float PageSeconds = 8;
    const int BoardLines = 10;
    const int LocalSize = 32;
    const int BoardSize = 22;

    readonly Label3D _label = new();
    readonly MeshInstance3D _panel = new(); // dark DMD glass behind the high scores
    readonly Label3D _status;
    readonly Font? _dmdFont;
    readonly Func<AppSettings> _settings;
    readonly Func<LobbyTable?> _selected;

    // Per table id. .nv files only change while a table runs (Forget drops that table's entry); PINemHi's
    // files can arrive a little after, so a table's boards are read again each time they come round.
    readonly Dictionary<string, IReadOnlyList<LeaderboardPage>> _pages = [];
    int _page;
    double _pageTime;
    string _table = "";
    int _rereads; // of a table with no more than one page, waiting for PINemHi's download
    SystemFont? _boardFont;

    /// <param name="status">The stats label the scores hang under.</param>
    /// <param name="dmdFont">The dot-matrix font for a table's own scores.</param>
    /// <param name="settings">The lobby's settings (read later: they're loaded after the room is built).</param>
    /// <param name="selected">The selected table, or null when the list is empty.</param>
    public LobbyScores(
        Label3D status,
        Font? dmdFont,
        Func<AppSettings> settings,
        Func<LobbyTable?> selected
    )
    {
        _status = status;
        _dmdFont = dmdFont;
        _settings = settings;
        _selected = selected;
    }

    /// <summary>The text label, for the shared styling of the lobby's labels.</summary>
    public Label3D Label => _label;

    public string Text => _label.Text;

    /// <summary>High scores read from the table's PinMAME .nv file, in DMD orange dot-matrix under the stats; placed by <see cref="Show"/>.</summary>
    public void Build(Node parent)
    {
        _label.Font = _dmdFont;
        _label.FontSize = LocalSize;
        _label.Modulate = Palette.Dmd;
        _label.OutlineModulate = Palette.DmdPanel;
        _label.VerticalAlignment = VerticalAlignment.Top;
        _label.Position = _status.Position;
        _panel.Mesh = new QuadMesh();
        _panel.MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = Palette.DmdPanel,
        };
        _panel.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        _panel.Visible = false;
        parent.AddChild(_panel);
    }

    /// <summary>Nothing to show: no scores, no glass behind them.</summary>
    public void Clear()
    {
        _label.Text = "";
        _panel.Visible = false;
    }

    /// <summary>The loading screen takes the place of the scores.</summary>
    public void HideForLoading()
    {
        _label.Visible = false;
        _panel.Visible = false;
    }

    public void ShowAfterLoading() => _label.Visible = true;

    /// <summary>A table starts: its high scores can change while it's played.</summary>
    public void Forget(string tableId) => _pages.Remove(tableId);

    /// <summary>Fetches the community NVRAM maps once a month, in the background; re-reads scores if they just arrived.</summary>
    public void RefreshMaps()
    {
        var had = File.Exists(Path.Combine(HighScores.MapsDir, "index.json"));
        HighScores
            .EnsureMapsAsync(CancellationToken.None)
            .ContinueWith(task =>
            {
                if (
                    had
                    || !task.IsCompletedSuccessfully
                    || !task.Result
                    || !GodotObject.IsInstanceValid(_label)
                )
                {
                    return;
                }

                Callable
                    .From(() =>
                    {
                        _pages.Clear();
                        if (_selected() is { } t)
                        {
                            Show(t);
                        }
                    })
                    .CallDeferred();
            });
    }

    /// <summary>
    /// The page showing: Grand Champion and the top four, or one of PINemHi's boards. Read off the main thread (a
    /// map plus up to 128 KB of NVRAM, and PINemHi's files) and remembered per table; nothing for tables with
    /// neither.
    /// </summary>
    public void Show(LobbyTable t)
    {
        Clear();
        if (
            !_settings().LobbyShowTableDetails
            || t.Engine != VrTableManager.Models.TableManifest.Vpx
        )
        {
            return;
        }

        if (t.Id != _table)
        {
            _table = t.Id;
            _page = 0;
            _pageTime = 0;
            _rereads = 0;
        }

        if (_pages.TryGetValue(t.Id, out var pages))
        {
            Place(pages);
            return;
        }

        Read(t);
    }

    void Read(LobbyTable t)
    {
        var id = t.Id;
        var settings = _settings();
        Task.Run(() => Leaderboards.Read(settings, t.Source))
            .ContinueWith(task =>
            {
                if (!GodotObject.IsInstanceValid(_label))
                {
                    return;
                }

                var result = task.IsCompletedSuccessfully ? task.Result : [];
                Callable
                    .From(() =>
                    {
                        _pages[id] = result;
                        if (_selected()?.Id == id)
                        {
                            Place(result);
                        }
                    })
                    .CallDeferred();
            });
    }

    /// <summary>Moves to the next board, when there's more than one (left stick click, Ctrl+L, or every few seconds).</summary>
    public void NextPage()
    {
        _pageTime = 0;
        if (_selected() is not { } t || !_pages.TryGetValue(t.Id, out var pages))
        {
            return;
        }

        if (pages.Count < 2)
        {
            // PINemHi may still have been downloading this table's boards when they were last read.
            if (_rereads < 8 && Pinemhi.Shows(_settings(), t.Source))
            {
                _rereads++;
                Read(t);
            }

            return;
        }

        _page = (_page + 1) % pages.Count;
        Place(pages);
        if (_page == 0)
        {
            Read(t);
        }
    }

    /// <summary>Turns the page every few seconds.</summary>
    public void Tick(double delta)
    {
        if (!_settings().LobbyShowTableDetails)
        {
            return;
        }

        _pageTime += delta;
        if (_pageTime >= PageSeconds)
        {
            NextPage();
        }
    }

    void Place(IReadOnlyList<LeaderboardPage> pages)
    {
        if (!_settings().LobbyShowTableDetails || pages.Count == 0)
        {
            Clear();
            return;
        }

        var page = pages[_page % pages.Count];
        if (page.Updated == null)
        {
            _label.Font = _dmdFont;
            _label.FontSize = LocalSize;
            _label.Text = string.Join("\n", page.Lines);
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
                .Take(BoardLines)
                .Prepend(page.Title.ToUpperInvariant())
                .ToList();
            var width = lines.Max(l => l.Length);
            _label.Font = _boardFont;
            _label.FontSize = BoardSize;
            _label.Text = string.Join("\n", lines.Select(l => l.PadRight(width, ' ')));
        }

        _panel.Visible = true;
        // Just under however many lines the stats text wrapped to, on a dark DMD-glass panel so the
        // lamps on the far wall don't run through the dots.
        var statusSize = (_status.Font ?? ThemeDB.FallbackFont).GetMultilineStringSize(
            _status.Text,
            HorizontalAlignment.Center,
            _status.Width,
            _status.FontSize
        );
        _label.Position =
            _status.Position + Vector3.Down * (statusSize.Y * _status.PixelSize + 0.035f);
        var size =
            (_label.Font ?? ThemeDB.FallbackFont).GetMultilineStringSize(
                _label.Text,
                HorizontalAlignment.Center,
                -1,
                _label.FontSize
            ) * _label.PixelSize;
        ((QuadMesh)_panel.Mesh).Size = size + new Vector2(0.06f, 0.025f);
        _panel.Position = _label.Position + new Vector3(0, -size.Y / 2, -0.004f);
    }
}
