using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace VrTableManager.Services;

/// <summary>Reads and applies Future Pinball's current-user, device-specific Joypads profiles.</summary>
public static class FuturePinballGamepad
{
    const string RegistryPath = @"SOFTWARE\Future Pinball\GamePlayer\Joypads";
    const string XboxProfile = "Controller (Xbox One For Windows)";
    const string GenericProfile = "Joypad";
    const string DualSenseProfile = "DualSense Wireless Controller";

    public const int MaximumButtonNumber = 14;
    public const int MaximumAxisNumber = 8;
    public const int GainScale = 1000;

    static readonly string[] ControllerAxisChoices = ["-none-", "X-Axis", "Y-Axis", "Z-Axis"];

    static readonly string[] MouseAxisChoices = ["-none-", "Left-Right", "Up-Down", "Wheel"];

    public static IReadOnlyList<string> AxisChoicesForProfile(string profileName, string setting) =>
        IsMouseProfile(profileName) && IsMouseDirectionalAxis(setting)
            ? MouseAxisChoices
            : ControllerAxisChoices;

    public static bool IsAxisEnabledForProfile(string profileName, string setting) =>
        !IsMouseProfile(profileName)
        || !setting.StartsWith("JoypadNudgeAxis", StringComparison.OrdinalIgnoreCase);

    public static string FormatAxis(string profileName, string setting, int axis)
    {
        var choices = AxisChoicesForProfile(profileName, setting);
        return axis switch
        {
            -1 or -2 => choices[0],
            >= 1 and <= 3 => choices[axis],
            _ => choices[0],
        };
    }

    public static bool TryParseAxis(string profileName, string setting, string? text, out int axis)
    {
        var choices = AxisChoicesForProfile(profileName, setting);
        axis = Array.IndexOf(choices.ToArray(), text);
        if (axis == 0)
        {
            axis = -1;
            return true;
        }

        return axis > 0;
    }

    static bool IsMouseProfile(string profileName) =>
        profileName.Contains("mouse", StringComparison.OrdinalIgnoreCase);

    static bool IsMouseDirectionalAxis(string setting) =>
        setting.Equals("JoypadPlungerAxis", StringComparison.OrdinalIgnoreCase)
        || setting.StartsWith("JoypadPinballRollerAxis", StringComparison.OrdinalIgnoreCase);

    public static double GainToSliderValue(int registryValue) => registryValue / (double)GainScale;

    public static int SliderValueToGain(double gain)
    {
        if (!double.IsFinite(gain) || gain is < -2 or > 2)
        {
            throw new ArgumentOutOfRangeException(
                nameof(gain),
                gain,
                "Analog gain must be between -2 and 2."
            );
        }

        return (int)Math.Round(gain * GainScale, MidpointRounding.AwayFromZero);
    }

    public static IReadOnlyDictionary<string, string> ButtonActions { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["JoypadLeftFlipper"] = "Left flipper",
            ["JoypadRightFlipper"] = "Right flipper",
            ["JoypadInsertCoin"] = "Coin 1",
            ["JoypadStartGame"] = "Start",
            ["JoypadInsertCoin2"] = "Coin 2",
            ["JoypadInsertCoin3"] = "Coin 3",
            ["JoypadSpecial1"] = "Special 1",
            ["JoypadSpecial2"] = "Special 2",
            ["JoypadNextCamera"] = "Next camera",
            ["JoypadBackbox"] = "Backbox",
            ["JoypadExit"] = "Exit",
            ["JoypadPause"] = "Pause",
            ["JoypadToggleHud"] = "Toggle HUD",
            ["JoypadLeft2ndFlipper"] = "Left second flipper",
            ["JoypadRight2ndFlipper"] = "Right second flipper",
            ["JoypadTest"] = "Test",
            ["JoypadPinballRoller"] = "Test roller button",
            ["JoypadVolumeUp"] = "Volume up",
            ["JoypadVolumeDown"] = "Volume down",
            ["JoypadMusicUp"] = "Music up",
            ["JoypadMusicDown"] = "Music down",
            ["JoypadService"] = "Service",
        };

    public static IReadOnlyDictionary<string, string> AxisSettings { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["JoypadPlungerAxis"] = "Plunger axis",
            ["JoypadNudgeAxisX"] = "Nudge X axis",
            ["JoypadNudgeAxisY"] = "Nudge Y axis",
            ["JoypadPinballRollerAxisX"] = "Test roller X axis",
            ["JoypadPinballRollerAxisY"] = "Test roller Y axis",
        };

