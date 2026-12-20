using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

/// <summary>
/// Setup → Pinball cabinet: how VPX shows a table on the cabinet (the view and the size of the playfield screen) and
/// which screen each of its windows goes to. All of it lives in the cabinet settings file, not in settings.json.
/// </summary>
public sealed partial class CabinetSetupViewModel(MainViewModel app) : ChildViewModel(app)
{
    bool _loading;

    public IReadOnlyList<string> AutofitChoices { get; } =
    ["Don't fit it", "Fit the table to the screen", "Fit it and stretch the table"];

    [ObservableProperty]
    public partial bool UseCabinetView { get; set; }

    [ObservableProperty]
    public partial int AutofitIndex { get; set; }

    [ObservableProperty]
    public partial decimal? ScreenWidth { get; set; }

    [ObservableProperty]
    public partial decimal? ScreenHeight { get; set; }

    [ObservableProperty]
    public partial decimal? ScreenInclination { get; set; }

    [ObservableProperty]
    public partial decimal? PlayerX { get; set; }

    [ObservableProperty]
    public partial decimal? PlayerY { get; set; }

    [ObservableProperty]
    public partial decimal? PlayerZ { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    public IReadOnlyList<CabinetWindowViewModel> Windows { get; } = BuildWindows(app);

    static List<CabinetWindowViewModel> BuildWindows(MainViewModel app) =>
        [
            new(
                app,
                CabinetWindow.Playfield,
                "Playfield",
                "The table itself. Pick the screen it plays on."
            ),
            new(
                app,
                CabinetWindow.Backglass,
                "Backglass",
                "The picture or video behind the table (the backbox)."
            ),
            new(
                app,
                CabinetWindow.Dmd,
                "DMD",
                "The dot display, or the scores of a table that has none."
            ),
            new(app, CabinetWindow.Topper, "Topper", "A small screen above the backbox."),
        ];

    internal override void LoadSettings(AppSettings s) => Reload();

    partial void OnUseCabinetViewChanged(bool value) =>
        Write(() => CabinetSetup.SaveCabinetView(Settings, value));

    partial void OnAutofitIndexChanged(int value)
    {
        if (value >= 0)
        {
            Write(() => CabinetSetup.SaveAutofit(Settings, value));
        }
    }

    partial void OnScreenWidthChanged(decimal? value) => SaveMeasure("ScreenWidth", value);

    partial void OnScreenHeightChanged(decimal? value) => SaveMeasure("ScreenHeight", value);

    partial void OnScreenInclinationChanged(decimal? value) =>
        SaveMeasure("ScreenInclination", value);

    partial void OnPlayerXChanged(decimal? value) => SaveMeasure("ScreenPlayerX", value);

    partial void OnPlayerYChanged(decimal? value) => SaveMeasure("ScreenPlayerY", value);

    partial void OnPlayerZChanged(decimal? value) => SaveMeasure("ScreenPlayerZ", value);

    // null while a box is being retyped: nothing to save yet.
    void SaveMeasure(string key, decimal? value)
    {
        if (value is { } v)
        {
            Write(() => CabinetSetup.SaveMeasure(Settings, key, v));
        }
    }

    void Write(Action save)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            save();
            Status = "";
        }
        catch (Exception e)
        {
            Status = "Couldn't save: " + e.Message;
        }
    }

    /// <summary>Reads the cabinet file and the monitors again (a monitor may have been plugged in).</summary>
    [RelayCommand]
    internal void Reload()
    {
        _loading = true;
        try
        {
            UseCabinetView = CabinetSetup.ReadCabinetView(Settings);
            AutofitIndex = CabinetSetup.ReadAutofit(Settings);
            ScreenWidth = CabinetSetup.ReadMeasure(Settings, "ScreenWidth");
            ScreenHeight = CabinetSetup.ReadMeasure(Settings, "ScreenHeight");
            ScreenInclination = CabinetSetup.ReadMeasure(Settings, "ScreenInclination");
            PlayerX = CabinetSetup.ReadMeasure(Settings, "ScreenPlayerX");
            PlayerY = CabinetSetup.ReadMeasure(Settings, "ScreenPlayerY");
            PlayerZ = CabinetSetup.ReadMeasure(Settings, "ScreenPlayerZ");
            var displays = Displays.All();
            if (displays.Any(d => !d.Named))
            {
                Status =
                    "Windows didn't give the name of a screen, so it can't be picked. Try RESCAN SCREENS.";
            }

            foreach (var w in Windows)
            {
                w.Load(displays);
            }
        }
        catch (Exception e)
        {
            Status = "Couldn't read the cabinet settings: " + e.Message;
        }
        finally
        {
            _loading = false;
        }
    }

    [RelayCommand]
    void IdentifyScreens() => Ui.ShowScreenLabels(Displays.All());

    [RelayCommand]
    void OpenCabinetIni()
    {
        VpxSetup.EnsureCabinetIni(Settings);
        Ui.OpenExternal(VpxSetup.CabinetIniPath(Settings));
    }
}

