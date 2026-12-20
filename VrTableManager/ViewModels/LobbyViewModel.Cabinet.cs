using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Lobby;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// Setup → Pinball cabinet.
public sealed partial class LobbyViewModel
{
    bool CabinetPlay => App.Play.Mode == PlayMode.Cabinet;

    public string LaunchLobbyText =>
        !CabinetPlay ? "◉  LAUNCH VR LOBBY"
        : Settings.CabinetUsesVpxFrontend ? "◉  LAUNCH VPX FRONTEND"
        : "◉  LAUNCH CABINET LOBBY";

    public IReadOnlyList<string> CabinetLobbyChoices { get; } =
    ["VR Table Manager's lobby", "Visual Pinball's own frontend"];

    [ObservableProperty]
    public partial int CabinetLobbyIndex { get; set; }

    /// <summary>Why the choice won't work, or "".</summary>
    [ObservableProperty]
    public partial string CabinetLobbyNote { get; set; } = "";

    partial void OnCabinetLobbyIndexChanged(int value)
    {
        if (value < 0)
        {
            return;
        }

        if (Settings.CabinetUsesVpxFrontend != (value == 1))
        {
            SaveSetting(s => s.CabinetUsesVpxFrontend = value == 1);
        }

        ShowCabinetLobbyNote();
        OnPropertyChanged(nameof(LaunchLobbyText));
    }

    void ShowCabinetLobbyNote() =>
        CabinetLobbyNote =
            Settings.CabinetUsesVpxFrontend && !Launcher.HasVpxFrontend(Settings)
                ? "The installed Visual Pinball X doesn't have its own frontend. A newer version is needed."
                : "";

    /// <summary>VPX's frontend in place of the lobby: out of the way until it closes.</summary>
    async Task RunVpxFrontendAsync()
    {
        if (IsLobbyRunning)
        {
            return;
        }

        if (App.Play.TableRunning)
        {
            App.Library.PlayStatus = "A table is running. Close it first.";
            return;
        }

        IsLobbyRunning = true;
        var hidden = false;
        try
        {
            // Off the UI thread: it goes through every table's PuP pack first.
            using var vpx = await Task.Run(() => Launcher.StartVpxFrontend(Settings));
            App.Play.TableRunning = true; // the buttons are VPX's now
            App.Library.PlayStatus =
                "VPX's frontend is running. This window comes back when you quit it.";
            Ui.HideForPlay();
            hidden = true;
            await vpx.WaitForExitAsync();
            await Task.Run(() => VpxIniLayers.Finish(vpx));
            // What was changed in its menus shows in Setup without a restart.
            App.Controls.RefreshControls();
            App.Graphics.LoadGraphics();
            App.Cabinet.Reload();
            App.Library.PlayStatus = "Back from VPX's frontend.";
        }
        catch (Exception e)
        {
            App.Library.PlayStatus = "Couldn't start VPX's frontend: " + e.Message;
        }
        finally
        {
            App.Play.TableRunning = false;
            IsLobbyRunning = false;
            if (hidden)
            {
                Ui.ShowAfterPlay();
            }

            App.Library.RefreshInstalled();
        }
    }

    internal void PlayModeChanged()
    {
        OnPropertyChanged(nameof(LaunchLobbyText));
        if (CabinetPlay)
        {
            LoadScreens(Settings); // a screen may have been plugged in since
        }
    }

    static readonly int?[] Rotations = [null, 0, 90, 270];

    public IReadOnlyList<string> RotationChoices { get; } =
    ["Automatic", "No turn", "A quarter turn clockwise", "A quarter turn counterclockwise"];

    [ObservableProperty]
    public partial int RotationIndex { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> PlayfieldScreenChoices { get; set; } = [];

    [ObservableProperty]
    public partial int PlayfieldScreenIndex { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> BackboxScreenChoices { get; set; } = [];

    [ObservableProperty]
    public partial int BackboxScreenIndex { get; set; }

    [ObservableProperty]
    public partial string ShortcutStatus { get; set; } = "";

    // What each choice saves; the first is always "pick one" ("").
    List<string> _playfieldKeys = [""],
        _backboxKeys = [""];
    bool _loadingScreens;

    partial void OnRotationIndexChanged(int value)
    {
        if (value >= 0)
        {
            SaveSetting(s =>
            {
                s.LobbyCabinetTurn = Rotations[value];
                s.LobbyCabinetRotation = 0; // the older setting has had its say
            });
        }
    }

    // A list being refilled reports no selection (-1): not a choice to save.
    partial void OnPlayfieldScreenIndexChanged(int value)
    {
        if (!_loadingScreens && value >= 0 && value < _playfieldKeys.Count)
        {
            SaveSetting(s => s.LobbyPlayfieldScreen = _playfieldKeys[value]);
        }
    }

    partial void OnBackboxScreenIndexChanged(int value)
    {
        if (!_loadingScreens && value >= 0 && value < _backboxKeys.Count)
        {
            SaveSetting(s => s.LobbyBackboxScreen = _backboxKeys[value]);
        }
    }

    void LoadCabinetModeSettings(AppSettings s)
    {
        // A quarter turn saved by an older version shows as picked.
        var turn =
            s.LobbyCabinetTurn
            ?? (s.LobbyCabinetRotation is 90 or 270 ? s.LobbyCabinetRotation : null);
        RotationIndex = Math.Max(0, Array.IndexOf(Rotations, turn));
        CabinetLobbyIndex = s.CabinetUsesVpxFrontend ? 1 : 0;
        ShowCabinetLobbyNote();
        OnPropertyChanged(nameof(LaunchLobbyText));
        LoadScreens(s);
    }

    void LoadScreens(AppSettings s)
    {
        var screens = Ui.Screens();
        var names = screens
            .Select(
                (m, i) =>
                    $"Screen {i + 1}: {m.Width}?{m.Height} "
                    + (m.Primary ? "(main)" : $"at {CabinetLobby.Key(screens, i)}")
            )
            .ToList();
        var keys = screens.Select((_, i) => CabinetLobby.Key(screens, i)).ToList();
        // Read before refilling the lists, which resets what's picked.
        string playfield = s.LobbyPlayfieldScreen,
            backbox = s.LobbyBackboxScreen;
        _loadingScreens = true;
        _playfieldKeys = ["", .. keys];
        _backboxKeys = ["", .. keys, CabinetLobby.Off];
        PlayfieldScreenChoices = ["The main screen", .. names];
        BackboxScreenChoices = ["Automatic: the largest other screen", .. names, "None"];
        PlayfieldScreenIndex = Math.Max(0, _playfieldKeys.IndexOf(playfield));
        BackboxScreenIndex = Math.Max(0, _backboxKeys.IndexOf(backbox));
        _loadingScreens = false;
    }

    [RelayCommand]
    void CreateLobbyShortcuts()
    {
        try
        {
            LobbyShortcuts.Create();
            ShortcutStatus =
                "Added \"Pinball Lobby (cabinet)\" and \"Pinball Lobby (VR)\" to your desktop.";
        }
        catch (Exception e)
        {
            ShortcutStatus = "Couldn't create the shortcuts: " + e.Message;
        }
    }
}
