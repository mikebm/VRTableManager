using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

/// <summary>One VPX action on Setup → VPX controls: its desktop and VR bindings.</summary>
public sealed partial class ControlRow(VpxKeyMap.Control control, bool firstInGroup)
    : ObservableObject
{
    public VpxKeyMap.Control Control { get; } = control;
    public string Label => Control.Label;

    /// <summary>The group's heading, on its first row only.</summary>
    public string GroupHeader { get; } = firstInGroup ? control.Group.ToUpperInvariant() : "";

    [ObservableProperty]
    public partial string DesktopKeys { get; set; } = "";

    [ObservableProperty]
    public partial string VrKeys { get; set; } = "";

    [ObservableProperty]
    public partial string CabinetKeys { get; set; } = "";

    /// <summary>Waiting for the key to give this action.</summary>
    [ObservableProperty]
    public partial bool IsCapturing { get; set; }

    /// <summary>While it waits: the key is added to the action's keys (ADD) rather than replacing them (SET).</summary>
    public bool CaptureAdds { get; set; }
}

public sealed partial class FuturePinballSettingRow(
    string setting,
    string label,
    string kind,
    string value,
    IReadOnlyList<string> choices
) : ObservableObject
{
    public string Setting { get; } = setting;
    public string Label { get; } = label;
    public string Kind { get; } = kind;
    public bool IsChoice => Choices.Count > 0;
    public IReadOnlyList<string> Choices { get; } = choices;

    [ObservableProperty]
    public partial string Value { get; set; } = value;
}

public sealed partial class FuturePinballAnalogRow(
    string label,
    string axisSetting,
    string gainSetting,
    string axis,
    double gain,
    IReadOnlyList<string> axisChoices,
    bool isEnabled
) : ObservableObject
{
    public string Label { get; } = label;
    public string AxisSetting { get; } = axisSetting;
    public string GainSetting { get; } = gainSetting;

    [ObservableProperty]
    public partial IReadOnlyList<string> AxisChoices { get; set; } = axisChoices;

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = isEnabled;

    [ObservableProperty]
    public partial string Axis { get; set; } = axis;

    [ObservableProperty]
    public partial double Gain { get; set; } = gain;

    public string GainDisplay =>
        Gain.ToString("+0.##;-0.##;0.##", System.Globalization.CultureInfo.InvariantCulture);

    partial void OnGainChanged(double value) => OnPropertyChanged(nameof(GainDisplay));
}

// Setup → VPX controls: VPX's keyboard mappings, set here instead of in VPX's in-game menu.
public sealed partial class ControlsViewModel(MainViewModel app) : ChildViewModel(app)
{
    bool _updatingFuturePinballRows;

    public IReadOnlyList<string> FuturePinballButtonChoices { get; } =
    [
        "Not assigned",
        "Disabled",
        .. Enumerable.Range(1, FuturePinballGamepad.MaximumButtonNumber).Select(n => $"Button {n}"),
    ];

    public ObservableCollection<string> FuturePinballProfiles { get; } = [];
    public ObservableCollection<FuturePinballSettingRow> FuturePinballButtonRows { get; } = [];
    public ObservableCollection<FuturePinballAnalogRow> FuturePinballAnalogRows { get; } = [];

    [ObservableProperty]
    public partial string? SelectedFuturePinballProfile { get; set; } =
        FuturePinballGamepad.BuiltInProfiles[0];

    partial void OnSelectedFuturePinballProfileChanged(string? value)
    {
        if (value == null || FindFuturePinballBindings(value) is not { } settings)
        {
            return;
        }

        RefreshFuturePinballRows(settings);
    }

    /// <summary>Result of loading or applying Future Pinball controller profiles.</summary>
    [ObservableProperty]
    public partial string FuturePinballGamepadStatus { get; set; } = "";

    [RelayCommand]
    async Task ApplyFuturePinballBindingsAsync()
    {
        var pick = await Ui.ChoiceAsync(
            "Apply Future Pinball controller settings?",
            $"This writes the settings for {SelectedFuturePinballProfile} to its Future Pinball controller profile. Other device profiles are not changed.",
            ["APPLY SETTINGS", "CANCEL"]
        );
        if (pick != 0)
        {
            return;
        }

        try
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException(
                    "Future Pinball controller mappings are stored in the Windows registry."
                );
            }

            if (
                SelectedFuturePinballProfile is not { } profile
                || FindFuturePinballBindings(profile) is not { } values
            )
            {
                throw new InvalidOperationException(
                    "Choose a Future Pinball controller profile first."
                );
            }

