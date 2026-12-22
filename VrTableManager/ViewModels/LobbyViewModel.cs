using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// The VR lobby: launching it, and Setup → VR lobby.
public sealed partial class LobbyViewModel(MainViewModel app) : ChildViewModel(app)
{
    /// <summary>The VR lobby records a ROM table's music itself, one at a time, when you stop on one that has none yet (the fallback).</summary>
    [ObservableProperty]
    public partial bool LobbyRecordsRomAudio { get; set; }

    /// <summary>The VR lobby plays lobby videos on the playfields of the cabinets in view.</summary>
    [ObservableProperty]
    public partial bool LobbyPlayfieldVideos { get; set; }

    /// <summary>The VR lobby shows a loading screen until the picked table takes the headset over.</summary>
    [ObservableProperty]
    public partial bool LobbyWaitsForTable { get; set; }

    /// <summary>The VR lobby stays open, hidden, while you play, and takes the headset back when the table closes.</summary>
    [ObservableProperty]
    public partial bool LobbyStaysOpen { get; set; }

    /// <summary>The loading screen plays the table's loading video (or the one for every table) on a big screen.</summary>
    [ObservableProperty]
    public partial bool LobbyLoadingVideos { get; set; }

    /// <summary>Every table stands on the generic cabinet in the VR lobby, not the VR cabinet built into its file.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LobbyOwnCabinets))]
    public partial bool LobbyGenericCabinets { get; set; }

    /// <summary>The VR lobby shows table details and high scores below titles.</summary>
    [ObservableProperty]
    public partial bool LobbyShowTableDetails { get; set; }

    public IReadOnlyList<string> PassthroughColourChoices { get; } =
    [.. VrTableManager.Lobby.PassthroughColours.All.Select(c => $"{c.Name} ({c.Hex})")];

    /// <summary>The passthrough background colour, "#RRGGBB": one of the choices, or typed in as red, green and blue.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PassthroughColourIndex))]
    [NotifyPropertyChangedFor(nameof(PassthroughRed))]
    [NotifyPropertyChangedFor(nameof(PassthroughGreen))]
    [NotifyPropertyChangedFor(nameof(PassthroughBlue))]
    public partial string PassthroughColour { get; set; } =
        VrTableManager.Lobby.PassthroughColours.Default;

    partial void OnPassthroughColourChanged(string value) =>
        SaveSetting(s => s.LobbyPassthroughColour = value);

    /// <summary>Which choice the colour is, or -1 (shown as "Custom") when it's none of them.</summary>
    public int PassthroughColourIndex
    {
        get => VrTableManager.Lobby.PassthroughColours.IndexOf(PassthroughColour);
        set
        {
            var colours = VrTableManager.Lobby.PassthroughColours.All;
            if (value >= 0 && value < colours.Count)
            {
                PassthroughColour = colours[value].Hex;
            }
        }
    }

    // The number boxes: null while one is being retyped, which changes nothing.
    public decimal? PassthroughRed
    {
        get => VrTableManager.Lobby.PassthroughColours.Rgb(PassthroughColour).Red;
        set => SetPassthroughRgb(red: value);
    }

    public decimal? PassthroughGreen
    {
        get => VrTableManager.Lobby.PassthroughColours.Rgb(PassthroughColour).Green;
        set => SetPassthroughRgb(green: value);
    }

    public decimal? PassthroughBlue
    {
        get => VrTableManager.Lobby.PassthroughColours.Rgb(PassthroughColour).Blue;
        set => SetPassthroughRgb(blue: value);
    }

    void SetPassthroughRgb(decimal? red = null, decimal? green = null, decimal? blue = null)
    {
        if (red == null && green == null && blue == null)
        {
            return;
        }

        var now = VrTableManager.Lobby.PassthroughColours.Rgb(PassthroughColour);
        PassthroughColour = VrTableManager.Lobby.PassthroughColours.Hex(
            (int)(red ?? now.Red),
            (int)(green ?? now.Green),
            (int)(blue ?? now.Blue)
        );
    }

    /// <summary>
    /// The VR lobby's passthrough switch. It lives in the lobby's state file, not the settings, so it's the same
    /// switch as left grip + Y in the lobby.
    /// </summary>
    [ObservableProperty]
    public partial bool LobbyPassthrough { get; set; }

    partial void OnLobbyPassthroughChanged(bool value)
    {
        if (VrTableManager.Lobby.LobbyState.ReadPassthrough() != value)
        {
            VrTableManager.Lobby.LobbyState.WritePassthrough(value);
        }
    }

