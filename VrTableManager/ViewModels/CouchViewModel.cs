using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Lobby;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

/// <summary>One list in couch mode. <see cref="Alphabetical"/>: sorted by title, so letters can be jumped between.</summary>
public sealed record CouchRow(string Name, List<InstalledItem> Items, bool Alphabetical = true);

/// <summary>A list's name along the top; the one shown is lit.</summary>
public sealed partial class CouchTab(CouchRow row) : ObservableObject
{
    public CouchRow Row { get; } = row;
    public string Name => Row.Name;

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }
}

/// <summary>
/// Couch mode: the installed tables full screen, one list at a time, to pick and play with a controller, a
/// cabinet's buttons or the keyboard. Nothing is managed here.
/// </summary>
public sealed partial class CouchViewModel(MainViewModel app) : ChildViewModel(app)
{
    /// <summary>How far a letter jump goes in a list that isn't sorted by title.</summary>
    const int Jump = 5;

    // The table each list was left on, by the list's name.
    readonly Dictionary<string, InstalledItem> _picked = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial bool StartHere { get; set; }

    partial void OnStartHereChanged(bool value)
    {
        if (Settings.StartInCouchMode != value)
        {
            SaveSetting(s => s.StartInCouchMode = value);
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<CouchTab> Tabs { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<InstalledItem> Items { get; set; } = [];

    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    /// <summary>The picked table, or null when there are no tables.</summary>
    [ObservableProperty]
    public partial InstalledItem? Selected { get; set; }

    [ObservableProperty]
    public partial string SelectedDetails { get; set; } = "";

    /// <summary>The picture behind everything: the picked table's backglass, or its card picture.</summary>
    [ObservableProperty]
    public partial string? Backdrop { get; set; }

    CouchTab? Current => Tabs.FirstOrDefault(t => t.IsCurrent);

    partial void OnSelectedIndexChanged(int value)
    {
        // -1 while the list is being swapped.
        if (value < 0 || value >= Items.Count)
        {
            return;
        }

        Selected = Items[value];
        if (Current is { } tab)
        {
            _picked[tab.Name] = Selected;
        }
    }

    partial void OnSelectedChanged(InstalledItem? value)
    {
        if (value == null)
        {
            SelectedDetails = "";
            Backdrop = null;
            return;
        }

        var game = App.Catalog.CatalogGame(value.Table.Manifest.GameId);
        SelectedDetails = string.Join(
            "   ·   ",
            new[]
            {
                game?.Manufacturer,
                game?.Year?.ToString(),
                value.PlayInfo,
                value.TopScore,
            }.Where(s => !string.IsNullOrWhiteSpace(s))
        );
        Backdrop =
            value.UserBackglass
            ?? game?.B2sFiles?.Select(f => f.ImgUrl)
                .FirstOrDefault(u => !string.IsNullOrWhiteSpace(u))
            ?? value.ImgUrl;
    }

    [RelayCommand]
    public void Open()
    {
        StartHere = Settings.StartInCouchMode;
        // Still loading at startup: the lists fill when the scan is in.
        if (App.Library.IsLoaded)
        {
            App.Library.RefreshStats(); // the lobby or a table may have changed them
        }
        Show(Current?.Name);
        IsOpen = true;
    }

    [RelayCommand]
    public void Close() => IsOpen = false;

    public void Toggle()
    {
        if (IsOpen)
        {
            Close();
        }
        else
        {
            Open();
        }
    }

    /// <summary>
    /// The lists may have changed (a table was played, installed or made a favourite): shows them again, on the
    /// same list and table where they're still there.
    /// </summary>
    public void Refresh()
    {
        if (IsOpen)
        {
            Show(Current?.Name);
        }
    }

    public string EmptyText =>
        App.Library.IsLoaded ? "No tables installed yet." : "Loading your tables…";

    void Show(string? list)
    {
        OnPropertyChanged(nameof(EmptyText));
        var rows = App.Library.CouchRows();
        var tabs = rows.Select(r => new CouchTab(r)).ToList();
        var tab = tabs.FirstOrDefault(t => t.Name == list) ?? tabs.FirstOrDefault();
        Tabs = tabs;
        Choose(tab);
    }

    [RelayCommand]
    void Choose(CouchTab? tab)
    {
        foreach (var t in Tabs)
        {
            t.IsCurrent = t == tab;
        }

        SelectedIndex = -1;
        if (tab == null)
        {
            Items = [];
            Selected = null;
            return;
        }

        var items = tab.Row.Items;
        var at = _picked.TryGetValue(tab.Name, out var last) ? items.IndexOf(last) : -1;
        Items = items;
        SelectedIndex = Math.Max(0, at);
        // The details can be new even for the same table: it may just have been played.
        OnSelectedChanged(Selected);
    }

    public void Move(int by)
    {
        if (Items.Count > 0)
        {
            SelectedIndex = Math.Clamp(SelectedIndex + by, 0, Items.Count - 1);
        }
    }

    public void MoveList(int by)
    {
        if (Current is { } tab)
        {
            var at = Tabs.ToList().IndexOf(tab) + by;
            Choose(Tabs[(at + Tabs.Count) % Tabs.Count]);
        }
    }

    /// <summary>To the next or previous letter's first table; a few tables on, in a list not sorted by title.</summary>
    public void JumpLetter(int direction)
    {
        if (Current is not { Row.Alphabetical: true } || Selected == null)
        {
            Move(direction * Jump);
            return;
        }

        var letters = Items.Select(i => LobbyNav.LetterOf(i.Title)).ToList();
        var starts = Enumerable
            .Range(0, letters.Count)
            .Where(i => i == 0 || letters[i] != letters[i - 1])
            .ToList();
        SelectedIndex =
            direction > 0
                ? starts.FirstOrDefault(i => i > SelectedIndex, letters.Count - 1)
                : starts.LastOrDefault(i => i < SelectedIndex);
    }

    [RelayCommand]
    public void PlaySelected()
    {
        if (Selected is not { } item)
        {
            return;
        }

        if (item.CanPlay)
        {
            App.Play.PlayCommand.Execute(item);
        }
        else
        {
            App.Status.Text =
                $"{item.Title} didn't finish installing. Leave couch mode and press Reinstall on its card.";
        }
    }

    [RelayCommand]
    public void ToggleFavourite()
    {
        if (Selected is { } item)
        {
            var at = SelectedIndex;
            var list = Current?.Name;
            App.Library.ToggleFavouriteCommand.Execute(item);
            Refresh();
            // Taken out of the favourites list: stay at the same place in it, not back at the start.
            if (Current?.Name == list && !Items.Contains(item))
            {
                Move(at - SelectedIndex);
            }
        }
    }

    public void NextMode()
    {
        var modes = Enum.GetValues<PlayMode>();
        App.Play.SwitchTo(modes[(Array.IndexOf(modes, App.Play.Mode) + 1) % modes.Length]);
    }

    /// <summary>What a button does here (the same buttons that move around the rest of the manager).</summary>
    public void Perform(CabinetAction action)
    {
        switch (action)
        {
            case CabinetAction.PrevTable:
                Move(-1);
                break;
            case CabinetAction.NextTable:
                Move(1);
                break;
            case CabinetAction.PrevLetter:
                MoveList(-1);
                break;
            case CabinetAction.NextLetter:
                MoveList(1);
                break;
            case CabinetAction.PrevTab:
                JumpLetter(-1);
                break;
            case CabinetAction.NextTab:
                JumpLetter(1);
                break;
            case CabinetAction.Play:
                PlaySelected();
                break;
            case CabinetAction.Favourite:
                ToggleFavourite();
                break;
            case CabinetAction.Random:
                NextMode();
                break;
            case CabinetAction.Leave:
                Close();
                break;
        }
    }
}
