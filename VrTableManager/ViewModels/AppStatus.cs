using CommunityToolkit.Mvvm.ComponentModel;

namespace VrTableManager.ViewModels;

/// <summary>
/// What the whole app shares about the running work: the status line My Tables and couch mode show, and the gate
/// that keeps two jobs off the same table. The view models write to it through <see cref="MainViewModel.Status"/>.
/// </summary>
public sealed partial class AppStatus : ObservableObject
{
    /// <summary>The status line: what the last action did, or why it didn't.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = "";

    /// <summary>Tables with a ROM fetch, update, reinstall or media job running (by table path).</summary>
    readonly HashSet<string> _busyTables = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised with the table path and whether it is now busy, so the table's card can grey its buttons.</summary>
    internal event Action<string, bool>? BusyChanged;

    /// <summary>Claims the table for a job. False when another job already has it.</summary>
    internal bool TryBeginBusy(string tablePath)
    {
        if (!_busyTables.Add(tablePath))
        {
            return false;
        }

        BusyChanged?.Invoke(tablePath, true);
        return true;
    }

    internal void EndBusy(string tablePath)
    {
        _busyTables.Remove(tablePath);
        BusyChanged?.Invoke(tablePath, false);
    }

    internal bool IsBusy(string tablePath) => _busyTables.Contains(tablePath);

    internal bool AnyBusy => _busyTables.Count > 0;
}