    /// <summary>The lobby may have switched it since it was last read.</summary>
    internal void RefreshPassthrough() =>
        LobbyPassthrough = VrTableManager.Lobby.LobbyState.ReadPassthrough() ?? LobbyPassthrough;

    /// <summary>The other choice of the pair on Setup: a table's own VR cabinet when it has one.</summary>
    public bool LobbyOwnCabinets
    {
        get => !LobbyGenericCabinets;
        set => LobbyGenericCabinets = !value;
    }

    partial void OnLobbyGenericCabinetsChanged(bool value) =>
        SaveSetting(s => s.LobbyGenericCabinets = value);

    partial void OnLobbyShowTableDetailsChanged(bool value) =>
        SaveSetting(s => s.LobbyShowTableDetails = value);

    partial void OnLobbyRecordsRomAudioChanged(bool value) =>
        SaveSetting(s => s.LobbyRecordsRomAudio = value);

    partial void OnLobbyPlayfieldVideosChanged(bool value) =>
        SaveSetting(s => s.LobbyPlayfieldVideos = value);

    /// <summary>The VR lobby's cabinets in view show their tables' own 3D toys, and no playfield has parallax.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LobbyParallax))]
    public partial bool LobbyTableToys { get; set; }

    /// <summary>The other choice of the pair on Setup: the lobby video's parallax depth.</summary>
    public bool LobbyParallax
    {
        get => !LobbyTableToys;
        set => LobbyTableToys = !value;
    }

    partial void OnLobbyTableToysChanged(bool value) => SaveSetting(s => s.LobbyTableToys = value);

    partial void OnLobbyWaitsForTableChanged(bool value) =>
        SaveSetting(s => s.LobbyWaitsForTable = value);

    partial void OnLobbyStaysOpenChanged(bool value) => SaveSetting(s => s.LobbyStaysOpen = value);

    partial void OnLobbyLoadingVideosChanged(bool value) =>
        SaveSetting(s => s.LobbyLoadingVideos = value);

    /// <summary>The VR lobby drives the cabinet's feedback (solenoids, lights …) through the player's DOF.</summary>
    [ObservableProperty]
    public partial bool LobbyDof { get; set; }

    /// <summary>Where the lobby found DOF, or that it didn't: read when Setup loads.</summary>
    [ObservableProperty]
    public partial string DofStatusText { get; set; } = "";

    partial void OnLobbyDofChanged(bool value) => SaveSetting(s => s.LobbyDof = value);

    /// <summary>Which effects the lobby fires: "auto", "popper" or "basic" (<see cref="AppSettings.LobbyDofEffects"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DofEffectsAuto))]
    [NotifyPropertyChangedFor(nameof(DofEffectsPopper))]
    [NotifyPropertyChangedFor(nameof(DofEffectsBasic))]
    public partial string LobbyDofEffects { get; set; } = "auto";

    public bool DofEffectsAuto
    {
        get => LobbyDofEffects is not ("popper" or "basic");
        set
        {
            if (value)
            {
                LobbyDofEffects = "auto";
            }
        }
    }

    public bool DofEffectsPopper
    {
        get => LobbyDofEffects == "popper";
        set
        {
            if (value)
            {
                LobbyDofEffects = "popper";
            }
        }
    }

    public bool DofEffectsBasic
    {
        get => LobbyDofEffects == "basic";
        set
        {
            if (value)
            {
                LobbyDofEffects = "basic";
            }
        }
    }

    partial void OnLobbyDofEffectsChanged(string value)
    {
        SaveSetting(s => s.LobbyDofEffects = value);
        DofStatusText = DofStatus(Settings);
    }

    static string DofStatus(AppSettings s)
    {
        if (VrTableManager.Lobby.LobbyDof.Find(s) is not { } dof)
        {
            return "No DOF found: VPX comes with it (plugins\\dof), and there's no DirectOutput.dll registered or in C:\\DirectOutput.";
        }

        if (dof.LibDofConfigDir is { } dir && !VrTableManager.Lobby.LobbyDof.HasLibDofConfig(dir))
        {
            return $"Using {dof}. No DOF config there yet: download your config from the DOF Config Tool and unzip it into that folder.";
        }

        var effects = VrTableManager.Lobby.LobbyDof.ChooseEffects(s, dof);
        return $"Using {dof}.\nEffects: {effects.Why}.";
    }

