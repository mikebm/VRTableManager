namespace VrTableManager.ViewModels;

/// <summary>A row of <see cref="IUiHost.CheckListAsync"/>.</summary>
public sealed record CheckRow(string Title, string Detail, bool Ticked);

/// <summary>What the view models need from the window (pickers, dialogs, minimize/restore).</summary>
public interface IUiHost
{
    Task<string?> PickFolderAsync(string title);

    /// <param name="preferredName">A file name to filter to first (e.g. "afm_113b.zip"); <paramref name="pattern"/> stays as the other choice.</param>
    /// <param name="startFolder">Folder the picker opens in, when it exists.</param>
    Task<string?> PickFileAsync(
        string title,
        string pattern,
        string? preferredName = null,
        string? startFolder = null
    );

    /// <param name="okLabel">The button that says yes (most confirmations are for deleting something).</param>
    Task<bool> ConfirmAsync(string title, string message, string okLabel = "Delete");

    /// <summary>Asks for a line of text; null when cancelled.</summary>
    Task<string?> AskTextAsync(
        string title,
        string message,
        string initial,
        string okLabel,
        bool isPassword = false
    );

    /// <summary>Shows a message with several buttons; returns the index pressed, or -1 if the window was closed.</summary>
    /// <param name="details">Optional monospaced text (e.g. log lines) shown in a scrolling box under the message.</param>
    Task<int> ChoiceAsync(string title, string message, string[] buttons, string? details = null);

    /// <summary>
    /// A list with a tick box on each row. Returns the button pressed (-1 if the window was closed) and the ticked
    /// rows. The first button needs a tick.
    /// </summary>
    Task<(int Button, IReadOnlyList<int> Ticked)> CheckListAsync(
        string title,
        string message,
        IReadOnlyList<CheckRow> rows,
        string[] buttons
    );

    /// <summary>A dialog of the window's is open.</summary>
    bool DialogOpen { get; }

    /// <summary>A table's high scores, in a window of their own.</summary>
    Task ShowScoresAsync(ScoresViewModel scores);

    /// <summary>
    /// A list to pick one item from; null when cancelled. With <paramref name="query"/> (not null) a search box
    /// above the list refills it as you type: <paramref name="items"/> gives the list for what's typed ("" with
    /// no box). The first item starts selected.
    /// </summary>
    Task<T?> PickAsync<T>(
        string title,
        string message,
        Func<string, IReadOnlyList<(T Value, string Label)>> items,
        string okLabel,
        string? query = null
    )
        where T : class;
    Task<string?> PickSaveFileAsync(
        string title,
        string suggestedName,
        string pattern,
        string? startFolder = null
    );

    /// <summary>The monitors, in desktop pixels.</summary>
    IReadOnlyList<VrTableManager.Lobby.CabinetScreen> Screens();

    /// <summary>Shows each monitor's number and name on it for a few seconds, to tell which is which.</summary>
    void ShowScreenLabels(IReadOnlyList<VrTableManager.Services.Display> displays);
    void HideForPlay();
    void ShowAfterPlay();
    void OpenExternal(string pathOrUrl);
}
