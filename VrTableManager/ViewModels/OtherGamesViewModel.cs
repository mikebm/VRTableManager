using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// Setup → Future Pinball and Pinball FX / Pinball M through UEVR.
public sealed partial class OtherGamesViewModel(MainViewModel app) : ChildViewModel(app)
{
    // ---- Future Pinball ----

    [ObservableProperty]
    public partial string FpDir { get; set; } = "";

    [ObservableProperty]
    public partial string FpPupVideosDir { get; set; } = "";

    [ObservableProperty]
    public partial string FpPupStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool FpRunAsAdmin { get; set; }

    [ObservableProperty]
    public partial bool ApplyFpRecommendedSettings { get; set; }

    [ObservableProperty]
    public partial bool ShowRestoreFpSetup { get; set; }

    [ObservableProperty]
    public partial string FpSettingsStatus { get; set; } = "";

    [ObservableProperty]
    public partial string FpBamProfilesStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowInstallFpBamProfiles { get; set; }

    [ObservableProperty]
    public partial string FpStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowInstallFuturePinball { get; set; }

    [ObservableProperty]
    public partial bool ShowInstallBamOpenVr { get; set; }

    [ObservableProperty]
    public partial bool ShowOpenFuturePinball { get; set; }

    [ObservableProperty]
    public partial bool ShowInstallPinupPlayer { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallFpBamProfilesCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallFuturePinballCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallBamOpenVrCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallPinupPlayerCommand))]
    public partial bool IsInstallingFp { get; set; }

    // ---- Pinball FX and Pinball M (UEVR) ----

    [ObservableProperty]
    public partial string UevrDir { get; set; } = "";

    [ObservableProperty]
    public partial string PfxStatus { get; set; } = "";

    partial void OnFpDirChanged(string value)
    {
        SaveSetting(s => s.FpDir = value);
        App.RefreshSetupStatus();
        App.Library.RefreshInstalled();
    }

    partial void OnUevrDirChanged(string value)
    {
        SaveSetting(s => s.UevrDir = value);
        App.RefreshSetupStatus();
        App.Library.RefreshInstalled();
    }

    partial void OnFpRunAsAdminChanged(bool value) => SaveSetting(s => s.FpRunAsAdmin = value);

    partial void OnApplyFpRecommendedSettingsChanged(bool value)
    {
        SaveSetting(s => s.ApplyFpRecommendedSettings = value);
        FpSettingsStatus =
            value ? "Recommended desktop/VR settings will be applied before each table launch."
            : FuturePinballProfile.HasOriginalBackup
                ? "Recommended launch settings are off. You can still restore the original registry values."
            : "Recommended Future Pinball settings are off.";
    }

    partial void OnFpPupVideosDirChanged(string value)
    {
        SaveSetting(s => s.FpPupVideosDir = value);
        App.RefreshSetupStatus();
        App.Library.RefreshInstalled();
    }

    partial void OnApplyPinballUevrProfileChanged(bool value)
    {
        SaveSetting(s => s.ApplyPinballUevrProfile = value);
        App.RefreshSetupStatus();
    }

    partial void OnZenQuestControllersChanged(bool value)
    {
        SaveSetting(s => s.ZenQuestControllers = value);
        OnPropertyChanged(nameof(PinballProfileSummary));
        App.RefreshSetupStatus();
    }

    partial void OnShowZenReminderChanged(bool value) =>
        SaveSetting(s => s.ShowZenReminder = value);

    public static string[] ZenRuntimeChoices { get; } =
    ["OpenXR (recommended)", "OpenVR (SteamVR)", "Choose in UEVR's window each time"];

    static readonly string[] ZenRuntimeValues = ["OpenXR", "OpenVR", "Ask"];

    partial void OnZenRuntimeIndexChanged(int value)
    {
        if (value >= 0 && value < ZenRuntimeValues.Length)
        {
            SaveSetting(s => s.ZenRuntime = ZenRuntimeValues[value]);
        }
    }

    static readonly int[] ResolutionValues = [0, 70, 85, 100, 120, 135, 150];
    public static string[] ZenResolutionChoices { get; } =
    ["As UEVR has it", "70%", "85%", "100%", "120%", "135%", "150%"];

    static readonly string[] AntiAliasingValues =
    ["", "off", "fxaa", "taa", "dlaa", "dlss-quality", "dlss-balanced", "dlss-performance"];
    public static string[] ZenAntiAliasingChoices { get; } =
    ["The game's setting", "Off", "FXAA", "TAA", "DLAA (NVIDIA RTX)", "DLSS Quality (NVIDIA RTX)", "DLSS Balanced (NVIDIA RTX)", "DLSS Performance (NVIDIA RTX)"];

    static readonly string[] SharpeningValues = ["", "0", "0.5", "1", "1.5"];
    public static string[] ZenSharpeningChoices { get; } =
    ["The game's setting", "Off", "Light", "Medium", "Strong"];

    partial void OnZenResolutionIndexChanged(int value)
    {
        if (value >= 0 && value < ResolutionValues.Length)
        {
            SaveSetting(s => s.ZenVrResolution = ResolutionValues[value]);
        }
    }

    partial void OnZenAntiAliasingIndexChanged(int value)
    {
        if (value >= 0 && value < AntiAliasingValues.Length)
        {
            SaveSetting(s => s.ZenAntiAliasing = AntiAliasingValues[value]);
        }
    }

    partial void OnZenSharpeningIndexChanged(int value)
    {
        if (value >= 0 && value < SharpeningValues.Length)
        {
            SaveSetting(s => s.ZenSharpening = SharpeningValues[value]);
        }
    }

    partial void OnZenSteadyCameraChanged(bool value)
    {
        SaveSetting(s => s.ZenSteadyCamera = value);
        ScriptsChanged();
    }

    partial void OnZenTableDetectionChanged(bool value)
    {
        SaveSetting(s => s.ZenTableDetection = value);
        ScriptsChanged();
    }

    partial void OnZenTableInventoryChanged(bool value)
    {
        SaveSetting(s => s.ZenTableInventory = value);
        ScriptsChanged();
    }

    void ScriptsChanged()
    {
        App.RefreshSetupStatus();
    }

    partial void OnZenCameraKeysChanged(bool value) => SaveSetting(s => s.ZenCameraKeys = value);

    partial void OnZenVrPanelsChanged(bool value)
    {
        SaveSetting(s => s.ZenVrPanels = value);
        if (!value)
        {
            foreach (var g in ZenGames.All)
            {
                PinballCabinet.TearDown(g);
            }
        }

        ZenVrPanelsProblem = value ? PinballCabinet.Problem() : "";
    }

    ZenCameraViewModel? _pfxCamera,
        _pmCamera;

    public ZenCameraViewModel PfxCamera => _pfxCamera ??= new(() => Settings, ZenGames.PinballFx);

    public ZenCameraViewModel PmCamera => _pmCamera ??= new(() => Settings, ZenGames.PinballM);

    partial void OnCloseSteamVrOnZenExitChanged(bool value) =>
        SaveSetting(s => s.CloseSteamVrOnZenExit = value);

    internal override void LoadSettings(AppSettings s)
    {
        FpDir = s.FpDir;
        FpPupVideosDir = s.FpPupVideosDir;
        if (
            string.IsNullOrWhiteSpace(FpPupVideosDir)
            && PinupPlayerSetup.FindSystemDir(s) is { } systemDir
        )
        {
            FpPupVideosDir = PinupPlayerSetup.PupVideosDir(systemDir);
        }
        UevrDir = s.UevrDir;
        FpRunAsAdmin = s.FpRunAsAdmin;
        ApplyFpRecommendedSettings = s.ApplyFpRecommendedSettings;
        ApplyPinballUevrProfile = s.ApplyPinballUevrProfile;
        ZenQuestControllers = s.ZenQuestControllers;
        ShowZenReminder = s.ShowZenReminder;
        CloseSteamVrOnZenExit = s.CloseSteamVrOnZenExit;
        ZenSteadyCamera = s.ZenSteadyCamera;
        ZenCameraKeys = s.ZenCameraKeys;
        ZenVrPanels = s.ZenVrPanels;
        ZenVrPanelsProblem = ZenVrPanels ? PinballCabinet.Problem() : "";
        ZenTableDetection = s.ZenTableDetection;
        ZenTableInventory = s.ZenTableInventory;
        // ReloadSettings (after a restore) passes a fresh copy; the manager's own must match it.
        Settings.ZenCameras = s.ZenCameras;
        Settings.ZenTableCameras = s.ZenTableCameras;
        Settings.ZenTableNames = s.ZenTableNames;
        Settings.ZenTablesForgotten = s.ZenTablesForgotten;
        ZenRuntimeIndex = Math.Max(0, Array.IndexOf(ZenRuntimeValues, s.ZenRuntime));
        ZenResolutionIndex = Math.Max(0, Array.IndexOf(ResolutionValues, s.ZenVrResolution));
        ZenAntiAliasingIndex = Math.Max(0, Array.IndexOf(AntiAliasingValues, s.ZenAntiAliasing));
        ZenSharpeningIndex = Math.Max(0, Array.IndexOf(SharpeningValues, s.ZenSharpening));
    }

    internal void RefreshStatus()
    {
        if (
            string.IsNullOrWhiteSpace(FpPupVideosDir)
            && PinupPlayerSetup.FindSystemDir(Settings) is { } detectedPlayerDir
        )
        {
            FpPupVideosDir = PinupPlayerSetup.PupVideosDir(detectedPlayerDir);
        }

        ShowOpenFuturePinball = FpSetup.HasFuturePinball(Settings);
        ShowInstallFuturePinball = !ShowOpenFuturePinball;
        ShowInstallBamOpenVr = ShowOpenFuturePinball && !FpSetup.HasBamOpenVr(Settings);
        FpStatus = Engines.For(TableManifest.FuturePinball).DescribeSetup(Settings);
        FpPupStatus = PinupPlayerSetup.Describe(Settings);
        ShowInstallPinupPlayer = PinupPlayerSetup.FindSystemDir(Settings) == null;
        PfxStatus = Engines.For(TableManifest.PinballFx).DescribeSetup(Settings);
        ShowRestoreFpSetup =
            FuturePinballProfile.HasOriginalBackup
            || (ShowOpenFuturePinball && FuturePinballBamProfiles.HasBackup(Settings.FpDir));
        FpSettingsStatus =
            ApplyFpRecommendedSettings
                ? "Recommended desktop/VR settings are applied before each table launch. Your original settings are backed up the first time."
            : FuturePinballProfile.HasOriginalBackup
                ? "Recommended launch settings are off. You can still restore the original registry values."
            : "Recommended Future Pinball settings are off.";
        ShowInstallFpBamProfiles =
            ShowOpenFuturePinball
            && File.Exists(FpSetup.LoaderPath(Settings))
            && FpSetup.HasBamOpenVr(Settings);
        try
        {
            FpBamProfilesStatus =
                !ShowOpenFuturePinball
                    ? "Install Future Pinball and both BAM loaders before applying TerryRed's setup."
                : FuturePinballBamProfiles.IsApplied(Settings.FpDir)
                    ? "TerryRed's desktop/VR BAM profiles and PinEvent defaults are installed."
                : FuturePinballBamProfiles.HasBackup(Settings.FpDir)
                    ? "TerryRed's setup is not fully applied. VRTM has a backup of the original files."
                : "Install TerryRed's BAM profiles and PinEvent defaults from your extracted Essentials package.";
        }
        catch (Exception e)
        {
            FpBamProfilesStatus = "Couldn't check TerryRed's Future Pinball setup: " + e.Message;
        }
        PmStatus = Engines.For(TableManifest.PinballM).DescribeSetup(Settings);
        PfxProfileStatus = DescribeUevrProfile(ZenGames.PinballFx);
        PmProfileStatus = DescribeUevrProfile(ZenGames.PinballM);
        PfxHasUevrBackup = UevrPinballProfile.HasBackup(ZenGames.PinballFx);
        PmHasUevrBackup = UevrPinballProfile.HasBackup(ZenGames.PinballM);
        PfxCamera.Refresh();
        PmCamera.Refresh();
    }

    [ObservableProperty]
    public partial bool PfxHasUevrBackup { get; set; }

    [ObservableProperty]
    public partial bool PmHasUevrBackup { get; set; }

    [ObservableProperty]
    public partial string PfxProfileStatus { get; set; } = "";

    [ObservableProperty]
    public partial string PmProfileStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool ApplyPinballUevrProfile { get; set; }

    [ObservableProperty]
    public partial bool ZenQuestControllers { get; set; }

    [ObservableProperty]
    public partial bool ShowZenReminder { get; set; }

    [ObservableProperty]
    public partial bool CloseSteamVrOnZenExit { get; set; }

    [ObservableProperty]
    public partial bool ZenSteadyCamera { get; set; }

    [ObservableProperty]
    public partial bool ZenCameraKeys { get; set; }

    [ObservableProperty]
    public partial bool ZenTableDetection { get; set; }

    [ObservableProperty]
    public partial bool ZenTableInventory { get; set; }

    [ObservableProperty]
    public partial int ZenRuntimeIndex { get; set; }

    [ObservableProperty]
    public partial int ZenResolutionIndex { get; set; }

    [ObservableProperty]
    public partial int ZenAntiAliasingIndex { get; set; }

    [ObservableProperty]
    public partial int ZenSharpeningIndex { get; set; }

    [ObservableProperty]
    public partial bool ZenVrPanels { get; set; }

    [ObservableProperty]
    public partial string ZenVrPanelsProblem { get; set; } = "";

    /// <summary>The pinball UEVR settings, with why each one is set (shown on Setup).</summary>
    public string PinballProfileSummary =>
        string.Join(
            "\n",
            UevrPinballProfile
                .SettingsFor(ZenQuestControllers)
                .Select(s => $"• {s.Key} = {s.Value}: {s.Why}")
        );

    string DescribeUevrProfile(ZenGame g)
    {
        var parts = new List<string>
        {
            UevrPinballProfile.IsApplied(g, Settings.ZenQuestControllers) ? "Pinball settings are in its UEVR profile."
            : Settings.ApplyPinballUevrProfile
                ? "Pinball settings will be applied at the next VR launch."
            : "Pinball settings are off; UEVR uses its settings.",
        };
        if (UevrPinballProfile.LastRuntime(g) is { } rt)
        {
            parts.Add(
                rt == "OpenVR"
                    ? "Last run used OpenVR: pick OpenXR in the UEVR window next time."
                    : "Last run used OpenXR."
            );
        }

        if (UevrPinballProfile.HasBackup(g))
        {
            parts.Add("Your original profile is backed up.");
        }

        return string.Join(" ", parts);
    }

    [RelayCommand]
    void ApplyPinballProfile(string? engineId)
    {
        var g = ZenGames.For(engineId ?? TableManifest.PinballFx) ?? ZenGames.PinballFx;
        string msg;
        try
        {
            var r = UevrPinballProfile.Apply(g, Settings.ZenQuestControllers);
            msg =
                r.Changed.Count == 0
                    ? "✓ Already on pinball defaults."
                    : $"✓ Reset {r.Changed.Count} UEVR setting(s) to pinball defaults{(r.BackedUp ? " (original backed up)" : "")}.";
        }
        catch (Exception e)
        {
            msg = "Couldn't update the UEVR profile: " + e.Message;
        }
        App.RefreshSetupStatus();
        if (g == ZenGames.PinballM)
        {
            PmProfileStatus = msg + " " + PmProfileStatus;
        }
        else
        {
            PfxProfileStatus = msg + " " + PfxProfileStatus;
        }
    }

    [RelayCommand]
    async Task RestoreUevrOriginalAsync(string? engineId)
    {
        var g = ZenGames.For(engineId ?? TableManifest.PinballFx) ?? ZenGames.PinballFx;
        if (!UevrPinballProfile.HasBackup(g))
        {
            return;
        }

        if (
            !await Ui.ConfirmAsync(
                "Restore UEVR profile",
                $"Put back {g.Title}'s UEVR profile as it was before this app changed it?\n\n"
                    + (
                        Settings.ApplyPinballUevrProfile
                            ? "Pinball settings will also be switched off, so they aren't re-applied at the next launch."
                            : ""
                    ),
                "Restore"
            )
        )
        {
            return;
        }

        try
        {
            UevrPinballProfile.RestoreOriginal(g);
        }
        catch (Exception e)
        {
            var msg = "Couldn't restore the UEVR profile: " + e.Message;
            if (g == ZenGames.PinballM)
            {
                PmStatus = msg;
            }
            else
            {
                PfxStatus = msg;
            }

            return;
        }
        ApplyPinballUevrProfile = false;
        App.RefreshSetupStatus();
    }

    [ObservableProperty]
    public partial string PmStatus { get; set; } = "";

    [RelayCommand]
    async Task BrowseFpDirAsync()
    {
        if (await Ui.PickFolderAsync("Future Pinball folder") is { } d)
        {
            FpDir = d;
        }
    }

    [RelayCommand]
    async Task BrowseFpPupVideosDirAsync()
    {
        if (await Ui.PickFolderAsync("PinUPSystem PUPVideos folder") is { } d)
        {
            FpPupVideosDir = d;
        }
    }

    [RelayCommand]
    void OpenFuturePinball() => Ui.OpenExternal(Path.Combine(Settings.FpDir, "Future Pinball.exe"));

    [RelayCommand]
    async Task InstallFpBamProfilesAsync()
    {
        IsInstallingFp = true;
        string? failure = null;
        try
        {
            var source = FuturePinballBamProfiles.FindExtractedAioFolder();
            source ??= await Ui.PickFolderAsync(
                "Choose the extracted Future Pinball and BAM Essentials folder"
            );
            if (source is null)
            {
                return;
            }

            FuturePinballBamProfiles.Install(Settings.FpDir, source);
            ApplyFpRecommendedSettings = true;
            FpBamProfilesStatus =
                "TerryRed's desktop/VR BAM profiles and PinEvent defaults are installed.";
            App.RefreshSetupStatus();
        }
        catch (Exception e)
        {
            failure = "Couldn't install BAM profiles: " + e.Message;
        }
        finally
        {
            IsInstallingFp = false;
            App.RefreshSetupStatus();
            if (failure is not null)
            {
                FpBamProfilesStatus = failure;
            }
        }
    }

    [RelayCommand]
    async Task RestoreOriginalFpSetupAsync()
    {
        if (
            !ShowRestoreFpSetup
            || !await Ui.ConfirmAsync(
                "Restore original Future Pinball setup",
                "Restore the original Future Pinball registry settings and BAM profile files saved by VRTM?\n\n"
                    + "TerryRed's Future Pinball launch settings will be turned off.",
                "Restore"
            )
        )
        {
            return;
        }

        try
        {
            var registryBackupExists = FuturePinballProfile.HasOriginalBackup;
            if (registryBackupExists && !FuturePinballProfile.RestoreOriginal())
            {
                throw new InvalidOperationException(
                    "The saved Future Pinball registry backup is no longer available."
                );
            }

            var bamBackupExists =
                ShowOpenFuturePinball && FuturePinballBamProfiles.HasBackup(Settings.FpDir);
            if (bamBackupExists && !FuturePinballBamProfiles.RestoreOriginal(Settings.FpDir))
            {
                throw new InvalidOperationException(
                    "The saved BAM profile backup is no longer available."
                );
            }

            ApplyFpRecommendedSettings = false;
            App.RefreshSetupStatus();
            FpSettingsStatus = registryBackupExists
                ? "Original Future Pinball settings restored; TerryRed launch settings are off."
                : "TerryRed launch settings are off; no registry backup needed restoring.";
            FpBamProfilesStatus = bamBackupExists
                ? "Original BAM profiles and PinEvent settings have been restored."
                : "BAM profiles and PinEvent settings were unchanged.";
        }
        catch (Exception e)
        {
            FpSettingsStatus = "Couldn't restore the original Future Pinball setup: " + e.Message;
        }
    }

    bool CanInstallFp() => !IsInstallingFp;

    [RelayCommand(CanExecute = nameof(CanInstallFp))]
    async Task InstallFuturePinballAsync()
    {
        IsInstallingFp = true;
        var job = new JobItem("Future Pinball + BAM");
        App.Downloads.Jobs.Insert(0, job);
        try
        {
            if (string.IsNullOrWhiteSpace(FpDir))
            {
                FpDir = FpSetup.DefaultDir;
            }

            await FuturePinballSetup.InstallAsync(
                Settings,
                job.ProgressReporter,
                job.Report,
                job.Cts.Token
            );
            FpDir = Settings.FpDir;
            job.Finish("✓ Future Pinball, desktop BAM and BAM-OpenVR installed.");
        }
        catch (OperationCanceledException) when (job.Cts.IsCancellationRequested)
        {
            job.Finish("Cancelled.", error: true);
        }
        catch (Exception e)
        {
            job.Finish("Failed: " + e.Message, error: true);
        }
        finally
        {
            IsInstallingFp = false;
            App.RefreshSetupStatus();
            App.Library.RefreshInstalled();
        }
    }

    [RelayCommand(CanExecute = nameof(CanInstallFp))]
    async Task InstallBamOpenVrAsync()
    {
        IsInstallingFp = true;
        var job = new JobItem("BAM-OpenVR");
        App.Downloads.Jobs.Insert(0, job);
        try
        {
            await FuturePinballSetup.InstallOpenVrAsync(
                Settings,
                job.ProgressReporter,
                job.Report,
                job.Cts.Token
            );
            job.Finish("✓ BAM-OpenVR installed beside desktop BAM.");
        }
        catch (OperationCanceledException) when (job.Cts.IsCancellationRequested)
        {
            job.Finish("Cancelled.", error: true);
        }
        catch (Exception e)
        {
            job.Finish("Failed: " + e.Message, error: true);
        }
        finally
        {
            IsInstallingFp = false;
            App.RefreshSetupStatus();
        }
    }

    [RelayCommand(CanExecute = nameof(CanInstallFp))]
    async Task InstallPinupPlayerAsync()
    {
        string systemDir;
        try
        {
            systemDir = PinupPlayerSetup.SystemDirForVideos(FpPupVideosDir);
        }
        catch (Exception e)
            when (e
                    is ArgumentException
                        or NotSupportedException
                        or PathTooLongException
                        or InvalidOperationException
            )
        {
            FpPupStatus = "Couldn't prepare the PinUP Player install: " + e.Message;
            return;
        }

        if (
            !await Ui.ConfirmAsync(
                "Install PinUP Player only",
                $"Download the official standalone PinUP Player package and install it to:\n{systemDir}\n\n"
                    + "This does not install PinUP Popper. The official registration script will run as administrator, register PinUP Player with Windows, and open its display setup. It won't install VPX/B2S/VPINMAME drivers. PinUP Player is licensed for non-commercial use; review the official guide and license before continuing.",
                "Download and install"
            )
        )
        {
            return;
        }

        IsInstallingFp = true;
        var job = new JobItem("PinUP Player only");
        App.Downloads.Jobs.Insert(0, job);
        try
        {
            await PinupPlayerSetup.InstallAsync(
                systemDir,
                job.ProgressReporter,
                job.Report,
                job.Cts.Token
            );
            FpPupVideosDir = PinupPlayerSetup.PupVideosDir(systemDir);
            job.Finish(
                "✓ PinUP Player installed and registered. Finish display setup in its configuration window."
            );
        }
        catch (OperationCanceledException) when (job.Cts.IsCancellationRequested)
        {
            job.Finish("Cancelled.", error: true);
        }
        catch (Exception e)
        {
            job.Finish("Failed: " + e.Message, error: true);
        }
        finally
        {
            IsInstallingFp = false;
            App.RefreshSetupStatus();
            App.Library.RefreshInstalled();
        }
    }

    [RelayCommand]
    async Task BrowseUevrDirAsync()
    {
        if (await Ui.PickFolderAsync("UEVR folder (contains UEVRInjector.exe)") is { } d)
        {
            UevrDir = d;
        }
    }

    /// <param name="engineId">Which Zen game the profile is for: "PFX" (Pinball FX) or "PM" (Pinball M).</param>
    [RelayCommand]
    async Task ImportUevrProfileAsync(string? engineId)
    {
        var game = ZenGames.For(engineId ?? TableManifest.PinballFx) ?? ZenGames.PinballFx;
        var zip = await Ui.PickFileAsync($"Choose a UEVR profile zip for {game.Title}", "*.zip");
        if (zip == null)
        {
            return;
        }

        try
        {
            PfxSetup.ImportProfile(zip, game);
        }
        catch (Exception e)
        {
            var msg = "Couldn't import the profile: " + e.Message;
            if (game == ZenGames.PinballM)
            {
                PmStatus = msg;
            }
            else
            {
                PfxStatus = msg;
            }

            return;
        }
        App.RefreshSetupStatus();
    }

    [RelayCommand]
    void OpenUevrProfileFolder(string? engineId)
    {
        var dir = PfxSetup.ProfileDirFor(
            ZenGames.For(engineId ?? TableManifest.PinballFx) ?? ZenGames.PinballFx
        );
        Directory.CreateDirectory(dir);
        Ui.OpenExternal(dir);
    }
}
