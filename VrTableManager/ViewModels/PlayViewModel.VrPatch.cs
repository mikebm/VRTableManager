using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// The VR patch list: the tables that need the patch (VrPatch), shown after tables are copied or installed and from
// Setup, so it isn't only asked about one table at a time at Play.
public sealed partial class PlayViewModel
{
    /// <summary>Table files or folders copied or installed since the last list.</summary>
    readonly HashSet<string> _patchQueue = new(StringComparer.OrdinalIgnoreCase);
    bool _patchListBusy;
    bool _patchRetryWaiting;

    /// <summary>Tables being patched now: they can't be played meanwhile.</summary>
    readonly HashSet<string> _patching = new(StringComparer.OrdinalIgnoreCase);

    internal bool IsPatching => _patching.Count > 0;

    /// <summary>What checking is doing or found, under Setup's button.</summary>
    [ObservableProperty]
    public partial string VrPatchStatus { get; set; } = "";

    /// <summary>On while tables are copied, until the offer to link them has been answered.</summary>
    internal bool HoldVrPatchCheck { get; set; }

    /// <summary>Adds a table file or folder to the next list.</summary>
    internal void QueueVrPatchCheck(string tableOrFolder)
    {
        if (Settings.OfferTableFixes)
        {
            _patchQueue.Add(tableOrFolder);
            CheckQueuedVrPatchesSoon();
        }
    }

    /// <summary>
    /// Shows the list for what's queued, once nothing else is going on. Posted at idle priority: a table's install
    /// starts its ROM download just after it finishes, and that's waited for too.
    /// </summary>
    internal void CheckQueuedVrPatchesSoon() =>
        Dispatcher.UIThread.Post(
            () => _ = CheckQueuedVrPatchesAsync(),
            DispatcherPriority.ApplicationIdle
        );

    async Task CheckQueuedVrPatchesAsync()
    {
        if (_patchQueue.Count == 0)
        {
            return;
        }

        if (
            _patchListBusy
            || HoldVrPatchCheck
            || TableInUse
            || App.Downloads.RunningJobCount > 0
            || App.Status.AnyBusy
            || App.Couch.IsOpen
            || Ui.DialogOpen
        )
        {
            RetryQueuedVrPatchesLater();
            return;
        }

        var queued = _patchQueue.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _patchQueue.Clear();
        await ShowVrPatchListAsync(queued);
        // Anything installed while the list was open.
        CheckQueuedVrPatchesSoon();
    }

    void RetryQueuedVrPatchesLater()
    {
        if (_patchRetryWaiting)
        {
            return;
        }

        _patchRetryWaiting = true;
        DispatcherTimer.RunOnce(
            () =>
            {
                _patchRetryWaiting = false;
                CheckQueuedVrPatchesSoon();
            },
            TimeSpan.FromSeconds(3)
        );
    }

    /// <summary>A table or the VR lobby is starting or running.</summary>
    bool TableInUse => _starting || TableRunning || App.Lobby.IsLobbyRunning;

    /// <summary>Setup's button: every table, including ones you said not to ask about (unticked).</summary>
    [RelayCommand]
    async Task CheckAllForVrPatch()
    {
        if (_patchListBusy)
        {
            return;
        }

        if (TableInUse)
        {
            VrPatchStatus = "Close the table or the VR lobby first.";
            return;
        }

        if (!VrDmdFix.EngineSupportsFix(VpxSetup.InstalledVersion(Settings)))
        {
            VrPatchStatus = "The VR patch needs VPX 10.9 or later.";
            return;
        }

        await ShowVrPatchListAsync(null);
    }