    internal override void LoadSettings(AppSettings s)
    {
        LobbyDof = s.LobbyDof;
        LobbyDofEffects = string.IsNullOrWhiteSpace(s.LobbyDofEffects) ? "auto" : s.LobbyDofEffects;
        DofStatusText = DofStatus(s);
        LobbyRecordsRomAudio = s.LobbyRecordsRomAudio;
        AttractMusicSeconds = s.AttractSeconds;
        LobbyPlayfieldVideos = s.LobbyPlayfieldVideos;
        LobbyTableToys = s.LobbyTableToys;
        LoadToyCacheSettings(s);
        LobbyWaitsForTable = s.LobbyWaitsForTable;
        LobbyStaysOpen = s.LobbyStaysOpen;
        LobbyLoadingVideos = s.LobbyLoadingVideos;
        LobbyGenericCabinets = s.LobbyGenericCabinets;
        LobbyShowTableDetails = s.LobbyShowTableDetails;
        LoadCabinetModeSettings(s);
        RefreshPassthrough();
        PassthroughColour = s.LobbyPassthroughColour;
        LobbyCabinetCount = s.LobbyCabinetCount;
        LobbyCabinetScale = s.LobbyCabinetScalePercent;
    }

    // ---- VR lobby ------------------------------------------------------------------

    [ObservableProperty]
    public partial bool IsLobbyRunning { get; set; }

    /// <summary>
    /// One click: get Godot (first time), rebuild the lobby if its code changed, start it, and get
    /// out of the way until you're done. The lobby quits while a table runs (handing the headset to
    /// the table) and is restarted afterwards, so this waits until neither is running.
    /// </summary>
    [RelayCommand]
    Task LaunchLobbyAsync() => RunLobbyAsync(CabinetPlay);

    async Task RunLobbyAsync(bool cabinet)
    {
        if (App.Media.IsBatchRecording && App.Media.BatchUsesVpx)
        {
            App.Status.Text =
                "Tables are being recorded in VPX: wait for them, or press STOP, then launch the VR lobby.";
            return;
        }

        if (cabinet && Settings.CabinetUsesVpxFrontend)
        {
            await RunVpxFrontendAsync();
            return;
        }

        if (IsPreparingLobbyTables)
        {
            App.Status.Text =
                "Tables are being prepared for the VR lobby: wait for it, or cancel it under Downloads, then launch.";
            return;
        }

        if (IsGeneratingAttractMusic)
        {
            App.Status.Text =
                "Attract music is being recorded: wait for it, or cancel it under Downloads, then launch the VR lobby.";
            return;
        }

        if (App.Play.IsPatching)
        {
            App.Status.Text =
                "Tables are being patched for VR play: wait for it, then launch the VR lobby.";
            return;
        }

        if (IsLobbyRunning)
        {
            return;
        }

        // One question per launch: preparing the tables first, else the lobby video tip.
        var prepare = await LobbyPrepareTipAsync();
        if (!prepare.Launch || (!prepare.Shown && !await App.Media.LobbyVideoTipAsync()))
        {
            return;
        }

        if (!LobbyRunner.Available)
        {
            App.Status.Text = "Couldn't find the VrLobby folder next to this app.";
            return;
        }
        // Off the UI thread: it runs mklink and copies hostfxr.dll.
        var (dotnetRoot, dotnetError) = await Task.Run(LobbyRunner.Dotnet);
        if (dotnetError != null)
        {
            // Without one Godot opens a black, empty lobby with no error to go on.
            var missing = new JobItem("VR lobby");
            App.Downloads.Jobs.Insert(0, missing);
            missing.Finish(dotnetError, error: true);
            App.Status.Text = "";
            return;
        }
        // The cabinet lobby is flat: no headset to ask about.
        if (!cabinet && !await App.Play.EnsureHeadsetAsync())
        {
            App.Status.Text = "";
            return;
        }

        IsLobbyRunning = true;
        // Listed under Downloads only while it's being prepared (first-time Godot download, a rebuild) or if it
        // fails: once the lobby is up there's nothing to follow, and a finished entry would need clearing.
        var job = new JobItem("VR lobby");
        App.Downloads.Jobs.Insert(0, job);
        var hidden = false;
        try
        {
            var program = await LobbyRunner.PrepareAsync(
                dotnetRoot,
                job.ProgressReporter,
                job.Report,
                job.Cts.Token
            );
            if (LobbyRunner.IsRunning(program))
            {
                App.Downloads.Jobs.Remove(job);
                App.Status.Text = "The lobby is already open.";
                return;
            }
            using var lobby = LobbyRunner.Start(program, dotnetRoot, cabinet);
            App.Downloads.Jobs.Remove(job);
            App.Status.Text = cabinet
                ? "Cabinet lobby running. This window comes back when you quit the lobby."
                : "VR lobby running. Put your headset on; this window comes back when you quit the lobby.";
            Ui.HideForPlay();
            hidden = true;
            await WaitForLobbySessionAsync(lobby, program.ProcessName);
            App.Status.Text = "Back from the VR lobby.";
        }
        catch (OperationCanceledException)
        {
            App.Downloads.Jobs.Remove(job);
            App.Status.Text = "VR lobby cancelled.";
        }
        catch (Exception e)
        {
            job.Finish("Couldn't start the lobby: " + e.Message, error: true);
            App.Status.Text = "";
        }
        finally
        {
            IsLobbyRunning = false;
            if (hidden)
            {
                Ui.ShowAfterPlay();
            }

            App.Library.RefreshStats(); // favourites and plays may have changed in the lobby
            RefreshPassthrough();
        }
    }