            FuturePinballGamepadStatus =
                "✓ "
                + FuturePinballGamepad.ApplyConfiguredBindings(
                    new Dictionary<string, Dictionary<string, int>>(
                        StringComparer.OrdinalIgnoreCase
                    )
                    {
                        [profile] = values,
                    }
                );
        }
        catch (Exception e)
        {
            FuturePinballGamepadStatus =
                "Couldn't apply Future Pinball's controller mappings: " + e.Message;
        }
    }

    /// <summary>Result of the last "use my desktop controls" import, shown under the button.</summary>
    [ObservableProperty]
    public partial string ControlsStatus { get; set; } = "";

    [RelayCommand]
    async Task ImportDesktopControlsAsync()
    {
        var desktop = VpxInput.FindDesktopIni(Settings);
        if (desktop == null)
        {
            ControlsStatus =
                "No desktop VPX controls found. Map them once in desktop VPX (or in VR with the in-game menu); VR keeps them after that.";
            return;
        }
        var pick = await Ui.ChoiceAsync(
            "Use your desktop VPX controls in VR?",
            $"Copies the controls from\n{desktop}\ninto the VR settings file. Buttons mapped to the VR controllers are kept; "
                + "keyboard, gamepad and cabinet buttons are replaced by the desktop ones.",
            ["COPY CONTROLS", "CANCEL"]
        );
        if (pick != 0)
        {
            return;
        }

        try
        {
            VpxSetup.EnsureVrIni(Settings);
            ControlsStatus = "✓ " + VpxInput.Import(Settings);
        }
        catch (Exception e)
        {
            ControlsStatus = "Couldn't copy the controls: " + e.Message;
        }
        RefreshControls(); // the VR column shows the copied keys
    }

    public ObservableCollection<ControlRow> ControlRows { get; } = [];

    /// <summary>Where a key set here is saved, in <see cref="ControlsTarget"/> order.</summary>
    public string[] ControlsTargets { get; } =
    [
        "Desktop, VR and cabinet play (your own VPinballX.ini)",
        "VR play only",
        "Desktop play only",
        "Cabinet play only",
    ];

    [ObservableProperty]
    public partial int ControlsTargetIndex { get; set; }

    partial void OnControlsTargetIndexChanged(int value)
    {
        if (value < 0 || (int)Settings.ControlsTarget == value)
        {
            return;
        }

        Settings.ControlsTarget = (ControlsTarget)value;
        Settings.Save();
    }

    /// <summary>VPX 10.8.1 or later: the only format this writes.</summary>
    [ObservableProperty]
    public partial bool ControlsSupported { get; set; }

    /// <summary>What the last key change did (or why it didn't), shown above the list.</summary>
    [ObservableProperty]
    public partial string KeyMapStatus { get; set; } = "";

    /// <summary>The row waiting for a key, or null.</summary>
    public ControlRow? CapturingRow => ControlRows.FirstOrDefault(r => r.IsCapturing);

    /// <summary>Reads the keys desktop and VR play use now.</summary>
    public void RefreshControls()
    {
        ControlsTargetIndex = (int)Settings.ControlsTarget;
        RefreshFuturePinballProfiles();
        var cabinet = VpxIniLayers.Effective(Settings, PlayMode.Cabinet);
        try
        {
            ControlsSupported = VpxKeyMap.IsSupported(Settings);
            var desktop = VpxIniLayers.Effective(Settings, vr: false);
            var vr = VpxIniLayers.Effective(Settings, vr: true);
            if (ControlRows.Count == 0)
            {
                string? group = null;
                foreach (var c in VpxKeyMap.Controls)
                {
                    ControlRows.Add(new ControlRow(c, c.Group != group));
                    group = c.Group;
                }
            }

            foreach (var row in ControlRows)
            {
                var c = row.Control;
                row.DesktopKeys = VpxKeyMap.Describe(
                    VpxKeyMap.Value(desktop, c.Mapping),
                    c.DefaultKey,
                    d => ControllerName(d, desktop)
                );
                row.VrKeys = VpxKeyMap.Describe(
                    VpxKeyMap.Value(vr, c.Mapping),
                    c.DefaultKey,
                    d => ControllerName(d, vr)
                );
                row.CabinetKeys = VpxKeyMap.Describe(
                    VpxKeyMap.Value(cabinet, c.Mapping),
                    c.DefaultKey,
                    d => ControllerName(d, cabinet)
                );
            }
        }
        catch (Exception e)
        {
            KeyMapStatus = "Couldn't read VPX's controls: " + e.Message;
        }
    }

    void RefreshFuturePinballProfiles()
    {
        Settings.FuturePinballGamepadBindings ??= new(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<string> profiles = FuturePinballGamepad.BuiltInProfiles;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                profiles = FuturePinballGamepad.DiscoverProfiles();
            }
            catch (Exception e)
            {
                FuturePinballGamepadStatus =
                    "Couldn't read Future Pinball's controller profiles: " + e.Message;
            }
        }

        var savedProfiles = Settings.FuturePinballGamepadBindings;
        var settingsChanged = false;
        foreach (var profile in profiles)
        {
            Dictionary<string, int>? actual = null;
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    actual = FuturePinballGamepad.ReadProfileSettings(profile);
                }
                catch (Exception e)
                {
                    FuturePinballGamepadStatus =
                        "Couldn't read Future Pinball's " + profile + " mappings: " + e.Message;
                }
            }

            var bindings = FindFuturePinballBindings(profile);
            if (bindings == null)
            {
                bindings = actual ?? FuturePinballGamepad.DefaultProfileSettings(profile);
                savedProfiles[profile] = bindings;
                settingsChanged = true;
            }
            else if (actual != null)
            {
                foreach (var (key, value) in actual)
                {
                    if (!bindings.ContainsKey(key))
                    {
                        bindings[key] = value;
                        settingsChanged = true;
                    }
                }
            }
        }

        if (!FuturePinballProfiles.SequenceEqual(profiles, StringComparer.OrdinalIgnoreCase))
        {
            FuturePinballProfiles.Clear();
            foreach (var profile in profiles)
            {
                FuturePinballProfiles.Add(profile);
            }
        }

        if (
            SelectedFuturePinballProfile is not { } selected
            || !profiles.Contains(selected, StringComparer.OrdinalIgnoreCase)
        )
        {
            SelectedFuturePinballProfile = profiles[0];
        }
        else
        {
            OnSelectedFuturePinballProfileChanged(selected);
        }

        if (
            SelectedFuturePinballProfile is { } selectedProfile
            && FindFuturePinballBindings(selectedProfile) is { } selectedSettings
        )
        {
            RefreshFuturePinballRows(selectedSettings);
        }

        if (settingsChanged)
        {
            try
            {
                Settings.Save();
            }
            catch (Exception e)
            {
                FuturePinballGamepadStatus =
                    "Couldn't save discovered Future Pinball profiles: " + e.Message;
            }
        }
    }

    Dictionary<string, int>? FindFuturePinballBindings(string profileName) =>
        Settings
            .FuturePinballGamepadBindings.FirstOrDefault(pair =>
                pair.Key.Equals(profileName, StringComparison.OrdinalIgnoreCase)
            )
            .Value;

    void RefreshFuturePinballRows(IReadOnlyDictionary<string, int> settings)
    {
        _updatingFuturePinballRows = true;
        try
        {
            if (FuturePinballButtonRows.Count == 0)
            {
                foreach (var (setting, label) in FuturePinballGamepad.ButtonActions)
                {
                    AddSettingRow(
                        FuturePinballButtonRows,
                        NewSettingRow(setting, label, "button", settings)
                    );
                }

                var analogSettings = new[]
                {
                    ("Plunger", "JoypadPlungerAxis", "JoypadPlungerGain"),
                    ("Nudge X", "JoypadNudgeAxisX", "JoypadNudgeGainX"),
                    ("Nudge Y", "JoypadNudgeAxisY", "JoypadNudgeGainY"),
                    ("Test Roller X", "JoypadPinballRollerAxisX", "JoypadPinballRollerGainX"),
                    ("Test Roller Y", "JoypadPinballRollerAxisY", "JoypadPinballRollerGainY"),
                };
                foreach (var (label, axisSetting, gainSetting) in analogSettings)
                {
                    var row = NewAnalogRow(label, axisSetting, gainSetting, settings);
                    row.PropertyChanged += SaveFuturePinballAnalogSetting;
                    FuturePinballAnalogRows.Add(row);
                }
            }

            foreach (var row in FuturePinballButtonRows)
            {
                if (settings.TryGetValue(row.Setting, out var value))
                {
                    row.Value = FormatSettingValue(row.Kind, value);
                }
            }

            foreach (var row in FuturePinballAnalogRows)
            {
                var profile = SelectedFuturePinballProfile ?? "";
                row.AxisChoices = FuturePinballGamepad.AxisChoicesForProfile(
                    profile,
                    row.AxisSetting
                );
                row.IsEnabled = FuturePinballGamepad.IsAxisEnabledForProfile(
                    profile,
                    row.AxisSetting
                );
                if (settings.TryGetValue(row.AxisSetting, out var axis))
                {
                    row.Axis = FuturePinballGamepad.FormatAxis(profile, row.AxisSetting, axis);
                }

                if (settings.TryGetValue(row.GainSetting, out var gain))
                {
                    row.Gain = gain / 1000d;
                }
            }
        }
        finally
        {
            _updatingFuturePinballRows = false;
        }
    }

    void AddSettingRow(
        ObservableCollection<FuturePinballSettingRow> rows,
        FuturePinballSettingRow row
    )
    {
        row.PropertyChanged += SaveFuturePinballSetting;
        rows.Add(row);
    }

    FuturePinballAnalogRow NewAnalogRow(
        string label,
        string axisSetting,
        string gainSetting,
        IReadOnlyDictionary<string, int> settings
    ) =>
        new(
            label,
            axisSetting,
            gainSetting,
            FuturePinballGamepad.FormatAxis(
                SelectedFuturePinballProfile ?? "",
                axisSetting,
                settings.GetValueOrDefault(axisSetting, -1)
            ),
            settings.GetValueOrDefault(gainSetting, 1000) / 1000d,
            FuturePinballGamepad.AxisChoicesForProfile(
                SelectedFuturePinballProfile ?? "",
                axisSetting
            ),
            FuturePinballGamepad.IsAxisEnabledForProfile(
                SelectedFuturePinballProfile ?? "",
                axisSetting
            )
        );

    FuturePinballSettingRow NewSettingRow(
        string setting,
        string label,
        string kind,
        IReadOnlyDictionary<string, int> settings
    )
    {
        var choices = kind switch
        {
            "button" => FuturePinballButtonChoices,
            _ => Array.Empty<string>(),
        };
        var value = settings.GetValueOrDefault(setting, -1);
        return new FuturePinballSettingRow(
            setting,
            label,
            kind,
            FormatSettingValue(kind, value),
            choices
        );
    }

    void SaveFuturePinballSetting(object? sender, PropertyChangedEventArgs e)
    {
        if (
            _updatingFuturePinballRows
            || e.PropertyName != nameof(FuturePinballSettingRow.Value)
            || sender is not FuturePinballSettingRow row
            || SelectedFuturePinballProfile is not { } profile
            || FindFuturePinballBindings(profile) is not { } settings
        )
        {
            return;
        }

        if (!TryParseSettingValue(row.Kind, row.Value, out var value))
        {
            FuturePinballGamepadStatus = $"Enter a valid {row.Label.ToLowerInvariant()} value.";
            return;
        }

        try
        {
            FuturePinballGamepad.ValidateSetting(row.Setting, value);
            settings[row.Setting] = value;
            Settings.Save();
            FuturePinballGamepadStatus =
                "Saved Future Pinball settings. Apply them to update the selected controller profile.";
        }
        catch (Exception ex)
        {
            FuturePinballGamepadStatus = "Couldn't save Future Pinball settings: " + ex.Message;
        }
    }

    void SaveFuturePinballAnalogSetting(object? sender, PropertyChangedEventArgs e)
    {
        if (
            _updatingFuturePinballRows
            || sender is not FuturePinballAnalogRow row
            || SelectedFuturePinballProfile is not { } profile
            || FindFuturePinballBindings(profile) is not { } settings
        )
        {
            return;
        }

        string setting;
        int value;
        if (e.PropertyName == nameof(FuturePinballAnalogRow.Axis))
        {
            setting = row.AxisSetting;
            if (
                SelectedFuturePinballProfile is not { } selectedProfile
                || !FuturePinballGamepad.TryParseAxis(
                    selectedProfile,
                    row.AxisSetting,
                    row.Axis,
                    out value
                )
            )
            {
                FuturePinballGamepadStatus = $"Choose a valid {row.Label} axis.";
                return;
            }
        }
        else if (e.PropertyName == nameof(FuturePinballAnalogRow.Gain))
        {
            setting = row.GainSetting;
            value = (int)Math.Round(row.Gain * 1000, MidpointRounding.AwayFromZero);
        }
        else
        {
            return;
        }

        try
        {
            FuturePinballGamepad.ValidateSetting(setting, value);
            settings[setting] = value;
            Settings.Save();
            FuturePinballGamepadStatus =
                "Saved Future Pinball settings. Apply them to update the selected controller profile.";
        }
        catch (Exception ex)
        {
            FuturePinballGamepadStatus = "Couldn't save Future Pinball settings: " + ex.Message;
        }
    }

    static string FormatSettingValue(string kind, int value) =>
        kind switch
        {
            "button" => value switch
            {
                -1 => "Not assigned",
                -2 => "Disabled",
                _ => $"Button {value}",
            },
            "toggle" => value == 0 ? "Off" : "On",
            _ => value.ToString(),
        };

    static bool TryParseSettingValue(string kind, string? text, out int value)
    {
        if (kind == "button")
        {
            if (text == "Not assigned")
            {
                value = -1;
                return true;
            }
            if (text == "Disabled")
            {
                value = -2;
                return true;
            }

            if (
                text is { } choice
                && choice.StartsWith("Button ", StringComparison.Ordinal)
                && int.TryParse(choice.AsSpan("Button ".Length), out value)
            )
            {
                return true;
            }
        }
        else if (kind == "toggle")
        {
            if (text == "Off")
            {
                value = 0;
                return true;
            }

            if (text == "On")
            {
                value = 1;
                return true;
            }
        }
        else if (int.TryParse(text, out value))
        {
            return true;
        }

        value = -1;
        return false;
    }

    /// <summary>Controller names by device (<c>SDLJoy_…_1</c>), from VPX's settings and the controllers seen here.</summary>
    readonly Dictionary<string, string> _controllerNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The controllers watched while a row waits; null otherwise (VPX's SDL library isn't held).</summary>
    JoystickCapture? _joysticks;

    Avalonia.Threading.DispatcherTimer? _joystickTimer;

    string? ControllerName(
        string device,
        IReadOnlyDictionary<(string Section, string Key), string> ini
    ) =>
        _controllerNames.TryGetValue(device, out var n) ? n
        : ini.GetValueOrDefault((VpxInput.Section, $"Device.{device}.Name"))
            is { Length: > 0 } saved
            ? saved
        : null;

    /// <summary>SET on a row: wait for the key that replaces its keyboard keys (click again to stop waiting).</summary>
    [RelayCommand]
    void CaptureKey(ControlRow row) => StartCapture(row, adds: false);

    /// <summary>ADD on a row: wait for one more key for it, its other keys still working.</summary>
    [RelayCommand]
    void AddKey(ControlRow row) => StartCapture(row, adds: true);

    void StartCapture(ControlRow row, bool adds)
    {
        var was = row.IsCapturing;
        foreach (var r in ControlRows)
        {
            r.IsCapturing = false;
        }

        row.CaptureAdds = adds;
        row.IsCapturing = !was;
        if (!row.IsCapturing)
        {
            PauseControllers();
            KeyMapStatus = "";
            return;
        }

        var controllers = WatchControllers(out var why);
        KeyMapStatus =
            (
                adds
                    ? $"Press the key or controller button to add to {row.Label}."
                    : $"Press the key or controller button for {row.Label}."
            )
            + " Click the button again to cancel."
            + (
                why != null ? " " + why
                : controllers == 0
                    ? " (No controller is plugged in: plug one in now, or use the keyboard.)"
                : ""
            );
    }

    /// <summary>
    /// Starts reading game controllers and cabinet boards through VPX's SDL library, polled on the UI thread. The
    /// library stays loaded while the Controls section is open (<see cref="ReleaseControllers"/>). Returns how many
    /// are plugged in; <paramref name="why"/> says why they can't be read (no VPX yet).
    /// </summary>
    int WatchControllers(out string? why)
    {
        why = null;
        if (_joysticks == null)
        {
            _joysticks = JoystickCapture.TryOpen(Settings, out why);
            if (_joysticks == null)
            {
                return 0;
            }
        }
        else
        {
            _joysticks.Restart(); // what's held now doesn't count
        }

        if (_joystickTimer == null)
        {
            _joystickTimer = new Avalonia.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(30),
            };
            _joystickTimer.Tick += (_, _) => PollControllers();
            _joystickTimer.Start();
        }

        return _joysticks.Count;
    }

    /// <summary>No row waits: stop polling, keeping the library for the next SET or ADD.</summary>
    void PauseControllers()
    {
        _joystickTimer?.Stop();
        _joystickTimer = null;
        if (_joysticks != null)
        {
            foreach (var (device, name) in _joysticks.Names)
            {
                _controllerNames[device] = name;
            }
        }
    }

    /// <summary>
    /// Leaving the Controls section, the window or the app: lets VPX's SDL library go, so a VPX update can replace it.
    /// </summary>
    public void ReleaseControllers()
    {
        PauseControllers();
        if (_joysticks == null)
        {
            return;
        }

        var joysticks = _joysticks;
        _joysticks = null;
        try
        {
            joysticks.Dispose();
        }
        catch (Exception e)
        {
            KeyMapStatus = "Couldn't close the controllers: " + e.Message;
        }
    }

    void PollControllers()
    {
        if (_joysticks == null)
        {
            return;
        }

        if (CapturingRow is not { } row)
        {
            PauseControllers();
            return;
        }

        try
        {
            if (_joysticks.Poll() is { } pressed)
            {
                foreach (var (device, name) in _joysticks.Names)
                {
                    _controllerNames[device] = name;
                }

                Capture(row, pressed.Binding);
            }
        }
        catch (Exception e)
        {
            ReleaseControllers();
            KeyMapStatus =
                "Couldn't read the controllers: " + e.Message + " The keyboard still works.";
        }
    }

    /// <summary>RESET on a row: its keyboard key back to VPX's default, where "Save keys for" points.</summary>
    [RelayCommand]
    void ResetKey(ControlRow row)
    {
        CancelKeyCapture();
        try
        {
            var target = Settings.ControlsTarget;
            var status = VpxKeyMap.Reset(Settings, row.Control.Mapping, target);
            KeyMapStatus =
                status + AlsoDoes(row, VpxKeyMap.KeyInput(row.Control.DefaultKey), target);
        }
        catch (Exception e)
        {
            KeyMapStatus = "Couldn't reset the key: " + e.Message;
        }

        RefreshControls();
    }

    public void CancelKeyCapture()
    {
        PauseControllers();
        if (CapturingRow is { } row)
        {
            row.IsCapturing = false;
            KeyMapStatus = "";
        }
    }

    /// <summary>
    /// The key pressed while a row waits, by its physical key's name (Avalonia's <c>PhysicalKey</c>). Returns whether
    /// a row was waiting, so the key goes nowhere else.
    /// </summary>
    public bool KeyPressedForCapture(string physicalKey)
    {
        if (CapturingRow is not { } row)
        {
            return false;
        }

        if (VpxKeyMap.FromCode(physicalKey) is not { } sdl)
        {
            KeyMapStatus =
                $"VPX can't use that key ({physicalKey}). Press another, or click the button again to cancel.";
            return true;
        }

        Capture(row, VpxKeyMap.KeyInput(sdl));
        return true;
    }

    /// <summary>The key or controller button given to the waiting row: saved where "Save keys for" points.</summary>
    void Capture(ControlRow row, string input)
    {
        row.IsCapturing = false;
        PauseControllers();
        var target = Settings.ControlsTarget; // the saved choice, not the dropdown's index (-1 while it's torn down)
        string? Name(string d) => _controllerNames.GetValueOrDefault(d);
        try
        {
            var status = row.CaptureAdds
                ? VpxKeyMap.Add(Settings, row.Control.Mapping, input, target, Name)
                : VpxKeyMap.Set(Settings, row.Control.Mapping, input, target, Name);
            KeyMapStatus = status + AlsoDoes(row, input, target);
        }
        catch (Exception e)
        {
            KeyMapStatus = "Couldn't save it: " + e.Message;
        }

        RefreshControls();
    }

    /// <summary>" Z also does: Nudge left." when other actions use the input where it now applies, else "".</summary>
    string AlsoDoes(ControlRow row, string input, ControlsTarget target)
    {
        // The modes the key now applies in: all of them for "desktop and VR".
        var modes = target switch
        {
            ControlsTarget.VrOnly => new[] { PlayMode.Vr },
            ControlsTarget.DesktopOnly => [PlayMode.Desktop],
            ControlsTarget.CabinetOnly => [PlayMode.Cabinet],
            _ => [PlayMode.Desktop, PlayMode.Vr, PlayMode.Cabinet],
        };
        var shared = modes
            .SelectMany(mode =>
                VpxKeyMap.SharedWith(
                    VpxIniLayers.Effective(Settings, mode),
                    row.Control.Mapping,
                    input
                )
            )
            .Distinct()
            .ToList();
        return shared.Count > 0
            ? $" {VpxKeyMap.InputName(input, d => _controllerNames.GetValueOrDefault(d))} also does: {string.Join(", ", shared)}."
            : "";
    }
}