    public static IReadOnlyDictionary<string, string> NumericSettings { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["JoypadDeadZone"] = "Dead zone",
            ["JoypadPlungerGain"] = "Plunger gain",
            ["JoypadPlungerGainMax"] = "Plunger gain max",
            ["JoypadNudgeGainX"] = "Nudge X gain",
            ["JoypadNudgeGainXMax"] = "Nudge X gain max",
            ["JoypadNudgeGainY"] = "Nudge Y gain",
            ["JoypadNudgeGainYMax"] = "Nudge Y gain max",
            ["JoypadPinballRollerGainX"] = "Test roller X gain",
            ["JoypadPinballRollerGainXMax"] = "Test roller X gain max",
            ["JoypadPinballRollerGainY"] = "Test roller Y gain",
            ["JoypadPinballRollerGainYMax"] = "Test roller Y gain max",
        };

    public const string DigitalPlungerSetting = "JoypadDigitalPlunger";
    public const string PinballRollerSetting = "JoypadPinballRoller";
    public const string ControllerEnabledSetting = "JoypadSupport";

    public static IReadOnlyList<string> BuiltInProfiles { get; } =
    [XboxProfile, GenericProfile, DualSenseProfile];

    readonly record struct ProfileValue(string Name, int Value);

    sealed record Profile(string Name, ProfileValue[] Values);

    sealed record PreviousValue(
        RegistryKey Key,
        string Name,
        bool Existed,
        object? Value,
        RegistryValueKind Kind
    );

    static readonly Profile[] Profiles =
    [
        new(XboxProfile, Values(pinballRoller: -1)),
        new(GenericProfile, Values(pinballRoller: 9)),
        new(
            DualSenseProfile,
            Values(
                pinballRoller: -1,
                digitalPlunger: 1,
                special2: 2,
                backbox: 13,
                toggleHud: 14,
                plungerAxis: 1
            )
        ),
    ];