    /// <summary>Waits for the lobby to exit, then keeps waiting while a table it launched (and the lobby it restarts) runs.</summary>
    static async Task WaitForLobbySessionAsync(
        System.Diagnostics.Process lobby,
        string godotProcessName
    )
    {
        var lobbyStarted = lobby.StartTime;
        await lobby.WaitForExitAsync();
        var self = Environment.ProcessId;
        bool StartedSinceLobby(System.Diagnostics.Process p)
        {
            try
            {
                return p.Id != self && p.StartTime >= lobbyStarted;
            }
            catch
            {
                return false;
            }
        }
        bool Busy() =>
            System.Diagnostics.Process.GetProcessesByName(godotProcessName).Length > 0
            // "VrTableManager.exe --play …" is how the lobby launches a table (another manager window
            // you opened yourself started earlier, so it doesn't count).
            || System
                .Diagnostics.Process.GetProcessesByName("VrTableManager")
                .Any(StartedSinceLobby);
        // Allow a few seconds for the hand-over between the lobby quitting and the table (or lobby) starting.
        var idleSince = DateTime.UtcNow;
        while (DateTime.UtcNow - idleSince < TimeSpan.FromSeconds(4))
        {
            await Task.Delay(500);
            if (Busy())
            {
                idleSince = DateTime.UtcNow;
            }
        }
    }

    // ---- Loading video: every table (Setup → VR lobby) ----

    /// <summary>"Loading video for every table: 24 s, with sound" or "None…".</summary>
    [ObservableProperty]
    public partial string DefaultLoadingVideoText { get; set; } = "";

    [ObservableProperty]
    public partial bool HasDefaultLoadingVideo { get; set; }

    internal void RefreshDefaultLoadingVideo()
    {
        var v = LoadingVideo.In(LoadingVideo.DefaultFolder);
        HasDefaultLoadingVideo = v != null;
        DefaultLoadingVideoText =
            v == null
                ? "None: tables with no loading video show only the table and its lamps."
                : $"{v.Info.Frames / (double)v.Info.Fps:0.#} s, {v.Info.Width}×{v.Info.Height}, "
                    + (v.Audio != null ? "with sound." : "no sound.")
                    + " Plays for every table that has none.";
    }

    [RelayCommand]
    async Task ChooseDefaultLoadingVideo()
    {
        if (
            await App.Media.PickLoadingVideoAsync("Choose a loading video for every table")
            is not { } pick
        )
        {
            return;
        }

        await App.Media.MakeLoadingVideoAsync(
            pick.File,
            pick.QuarterTurns,
            LoadingVideo.DefaultFolder,
            "every table",
            "while a table with no loading video starts"
        );
        RefreshDefaultLoadingVideo();
    }

    [RelayCommand]
    async Task RotateDefaultLoadingVideo()
    {
        await App.Media.RotateLoadingVideoAsync(
            LoadingVideo.DefaultFolder,
            "every table",
            "while a table with no loading video starts"
        );
        RefreshDefaultLoadingVideo();
    }

    [RelayCommand]
    void RemoveDefaultLoadingVideo()
    {
        try
        {
            LoadingVideo.Remove(LoadingVideo.DefaultFolder);
        }
        catch (Exception e)
        {
            App.Status.Text = "Couldn't remove the loading video: " + e.Message;
        }
        RefreshDefaultLoadingVideo();
    }
}