/// <summary>One VPX window's row on the cabinet page.</summary>
public sealed partial class CabinetWindowViewModel(
    MainViewModel app,
    CabinetWindow window,
    string name,
    string description
) : ChildViewModel(app)
{
    bool _loading;
    List<string> _ids = [""];

    public string Name { get; } = name;
    public string Description { get; } = description;
    public bool HasOutput => window != CabinetWindow.Playfield;

    public IReadOnlyList<string> OutputChoices { get; } =
    ["Off", "On a separate screen", "Inside the playfield"];

    public IReadOnlyList<string> RotationChoices { get; } =
    ["No turn", "A quarter turn clockwise", "Half a turn", "A quarter turn counterclockwise"];

    [ObservableProperty]
    public partial int OutputIndex { get; set; }

    /// <summary>Whether it's on a screen of its own, which is when a screen can be picked.</summary>
    public bool OnOwnScreen => !HasOutput || OutputIndex == 1;

    [ObservableProperty]
    public partial IReadOnlyList<string> DisplayChoices { get; set; } = [];

    [ObservableProperty]
    public partial int DisplayIndex { get; set; }

    [ObservableProperty]
    public partial bool Fill { get; set; }

    [ObservableProperty]
    public partial int RotationIndex { get; set; }

    internal void Load(IReadOnlyList<Display> displays)
    {
        var setup = CabinetSetup.ReadWindow(Settings, window);
        _loading = true;
        try
        {
            var ids = new List<string> { "" };
            var names = new List<string> { "Let VPX choose" };
            for (var i = 0; i < displays.Count; i++)
            {
                if (!displays[i].Named)
                {
                    continue;
                }

                ids.Add(displays[i].Id);
                names.Add($"Screen {i + 1}: {displays[i].Label}");
            }
            if (setup.Display != "" && !ids.Contains(setup.Display))
            {
                ids.Add(setup.Display);
                names.Add($"{setup.Display} (not connected)");
            }
            _ids = ids;
            DisplayChoices = names;
            DisplayIndex = ids.IndexOf(setup.Display);
            OutputIndex = setup.Output;
            Fill = setup.Fill;
            RotationIndex = setup.Rotation / 90;
        }
        finally
        {
            _loading = false;
        }
        OnPropertyChanged(nameof(OnOwnScreen));
    }

    partial void OnOutputIndexChanged(int value)
    {
        OnPropertyChanged(nameof(OnOwnScreen));
        Save();
    }

    partial void OnDisplayIndexChanged(int value) => Save();

    partial void OnFillChanged(bool value) => Save();

    partial void OnRotationIndexChanged(int value) => Save();

    void Save()
    {
        // A list being refilled reports no choice (-1): not one to save.
        if (_loading || DisplayIndex < 0 || DisplayIndex >= _ids.Count || RotationIndex < 0)
        {
            return;
        }

        try
        {
            CabinetSetup.SaveWindow(
                Settings,
                window,
                new WindowSetup(
                    HasOutput ? Math.Max(0, OutputIndex) : 1,
                    _ids[DisplayIndex],
                    Fill,
                    RotationIndex * 90
                )
            );
        }
        catch (Exception e)
        {
            App.Cabinet.Status = "Couldn't save: " + e.Message;
        }
    }
}
