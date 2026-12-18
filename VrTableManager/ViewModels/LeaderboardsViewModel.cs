using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

/// <summary>Setup → Leaderboards (PINemHi), each table's PINemHi choice, and the table's leaderboards popup.</summary>
public sealed partial class LeaderboardsViewModel(MainViewModel app) : ChildViewModel(app)
{
    bool _loading;

    /// <summary>PINemHi takes part in launches.</summary>
    [ObservableProperty]
    public partial bool Enabled { get; set; }

    /// <summary>For every table, not only those switched on themselves.</summary>
    [ObservableProperty]
    public partial bool AllTables { get; set; }

    [ObservableProperty]
    public partial string Dir { get; set; } = "";

    /// <summary>Off, Left, Right (<see cref="PanelSides"/>).</summary>
    [ObservableProperty]
    public partial int PanelIndex { get; set; }

    [ObservableProperty]
    public partial string AccountName { get; set; } = "";

    /// <summary>Typed only: the stored code is never read back into the window.</summary>
    [ObservableProperty]
    public partial string AccountCode { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool Installed { get; set; }

    /// <summary>Why PINemHi didn't run in the last game (empty when it did).</summary>
    [ObservableProperty]
    public partial string Problem { get; set; } = "";

    /// <summary>Reads what the last game noted; called when the page is shown.</summary>
    public void RefreshProblem() => Problem = Pinemhi.Problem() ?? "";

    [ObservableProperty]
    public partial bool IsInstalling { get; set; }

    /// <summary>Downloads PINemHi into the app's own folder, or points at the copy an earlier download left there.</summary>
    [RelayCommand]
    async Task Install()
    {
        // A copy of the player's own with a program missing (an antivirus) is repaired where it is.
        var dir = !Installed && File.Exists(Pinemhi.IniPath(Dir)) ? Dir : PinemhiSetup.DefaultDir;
        if (Pinemhi.IsInstall(dir))
        {
            Dir = dir;
            return;
        }

        if (
            !await Ui.ConfirmAsync(
                "Install PINemHi",
                $"Download PINemHi (about 11 MB) from pinemhi.com into:\n{dir}\n\n"
                    + "It is a separate free program by its own author. Windows Defender sometimes flags its monitor program, which is common for programs made with AutoHotkey.",
                "Download and install"
            )
        )
        {
            return;
        }

        IsInstalling = true;
        var job = new JobItem("PINemHi");
        App.Downloads.Jobs.Insert(0, job);
        try
        {
            var version = await PinemhiSetup.InstallAsync(
                dir,
                job.ProgressReporter,
                job.Report,
                job.Cts.Token
            );
            Dir = dir;
            job.Finish(
                $"✓ PINemHi {version} installed. Enter your account in Setup → Leaderboards."
            );
        }
        catch (OperationCanceledException) when (job.Cts.IsCancellationRequested)
        {
            job.Finish("Cancelled.", error: true);
        }
        catch (Exception e)
        {
            job.Finish("Failed: " + e.Message, error: true);
            Status = "Couldn't install PINemHi: " + e.Message;
        }
        finally
        {
            IsInstalling = false;
        }
    }

    static readonly string[] PanelSides = [Pinemhi.PanelOff, Pinemhi.PanelLeft, Pinemhi.PanelRight];

    public IReadOnlyList<string> PanelChoices { get; } =
    ["No panel in the table", "Left of the table", "Right of the table"];

    partial void OnEnabledChanged(bool value) => Changed(s => s.PinemhiEnabled = value);

    partial void OnAllTablesChanged(bool value) => Changed(s => s.PinemhiAllTables = value);

    partial void OnPanelIndexChanged(int value)
    {
        if (value >= 0 && value < PanelSides.Length)
        {
            Changed(s => s.PinemhiPanel = PanelSides[value]);
        }
    }

    partial void OnDirChanged(string value)
    {
        Changed(s => s.PinemhiDir = value.Trim());
        ReadInstall();
    }

    void Changed(Action<AppSettings> change)
    {
        if (_loading)
        {
            return;
        }

        SaveSetting(change);
        App.Library.RefreshPinemhi();
    }

    internal override void LoadSettings(AppSettings s)
    {
        _loading = true;
        Enabled = s.PinemhiEnabled;
        AllTables = s.PinemhiAllTables;
        Dir = s.PinemhiDir;
        PanelIndex = Math.Max(0, Array.IndexOf(PanelSides, s.PinemhiPanel));
        _loading = false;
        ReadInstall();
    }

    void ReadInstall()
    {
        RefreshProblem();
        Installed = Pinemhi.IsInstall(Dir);
        AccountCode = "";
        if (!Installed)
        {
            AccountName = "";
            Status =
                Dir.Length == 0
                    ? "Click INSTALL PINEMHI, or choose the folder of a copy you already have."
                : File.Exists(Pinemhi.IniPath(Dir))
                    ? "PINemHi is there but incomplete. Windows Defender may have removed one of its programs; INSTALL PINEMHI or your own download puts it back."
                : "That folder doesn't have PINemHi in it (pinemhi_rom_monitor.exe, pinemhi.ini, romfind.ini…).";
            return;
        }

        try
        {
            var (name, hasCode) = Pinemhi.Account(Dir);
            AccountName = name;
            Status =
                name.Length > 0 && hasCode
                    ? $"Found. Scores are sent as {name}."
                    : "Found. Enter your pinemhi.com name and code below, or create an account to get them.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = "Couldn't read PINemHi's settings: " + e.Message;
        }
    }

    [RelayCommand]
    async Task Browse()
    {
        if (await Ui.PickFolderAsync("Choose the PINemHi folder") is { } dir)
        {
            Dir = dir;
        }
    }

    [RelayCommand]
    void SaveAccount()
    {
        try
        {
            Pinemhi.SetAccount(Dir, AccountName, AccountCode);
            ReadInstall();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = "Couldn't save to PINemHi's settings: " + e.Message;
        }
    }

    // ---- One table ----

    [RelayCommand]
    async Task SetTable(PinemhiChoice choice)
    {
        var item = choice.Item;
        if (item.IsBusy)
        {
            return;
        }

        var before = item.Table.Manifest.Pinemhi;
        item.Table.Manifest.Pinemhi = choice.Use;
        try
        {
            TableInstaller.SaveManifest(item.Table);
        }
        catch (Exception e)
        {
            item.Table.Manifest.Pinemhi = before;
            App.Library.PlayStatus = "Couldn't save the PINemHi choice: " + e.Message;
            return;
        }

        item.RefreshPinemhi(Settings);
        if (
            choice.Use != false
            && item.Table.IsVpx
            && Pinemhi.Unsupported(Settings, item.Table) != null
        )
        {
            // A table PINemHi doesn't take yet: its code for a table without a ROM, if pinemhi.com has it for this game.
            await Task.Run(() => PinemhiRomless.LookupAsync(item.Table.Manifest));
            item.RefreshPinemhi(Settings);
        }

        if (Pinemhi.EnabledFor(Settings, item.Table.Manifest) || !item.Table.IsVpx)
        {
            return;
        }

        // Switched off: its panel comes out now rather than at its next launch.
        item.IsBusy = true;
        try
        {
            if (await Task.Run(() => PinemhiTable.Remove(item.Table.TablePath)))
            {
                App.Library.PlayStatus = $"Took the PINemHi panel out of {item.Title}.";
            }
        }
        catch (Exception e)
        {
            App.Library.PlayStatus =
                $"Couldn't take the PINemHi panel out of {item.Title}: {e.Message}";
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    [RelayCommand]
    async Task Show(InstalledItem item)
    {
        var settings = Settings;
        var pages = await Task.Run(() => Leaderboards.Read(settings, item.Table));
        var footer =
            "World scores come from pinemhi.com, looked up when you open this."
            + (item.PinemhiShown ? " Your PINemHi boards update when you play the table." : "");
        // "24 (Stern 2009)": a name like "24" alone reads as a count under "HIGH SCORES".
        var m = item.Table.Manifest;
        var made = $"{m.Manufacturer} {m.Year}".Trim();
        var title =
            made.Length == 0 || item.Title.Contains('(') ? item.Title : $"{item.Title} ({made})";
        var scores = ScoresViewModel.From(title, pages, footer, world: item.IsVpx);
        var shown = Ui.ShowScoresAsync(scores);
        if (item.IsVpx)
        {
            // Only this table, and only now. Closing the window doesn't wait for the site.
            var lookup = Task.Run(() => WorldScores.LookupAsync(settings, item.Table));
            if (await Task.WhenAny(lookup, shown) == lookup)
            {
                scores.SetWorld(await lookup);
            }
        }

        await shown;
    }
}

/// <summary>A table's PINemHi choice in its menu; null follows the setting for all tables.</summary>
public sealed record PinemhiChoice(InstalledItem Item, string Label, bool? Use);

public sealed partial class InstalledItem
{
    /// <summary>PINemHi is switched on and this is a table it could be set for.</summary>
    [ObservableProperty]
    public partial bool PinemhiAvailable { get; set; }

    /// <summary>The PINEMHI badge: it takes this table's scores.</summary>
    [ObservableProperty]
    public partial bool PinemhiShown { get; set; }

    /// <summary>PINemHi is on for this table, whether or not it can take its scores yet: the badge shows it.</summary>
    [ObservableProperty]
    public partial bool PinemhiOn { get; set; }

    [ObservableProperty]
    public partial string PinemhiBadge { get; set; } = "PINEMHI";

    [ObservableProperty]
    public partial string PinemhiMenuHeader { get; set; } = "";

    [ObservableProperty]
    public partial string PinemhiTip { get; set; } = "";

    public IReadOnlyList<PinemhiChoice> PinemhiChoices =>
        [new(this, "Same as all tables", null), new(this, "On", true), new(this, "Off", false)];

    public void RefreshPinemhi(AppSettings s)
    {
        // A loose table has no vrtm.json of its own to keep a choice in: it follows the setting for all tables.
        PinemhiAvailable = s.PinemhiEnabled && Table is { IsVpx: true, SharedFolder: false };
        var on = Pinemhi.EnabledFor(s, Table.Manifest);
        var why = on ? Pinemhi.Unsupported(s, Table) : null;
        PinemhiShown = on && why == null;
        PinemhiOn = on;
        PinemhiBadge =
            why == null ? "PINEMHI"
            : Pinemhi.IsInstall(s.PinemhiDir) ? "PINEMHI · NOT SUPPORTED"
            : "PINEMHI · NOT SET UP";
        PinemhiMenuHeader = Table.Manifest.Pinemhi switch
        {
            true => "PINemHi: on",
            false => "PINemHi: off",
            null => s.PinemhiAllTables ? "PINemHi: on (all tables)" : "PINemHi: off (all tables)",
        };
        PinemhiTip = why ?? "Sends this table's scores to pinemhi.com";
    }
}