    [SupportedOSPlatform("windows")]
    public static IReadOnlyList<string> DiscoverProfiles()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Future Pinball controller mappings are stored in the Windows registry."
            );
        }

        using var joypads = Registry.CurrentUser.OpenSubKey(RegistryPath);
        return DiscoverProfiles(joypads);
    }

    [SupportedOSPlatform("windows")]
    public static IReadOnlyList<string> DiscoverProfiles(RegistryKey? joypads)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Future Pinball controller mappings are stored in the Windows registry."
            );
        }

        return BuiltInProfiles
            .Concat(joypads?.GetSubKeyNames() ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    [SupportedOSPlatform("windows")]
    public static string ApplyConfiguredBindings(
        IReadOnlyDictionary<string, Dictionary<string, int>> profileBindings
    )
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Future Pinball controller mappings are stored in the Windows registry."
            );
        }

        using var joypads =
            Registry.CurrentUser.CreateSubKey(RegistryPath, writable: true)
            ?? throw new IOException(
                "Couldn't open Future Pinball's current-user controller settings."
            );
        ApplyConfiguredBindings(joypads, profileBindings);
        return $"Applied settings to {profileBindings.Count} Future Pinball controller profile(s).";
    }

    [SupportedOSPlatform("windows")]
    public static Dictionary<string, int> ReadProfileSettings(string profileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Future Pinball controller mappings are stored in the Windows registry."
            );
        }

        using var joypads = Registry.CurrentUser.OpenSubKey(RegistryPath);
        return ReadProfileSettings(profileName, joypads);
    }

    [SupportedOSPlatform("windows")]
    public static Dictionary<string, int> ReadProfileSettings(
        string profileName,
        RegistryKey? joypads
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Future Pinball controller mappings are stored in the Windows registry."
            );
        }

        var settings = DefaultProfileSettings(profileName);
        using var profile = joypads?.OpenSubKey(profileName);
        if (profile == null)
        {
            return settings;
        }

        foreach (var name in settings.Keys.ToArray())
        {
            if (profile.GetValue(name) is int button)
            {
                settings[name] = button;
            }
        }

        return settings;
    }

    public static Dictionary<string, int> DefaultProfileSettings(string profileName) =>
        (
            Profiles
                .FirstOrDefault(profile =>
                    profile.Name.Equals(profileName, StringComparison.OrdinalIgnoreCase)
                )
                ?.Values
            ?? Values(pinballRoller: -1)
        ).ToDictionary(value => value.Name, value => value.Value, StringComparer.OrdinalIgnoreCase);

    static HashSet<string> ManagedSettings { get; } =
        new(
            ButtonActions
                .Keys.Concat(AxisSettings.Keys)
                .Concat(NumericSettings.Keys)
                .Append(DigitalPlungerSetting)
                .Append(PinballRollerSetting)
                .Append(ControllerEnabledSetting),
            StringComparer.OrdinalIgnoreCase
        );

    [SupportedOSPlatform("windows")]
    public static void ApplyConfiguredBindings(
        RegistryKey joypads,
        IReadOnlyDictionary<string, Dictionary<string, int>> profileBindings
    )
    {
        ArgumentNullException.ThrowIfNull(joypads);
        ArgumentNullException.ThrowIfNull(profileBindings);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Future Pinball controller mappings are stored in the Windows registry."
            );
        }

        foreach (var (profileName, bindings) in profileBindings)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(profileName);
            ArgumentNullException.ThrowIfNull(bindings);
            ValidateProfileSettings(bindings);
        }

        var openedProfiles = new Dictionary<string, RegistryKey>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var previous = new List<PreviousValue>();
            try
            {
                foreach (var (profileName, bindings) in profileBindings)
                {
                    if (!openedProfiles.TryGetValue(profileName, out var key))
                    {
                        key =
                            joypads.CreateSubKey(profileName, writable: true)
                            ?? throw new IOException(
                                $"Couldn't open Future Pinball's {profileName} controller profile."
                            );
                        openedProfiles.Add(profileName, key);
                    }

                    var values = ValuesFor(profileName, bindings);
                    foreach (var value in values)
                    {
                        var existed = key.GetValueNames()
                            .Contains(value.Name, StringComparer.OrdinalIgnoreCase);
                        var oldValue = existed
                            ? key.GetValue(
                                value.Name,
                                null,
                                RegistryValueOptions.DoNotExpandEnvironmentNames
                            )
                            : null;
                        var oldKind = existed
                            ? key.GetValueKind(value.Name)
                            : RegistryValueKind.DWord;
                        previous.Add(
                            new PreviousValue(key, value.Name, existed, oldValue, oldKind)
                        );
                        key.SetValue(value.Name, value.Value, RegistryValueKind.DWord);
                    }
                }
            }
            catch (Exception writeError)
            {
                var rollbackErrors = new List<Exception>();
                foreach (var old in previous.AsEnumerable().Reverse())
                {
                    try
                    {
                        if (old.Existed)
                        {
                            RestoreValue(old);
                        }
                        else
                        {
                            old.Key.DeleteValue(old.Name, throwOnMissingValue: false);
                        }
                    }
                    catch (Exception rollbackError)
                    {
                        rollbackErrors.Add(rollbackError);
                    }
                }

                if (rollbackErrors.Count > 0)
                {
                    throw new IOException(
                        "Future Pinball's controller mappings could not be fully written or rolled back.",
                        new AggregateException(new[] { writeError }.Concat(rollbackErrors))
                    );
                }

                ExceptionDispatchInfo.Capture(writeError).Throw();
                throw;
            }
        }
        finally
        {
            foreach (var key in openedProfiles.Values)
            {
                key.Dispose();
            }
        }
    }

    static void ValidateProfileSettings(IReadOnlyDictionary<string, int> bindings)
    {
        foreach (var (name, value) in bindings)
        {
            ValidateSetting(name, value);
        }
    }

    public static void ValidateSetting(string name, int value)
    {
        if (!ManagedSettings.Contains(name))
        {
            throw new ArgumentException(
                $"Unsupported Future Pinball setting: {name}",
                nameof(name)
            );
        }

        if (
            ButtonActions.ContainsKey(name)
            && value is not (-1 or -2)
            && value is < 1 or > MaximumButtonNumber
        )
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                $"Future Pinball button numbers must be -1 (unassigned) or 1–{MaximumButtonNumber}."
            );
        }

        if (
            AxisSettings.ContainsKey(name)
            && value is not (-1 or -2)
            && value is < 1 or > MaximumAxisNumber
        )
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                $"Future Pinball axis numbers must be -1 (unassigned) or 1–{MaximumAxisNumber}."
            );
        }

        if (
            name.Equals(DigitalPlungerSetting, StringComparison.OrdinalIgnoreCase)
            && value is not (0 or 1)
        )
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Digital plunger must be off or on."
            );
        }

        if (
            name.Equals(ControllerEnabledSetting, StringComparison.OrdinalIgnoreCase)
            && value is not (0 or 1)
        )
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Controller support must be off or on."
            );
        }

        if (
            name.Equals("JoypadDeadZone", StringComparison.OrdinalIgnoreCase)
            && value is < 0 or > 100
        )
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Dead zone must be between 0 and 100."
            );
        }

        if (name.EndsWith("Max", StringComparison.OrdinalIgnoreCase) && value is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Maximum gain must be between 1 and 100."
            );
        }

        if (
            NumericSettings.ContainsKey(name)
            && !name.Equals("JoypadDeadZone", StringComparison.OrdinalIgnoreCase)
            && !name.EndsWith("Max", StringComparison.OrdinalIgnoreCase)
            && value is < -2000 or > 2000
        )
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Analog gain must be between -2 and 2."
            );
        }

        if (
            NumericSettings.ContainsKey(name)
            && !name.Equals("JoypadDeadZone", StringComparison.OrdinalIgnoreCase)
            && !name.EndsWith("Max", StringComparison.OrdinalIgnoreCase)
            && value is < -2000 or > 2000
        )
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Analog gain must be between -2 and 2."
            );
        }
    }

    static ProfileValue[] ValuesFor(string profileName, IReadOnlyDictionary<string, int> bindings)
    {
        var template = Profiles.FirstOrDefault(profile =>
            profile.Name.Equals(profileName, StringComparison.OrdinalIgnoreCase)
        );
        var values = template?.Values.ToList() ?? [new ProfileValue(ControllerEnabledSetting, 1)];
        foreach (var (name, button) in bindings)
        {
            var index = values.FindIndex(value =>
                value.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            );
            if (index >= 0)
            {
                values[index] = values[index] with { Value = button };
            }
            else
            {
                values.Add(new ProfileValue(name, button));
            }
        }

        return values.ToArray();
    }

    [SupportedOSPlatform("windows")]
    static void RestoreValue(PreviousValue old) => old.Key.SetValue(old.Name, old.Value!, old.Kind);

    static ProfileValue[] Values(
        int pinballRoller,
        int digitalPlunger = 0,
        int special2 = 1,
        int backbox = -1,
        int toggleHud = -1,
        int plungerAxis = 2
    ) =>
        [
            new("JoypadSupport", 1),
            new("JoypadDigitalPlunger", digitalPlunger),
            new("JoypadDeadZone", 100),
            new("JoypadLeftFlipper", 4),
            new("JoypadRightFlipper", 5),
            new("JoypadInsertCoin", 6),
            new("JoypadStartGame", 7),
            new("JoypadSpecial1", 3),
            new("JoypadSpecial2", special2),
            new("JoypadNextCamera", -1),
            new("JoypadBackbox", backbox),
            new("JoypadExit", -1),
            new("JoypadPause", -1),
            new("JoypadToggleHud", toggleHud),
            new("JoypadInsertCoin2", -1),
            new("JoypadInsertCoin3", -1),
            new("JoypadLeft2ndFlipper", -1),
            new("JoypadRight2ndFlipper", -1),
            new("JoypadTest", -1),
            new("JoypadVolumeUp", -1),
            new("JoypadVolumeDown", -1),
            new("JoypadMusicUp", -1),
            new("JoypadMusicDown", -1),
            new("JoypadService", -1),
            new("JoypadPinballRoller", pinballRoller),
            new("JoypadPlungerGain", 1000),
            new("JoypadPlungerGainMax", 2),
            new("JoypadNudgeAxisX", -1),
            new("JoypadNudgeGainX", 1000),
            new("JoypadNudgeGainXMax", 2),
            new("JoypadNudgeAxisY", -1),
            new("JoypadNudgeGainY", 1000),
            new("JoypadNudgeGainYMax", 2),
            new("JoypadPinballRollerAxisX", -1),
            new("JoypadPinballRollerGainX", 1000),
            new("JoypadPinballRollerGainXMax", 2),
            new("JoypadPinballRollerAxisY", -1),
            new("JoypadPinballRollerGainY", 1000),
            new("JoypadPinballRollerGainYMax", 2),
            new("JoypadPlungerAxis", plungerAxis),
        ];
}
