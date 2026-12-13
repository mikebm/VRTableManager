using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// Setup → Pinball FX & M: where you stand in one of the games, as its camera script will start out.
public sealed partial class ZenCameraViewModel(Func<AppSettings> settings, ZenGame game)
    : ObservableObject
{
    bool _showing; // filling the boxes from what's saved, which isn't a change

    public static string[] ModeChoices { get; } =
    ["Cuts: hold still, then jump", "Locked: never follow the game", "Off: the game's own camera"];

    [ObservableProperty]
    public partial int ModeIndex { get; set; }

    [ObservableProperty]
    public partial decimal? Height { get; set; }

    [ObservableProperty]
    public partial decimal? Turn { get; set; }

    [ObservableProperty]
    public partial decimal? Forward { get; set; }

    [ObservableProperty]
    public partial string Problem { get; set; } = "";

    partial void OnModeIndexChanged(int value) => Save();

    partial void OnHeightChanged(decimal? value) => Save();

    partial void OnTurnChanged(decimal? value) => Save();

    partial void OnForwardChanged(decimal? value) => Save();

    /// <summary>Takes in what was set up in the game since, then shows the saved placement.</summary>
    internal void Refresh()
    {
        var s = settings();
        try
        {
            ZenCameraStore.ImportFromLog(s, game, PfxSetup.ProfileDirFor(game));
        }
        catch (Exception e)
        {
            Problem = "Couldn't read the last session's camera position: " + e.Message;
        }

        Show(ZenCameraStore.Get(s, game));
    }

    void Show(ZenCamera camera)
    {
        _showing = true;
        ModeIndex = Math.Max(0, ZenCamera.Modes.ToList().IndexOf(camera.Mode));
        Height = camera.Height;
        Turn = camera.Turn;
        Forward = camera.Forward;
        _showing = false;
    }

    // An emptied box (null) isn't a value yet.
    void Save()
    {
        if (
            _showing
            || ModeIndex < 0
            || Height is not { } height
            || Turn is not { } turn
            || Forward is not { } forward
        )
        {
            return;
        }

        Keep(
            new ZenCamera
            {
                Mode = ZenCamera.Modes[ModeIndex],
                Height = (int)height,
                Turn = (int)turn,
                Forward = (int)forward,
            }
        );
    }

    void Keep(ZenCamera camera)
    {
        try
        {
            ZenCameraStore.Set(settings(), game, camera with { SavedUtc = DateTime.UtcNow });
            Problem = "";
        }
        catch (Exception e)
        {
            Problem = "Couldn't save the camera position: " + e.Message;
        }
    }

    [RelayCommand]
    void Reset()
    {
        Keep(new ZenCamera());
        Show(ZenCameraStore.Get(settings(), game));
    }
}
