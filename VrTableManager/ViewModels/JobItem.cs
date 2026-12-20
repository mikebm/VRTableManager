using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

public sealed partial class JobItem : ObservableObject
{
    public JobItem(string title) => Title = title;

    public string Title { get; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Queued";

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial bool IsIndeterminate { get; set; } = true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRunning))]
    public partial bool IsDone { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRunning))]
    public partial bool IsError { get; set; }

    public CancellationTokenSource Cts { get; } = new();

    /// <summary>Short unique id (names this job's temporary download folder).</summary>
    public string Id { get; } = Guid.NewGuid().ToString("N")[..10];

    bool IsFinished => IsDone || IsError;

    /// <summary>
    /// Thread-safe status update (browser and download callbacks run off the UI thread). Applied at
    /// once on the UI thread, so a queued update can't land after the final "Installed" message;
    /// ignored once the job has finished.
    /// </summary>
    public void Report(string status) =>
        OnUi(() =>
        {
            if (!IsFinished)
            {
                Status = status;
            }
        });

    public IProgress<double> ProgressReporter =>
        new Progress<double>(p =>
            OnUi(() =>
            {
                if (IsFinished)
                {
                    return;
                }

                IsIndeterminate = false;
                Progress = p * 100;
            })
        );

    /// <summary>Marks the job finished: final message, progress bar full and stopped.</summary>
    public void Finish(string status, bool error = false) =>
        OnUi(() =>
        {
            Status = status;
            IsIndeterminate = false;
            Progress = 100;
            if (error)
            {
                IsError = true;
            }
            else
            {
                IsDone = true;
            }

            if (!error)
            {
                Succeeded?.Invoke(this);
            }
        });

    /// <summary>Raised on the UI thread when the job finishes without an error.</summary>
    public event Action<JobItem>? Succeeded;

    readonly List<string> _sourceFiles = [];

    /// <summary>A file this job took from outside its own folder (the copy your browser saved).</summary>
    public void AddSourceFile(string path)
    {
        lock (_sourceFiles)
        {
            _sourceFiles.Add(path);
        }
    }

    /// <summary>The files from <see cref="AddSourceFile"/>, handed over once.</summary>
    public List<string> TakeSourceFiles()
    {
        lock (_sourceFiles)
        {
            var l = _sourceFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _sourceFiles.Clear();
            return l;
        }
    }

    /// <summary>Still working (not done, failed or cancelled): CANCEL shows; once finished, ✕ takes it off the list.</summary>
    public bool IsRunning => !IsDone && !IsError;

    static void OnUi(Action a)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            a();
        }
        else
        {
            Dispatcher.UIThread.Post(a);
        }
    }

    [RelayCommand]
    void Cancel() => Cts.Cancel();

    // ---- Waiting for you to download in your browser (AssistedDownloader) ----

    /// <summary>The file page you're downloading from in your browser; null when not waiting on you.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsWaitingForUser))]
    public partial string? WaitingUrl { get; set; }

    /// <summary>The page has several files to take (a ROM page): show DONE.</summary>
    [ObservableProperty]
    public partial bool WaitingForMany { get; set; }
    public bool IsWaitingForUser => WaitingUrl != null;

    /// <summary>Names the downloaded file may carry (the game, its ROMs, "pup"): tells files apart when several jobs wait.</summary>
    public IReadOnlyList<string> FileNames { get; init; } = [];

    /// <summary>The file types this job takes (".vpx", ".zip" …); empty for any.</summary>
    public IReadOnlyList<string> FileTypes { get; init; } = [];

    /// <summary>Only take a file whose name carries one of <see cref="FileNames"/> (ROMs: any other set is another table's).</summary>
    public bool NamesMustMatch { get; init; }

    public sealed record Handoff(string? File, bool Done);

    readonly object _handoffLock = new();
    Handoff? _handoff;
    TaskCompletionSource _handoffArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes when you point at a file or press DONE.</summary>
    public Task HandoffArrived
    {
        get
        {
            lock (_handoffLock)
            {
                return _handoffArrived.Task;
            }
        }
    }

    public void BeginWaiting(string url, bool many) =>
        OnUi(() =>
        {
            WaitingUrl = url;
            WaitingForMany = many;
        });

    public void EndWaiting() =>
        OnUi(() =>
        {
            WaitingUrl = null;
            WaitingForMany = false;
        });

    /// <summary>A file you saved somewhere other than the Downloads folder.</summary>
    public void HandOff(string file) => SetHandoff(new Handoff(file, false));

    public Handoff? TakeHandoff()
    {
        lock (_handoffLock)
        {
            var h = _handoff;
            if (h == null)
            {
                return null;
            }

            _handoff = null;
            _handoffArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return h;
        }
    }

    void SetHandoff(Handoff h)
    {
        lock (_handoffLock)
        {
            _handoff = h;
            _handoffArrived.TrySetResult();
        }
    }

    [RelayCommand]
    void OpenWaitingPage()
    {
        if (WaitingUrl is { } url)
        {
            try
            {
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }
                );
            }
            catch { }
        }
    }

    [RelayCommand]
    void DoneWaiting() => SetHandoff(new Handoff(null, true));
}
