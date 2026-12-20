using Godot;
using VrTableManager.Lobby;

namespace VrLobby;

// Cabinet mode (--cabinet): the flat lobby upright on a virtual pinball cabinet's playfield screen, the picked
// table's backglass on its backbox screen, and the lobby staying open behind the table that's played.
public partial class Main
{
    /// <summary>Started for a cabinet's screens, not a headset (CabinetLobby).</summary>
    readonly bool _onCabinet = LobbyLauncher.Cabinet;

    BackboxScreen? _backbox;
    string? _backboxFor; // the table the backbox has been told about
    double _inFrontRunning; // seconds the engine has run with the lobby still in front
    bool _hadFocus; // the lobby was in front as it launched, so losing it means something else took it
    System.Diagnostics.Process? _play; // the "--play" process of the table being played

    /// <summary>
    /// A table that never takes focus from the lobby (Windows refused it) would be left behind it: after this long the
    /// lobby gets out of the way by minimizing. Long, for a game that starts through Steam.
    /// </summary>
    const double StillInFront = 30;

    /// <summary>
    /// Just before a table is launched. Windows only lets the table's window take the focus (and with it the keyboard)
    /// when the program in front allows it, so the lobby gets in front, if it isn't, and allows it.
    /// </summary>
    void HandFocusToTable()
    {
        _hadFocus = WindowFocus.IsInFront() || WindowFocus.BringToFront();
        WindowFocus.LetOthersTakeFocus();
    }

    /// <summary>The "--play" process has ended: whatever its status file says, there's no table any more.</summary>
    bool PlayEnded
    {
        get
        {
            try
            {
                return _play?.HasExited == true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>The playfield stands upright: after the picture is turned, the screen is taller than wide.</summary>
    bool _portrait;

    /// <summary>Fills the cabinet's screens. Called once the settings are read.</summary>
    void SetupCabinetScreens(bool screenshot)
    {
        var screens = Enumerable
            .Range(0, DisplayServer.GetScreenCount())
            .Select(i =>
            {
                var at = DisplayServer.ScreenGetPosition(i);
                var size = DisplayServer.ScreenGetSize(i);
                return new CabinetScreen(
                    at.X,
                    at.Y,
                    size.X,
                    size.Y,
                    i == DisplayServer.GetPrimaryScreen()
                );
            })
            .ToList();
        var playfield = CabinetLobby.Playfield(screens, Settings.LobbyPlayfieldScreen);
        var size = screenshot // a screenshot keeps the size it was started with (--resolution)
            ? DisplayServer.WindowGetSize()
            : DisplayServer.ScreenGetSize(playfield);
        var turn = CabinetLobby.Turn(Settings, size.X, size.Y);
        var turned = turn is 90 or 270;
        var camera = (Camera3D)_rig.GetChild(0);
        var roll =
            turn == 90 ? 90f
            : turn == 270 ? -90f
            : 0f;
        // Pitch (look down) first, then roll about the line of sight: the whole room turns on the screen.
        camera.Basis =
            new Basis(Vector3.Right, camera.Rotation.X)
            * new Basis(Vector3.Back, Mathf.DegToRad(roll));
        // The angle stays measured up the picture as it's seen, which on a turned screen is across it.
        camera.KeepAspect = turned ? Camera3D.KeepAspectEnum.Width : Camera3D.KeepAspectEnum.Height;

        if (!screenshot) // a screenshot keeps the size it was started with (--resolution)
        {
            DisplayServer.WindowSetCurrentScreen(playfield);
            DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, true);
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
            Input.MouseMode = Input.MouseModeEnum.Hidden;
            _keyboard.Start(60); // longer than after a table: Windows may still be starting up
        }

        _portrait = turned ? size.X > size.Y : size.Y > size.X;
        GD.Print(
            $"Cabinet lobby on screen {playfield + 1} of {screens.Count} ({size.X}x{size.Y}, turned {turn})"
        );

        var backbox = CabinetLobby.Backbox(screens, Settings.LobbyBackboxScreen, playfield);
        if (backbox >= 0 && !screenshot)
        {
            GetViewport().GuiEmbedSubwindows = false; // a window of its own, on its own screen
            _backbox = new BackboxScreen();
            AddChild(_backbox);
            _backbox.Open(
                DisplayServer.ScreenGetPosition(backbox),
                DisplayServer.ScreenGetSize(backbox),
                _dmdFont
            );
            GD.Print($"Backbox on screen {backbox + 1}");
        }
    }

    /// <summary>
    /// Narrows the text to an upright screen's width, and drops the button help, which would be below the screen.
    /// Called once the labels are built.
    /// </summary>
    void FitPortrait()
    {
        if (!_portrait)
        {
            return;
        }

        foreach (var label in new[] { _header, _status, _scores.Label })
        {
            label.Width = 1000;
        }

        _hint.Text = "";
    }

    /// <summary>Puts the picked table on the backbox once the ring has stopped on it.</summary>
    void UpdateBackbox()
    {
        if (_backbox == null)
        {
            return;
        }

        if (Shown.Count == 0)
        {
            _backbox.ShowTable("", null, null, null);
            return;
        }

        var t = Shown[Selected];
        if (_backboxFor == t.Id)
        {
            return;
        }

        _backboxFor = t.Id;
        string? wheel = null;
        try
        {
            wheel = LobbyArt.WheelFor(t);
        }
        catch (Exception e)
        {
            GD.PushWarning($"Wheel art for {t.Title}: {e.Message}");
        }

        _backbox.ShowTable(
            t.Title,
            BackglassFor(t),
            LobbyArt.BackglassFallback(t, _backglass),
            wheel
        );
    }

    /// <summary>
    /// The loading screen's part on a cabinet: there's no headset to hand over, so the table has taken over once its
    /// window has the focus.
    /// </summary>
    void WaitForTableWindow(bool running, LobbyTable t)
    {
        if (PlayEnded)
        {
            StopLoading();
            ShowError($"{t.Title} closed while it was loading.");
            return;
        }

        if (!running)
        {
            _unfocused = _inFrontRunning = 0;
            if (_loadingTime > LoadingGiveUp)
            {
                StopLoading();
                ShowError($"{t.Title} didn't start.");
            }

            return;
        }

        // A lobby that wasn't in front can't tell when the table has a window: it gets out of the way at once.
        if (!_hadFocus)
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Minimized);
            StartPlaying(t);
            return;
        }

        if (!WindowFocus.IsInFront())
        {
            if (_loadingScreen.VideoSound)
            {
                _loadingScreen.MuteVideo();
            }

            _unfocused += 0.25;
            if (_unfocused >= 1.5) // not just a window flashing up
            {
                StartPlaying(t);
            }

            return;
        }

        _unfocused = 0;
        _inFrontRunning += 0.25;
        if (_inFrontRunning >= StillInFront)
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Minimized);
            StartPlaying(t);
        }
    }

    /// <summary>While a table plays: nothing on the backbox, and as little work as possible.</summary>
    void CabinetBehindTable(bool behind)
    {
        if (!_onCabinet)
        {
            return;
        }

        _backbox?.SetShown(!behind);
        Engine.MaxFps = behind ? 10 : 0;
        _inFrontRunning = 0;
        if (!behind && DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Minimized)
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
        }
    }
}