    /// <param name="only">Table files or folders to check, leaving out declined ones; null for every table.</param>
    async Task ShowVrPatchListAsync(HashSet<string>? only)
    {
        _patchListBusy = true;
        try
        {
            VrPatchStatus = "Checking tables for the VR patch…";
            var declined = Settings.DmdFixDeclined.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var progress = new Progress<string>(text =>
            {
                if (_patchListBusy)
                {
                    VrPatchStatus = text;
                }
            });
            var (found, unchecked_) = await Task.Run(() =>
                FindVrPatches(only, declined, progress)
            );
            var notChecked =
                unchecked_.Count > 0 ? $"Couldn't check: {string.Join(", ", unchecked_)}." : "";
            VrPatchStatus = notChecked;
            if (found.Count == 0)
            {
                if (only == null)
                {
                    await Ui.ChoiceAsync(
                        "No tables need the VR patch",
                        (
                            unchecked_.Count == 0
                                ? "No installed table needs a patch to show its backglass or DMD in VR."
                                : "None of the tables that could be checked needs the patch. " + notChecked
                        ),
                        ["OK"]
                    );
                }

                return;
            }

            // A panel filling the whole front changes how the cabinet looks: ticked by hand.
            var rows = found
                .Select(f =>
                {
                    var whole = f.Parts.Any(p => p.WholeFront);
                    var no = declined.Contains(f.Table.TablePath);
                    return new CheckRow(
                        f.Table.Manifest.GameName,
                        VrPatch.Describe(f.Parts)
                            + (whole ? ". This changes how the cabinet looks" : "")
                            + (no ? ". You chose not to patch it" : ""),
                        !whole && !no
                    );
                })
                .ToList();
            var count = found.Count == 1 ? "1 table needs" : $"{found.Count} tables need";
            var (button, ticked) = await Ui.CheckListAsync(
                $"{count} a patch for VR play",
                "Without the patch, the backglass or DMD won't show on the cabinet in VR. It's only needed for VR "
                    + "play.\n\nThe patch changes the table file. The original is kept, and the table's MORE menu "
                    + "can put it back."
                    + (notChecked.Length > 0 ? "\n\n" + notChecked : ""),
                rows,
                ["PATCH SELECTED", "NOT NOW", "DON'T ASK FOR ANY OF THESE"]
            );
            if (button == 0)
            {
                await ApplyVrPatchesAsync([.. ticked.Select(i => found[i].Table)]);
            }
            else if (button == 2)
            {
                foreach (var (table, _) in found)
                {
                    if (!declined.Contains(table.TablePath))
                    {
                        Settings.DmdFixDeclined.Add(table.TablePath);
                    }

                    if (ItemFor(table) is { } item)
                    {
                        item.DmdFixDeclined = true;
                    }
                }

                Settings.Save();
            }
        }
        catch (Exception e)
        {
            VrPatchStatus = "Couldn't check tables for the VR patch: " + e.Message;
        }
        finally
        {
            _patchListBusy = false;
        }
    }

    (
        List<(InstalledTable Table, IReadOnlyList<VrDmdFix.Flasher> Parts)> Found,
        List<string> Unchecked
    ) FindVrPatches(HashSet<string>? only, HashSet<string> declined, IProgress<string> progress)
    {
        var found = new List<(InstalledTable, IReadOnlyList<VrDmdFix.Flasher>)>();
        var failed = new List<string>();
        var tables = TableInstaller
            .Scan(Settings)
            .Where(t =>
                only == null
                || !declined.Contains(t.TablePath)
                    && (only.Contains(t.TablePath) || only.Contains(t.Folder))
            )
            .ToList();
        var done = 0;
        foreach (var table in tables)
        {
            progress.Report(
                $"Checking {table.Manifest.GameName} for the VR patch ({++done} of {tables.Count})…"
            );
            try
            {
                if (VrPatch.Needed(Settings, table) is { Count: > 0 } parts)
                {
                    found.Add((table, parts));
                }
            }
            catch (Exception e)
            {
                // One unreadable table or pack doesn't stop the rest.
                PlaySession.Log($"{table.TablePath}: couldn't check for the VR patch: {e.Message}");
                failed.Add(table.Manifest.GameName);
            }
        }

        return (
            [.. found.OrderBy(f => f.Item1.Manifest.GameName, StringComparer.OrdinalIgnoreCase)],
            failed
        );
    }

    InstalledItem? ItemFor(InstalledTable table) =>
        App.Library.AllInstalled.FirstOrDefault(i =>
            string.Equals(i.Table.TablePath, table.TablePath, StringComparison.OrdinalIgnoreCase)
        );

    async Task ApplyVrPatchesAsync(List<InstalledTable> tables)
    {
        var job = new JobItem("Patching tables for VR play");
        App.Downloads.Jobs.Insert(0, job);
        var patched = 0;
        var failed = new List<string>();
        foreach (var table in tables)
        {
            if (job.Cts.IsCancellationRequested)
            {
                break;
            }

            var name = table.Manifest.GameName;
            if (TableInUse || !App.Status.TryBeginBusy(table.TablePath))
            {
                failed.Add(
                    $"{name}: {(TableInUse ? "a table or the VR lobby is running" : "it has another job running")}"
                );
                // Listed again once it's free.
                QueueVrPatchCheck(table.TablePath);
                continue;
            }

            _patching.Add(table.TablePath);

            try
            {
                job.Report($"Patching {name}…");
                if ((await Task.Run(() => VrPatch.Apply(Settings, table))).Count == 0)
                {
                    continue;
                }

                patched++;
                Settings.DmdFixDeclined.RemoveAll(p =>
                    string.Equals(p, table.TablePath, StringComparison.OrdinalIgnoreCase)
                );
                if (ItemFor(table) is { } item)
                {
                    item.HasDmdFix = true;
                    item.DmdFixDeclined = false;
                }
            }
            catch (Exception e)
            {
                failed.Add($"{name}: {e.Message}");
            }
            finally
            {
                _patching.Remove(table.TablePath);
                App.Status.EndBusy(table.TablePath);
            }
        }

        Settings.Save();
        job.Finish(
            (job.Cts.IsCancellationRequested ? "Cancelled. " : "✓ ")
                + $"Patched {patched} table{(patched == 1 ? "" : "s")} for VR play."
                + (failed.Count > 0 ? $" Not patched: {string.Join("; ", failed)}" : ""),
            error: failed.Count > 0
        );
    }
}
