using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Lobby;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// Setup → VR lobby → Pinball cabinet.
public sealed partial class LobbyViewModel
{
    /// <summary>The lobby starts flat on the cabinet's screens (<see cref="CabinetLobby"/>).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LaunchLobbyText))]
    public partial bool LobbyCabinetMode { get; set; }

    public string LaunchLobbyText =>
        LobbyCabinetMode ? "◉  LAUNCH CABINET LOBBY" : "◉  LAUNCH VR LOBBY";

    static readonly int[] Rotations = [0, 90, 270];

    public IReadOnlyList<string> RotationChoices { get; } =
    ["No turn", "A quarter turn clockwise", "A quarter turn counterclockwise"];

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

    partial void OnLobbyCabinetModeChanged(bool value)
    {
        SaveSetting(s => s.LobbyCabinetMode = value);
        if (value)
        {
            LoadScreens(Settings); // a screen may have been plugged in since
        }
    }

    partial void OnRotationIndexChanged(int value)
    {
        if (value >= 0)
        {
            SaveSetting(s => s.LobbyCabinetRotation = Rotations[value]);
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
        RotationIndex = Math.Max(0, Array.IndexOf(Rotations, s.LobbyCabinetRotation));
        LobbyCabinetMode = s.LobbyCabinetMode;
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
