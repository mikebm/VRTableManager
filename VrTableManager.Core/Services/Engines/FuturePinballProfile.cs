using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32;

namespace VrTableManager.Services;

/// <summary>Applies TerryRed's Future Pinball launch settings without invoking external batch files.</summary>
public static class FuturePinballProfile
{
    const string GamePlayerPath = @"Software\Future Pinball\GamePlayer";
    const string EditorPath = @"Software\Future Pinball\Editor";

    public static string BackupPath =>
        Path.Combine(AppSettings.DataDir, "future-pinball-settings-original.json");

    public static bool HasOriginalBackup => File.Exists(BackupPath);

    static readonly Setting[] RequiredSettings =
    [
        new(EditorPath, "LoadImagesIntoEditor", 0),
        new(GamePlayerPath, "BallDirt", 1),
        new(GamePlayerPath, "CpuAffinity", 0),
        new(GamePlayerPath, "ModelRenderQuality", 2),
        new(GamePlayerPath, "AspectRatio", 169),
        new(GamePlayerPath, "BitsPerPixel", 32),
        new(GamePlayerPath, "RenderGameRoom", 0),
        new(GamePlayerPath, "RenderOrnaments", 1),
        new(GamePlayerPath, "GlassOverlay", 0),
        new(GamePlayerPath, "LightFacets", 64),
        new(GamePlayerPath, "GlassReflections", 0),
        new(GamePlayerPath, "SuperNiceCrystal", 1),
        new(GamePlayerPath, "HighQualityPinballs", 1),
        new(GamePlayerPath, "NonPowerOf2Textures", 1),
        new(GamePlayerPath, "DisableShaders", 0),
        new(GamePlayerPath, "RubberFacets", 64),
        new(GamePlayerPath, "RubberSides", 20),
        new(GamePlayerPath, "WireGuideSides", 20),
        new(GamePlayerPath, "HighQualityTextures", 1),
        new(GamePlayerPath, "TextureCompression", 0),
        new(GamePlayerPath, "ZBufferDepth", 24),
        new(GamePlayerPath, "AnisotropicFiltering", 1),
        new(GamePlayerPath, "HardwareLights", 7),
        new(GamePlayerPath, "FlasherFlares", 1),
        new(GamePlayerPath, "PlayfieldFlares", 1),
    ];

    /// <summary>
    /// What a cabinet sets up for its screens. Cabinet play leaves these as they were before VR or desktop play
    /// changed them.
    /// </summary>
    static readonly string[] ScreenSettings =
    [
        "ArcadeMode",
        "SecondMonitorEnable",
        "RotateDegrees",
        "FullScreen",
        "AspectRatio",
        "DefaultCamera",
        "CameraFollowsTheBall",
    ];

    static Setting[] SettingsFor(bool vr, string gamePlayerPath, string editorPath) =>
        [
            new(gamePlayerPath, "ArcadeMode", 0),
            new(gamePlayerPath, "SecondMonitorEnable", 0),
            new(gamePlayerPath, "RotateDegrees", 0),
            new(gamePlayerPath, "VerticalSync", vr ? 0 : 1),
            new(gamePlayerPath, "PlayfieldReflections", vr ? 0 : 1),
            new(gamePlayerPath, "RenderBallMirrors", 1),
            new(gamePlayerPath, "AntiAliasing", 0),
            new(gamePlayerPath, "TextureFilter", 1),
            new(gamePlayerPath, "FullScreen", 1),
            new(gamePlayerPath, "DefaultCamera", 1),
            new(gamePlayerPath, "CameraFollowsTheBall", 1),
            .. RequiredSettings.Select(setting => new Setting(
                setting.RegistryPath == EditorPath ? editorPath : gamePlayerPath,
                setting.Name,
                setting.Value
            )),
        ];

    public static bool Apply(PlayMode mode) =>
        ApplyTo(mode, BackupPath, GamePlayerPath, EditorPath);

    /// <summary>
    /// Applies a mode profile. The original values are saved once before any profile value is changed.
    /// The paths are injectable so smoke tests can use an isolated registry key and backup file.
    /// </summary>
    public static bool ApplyTo(
        PlayMode mode,
        string backupPath,
        string gamePlayerPath,
        string editorPath
    )
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Future Pinball settings are Windows-only.");
        }

        return ApplyWindows(mode, backupPath, gamePlayerPath, editorPath);
    }

    [SupportedOSPlatform("windows")]
    static bool ApplyWindows(
        PlayMode mode,
        string backupPath,
        string gamePlayerPath,
        string editorPath
    )
    {
        var cabinet = mode == PlayMode.Cabinet;
        var settings = SettingsFor(mode == PlayMode.Vr, gamePlayerPath, editorPath)
            .Where(s => !cabinet || !ScreenSettings.Contains(s.Name))
            .ToArray();
        var allSettings = SettingsFor(false, gamePlayerPath, editorPath)
            .Select(s => (s.RegistryPath, s.Name))
            .Distinct()
            .ToHashSet();
        var fullBackupPath = Path.GetFullPath(backupPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullBackupPath)!);
        using var gate =
            PlayStats.AcquireLock(fullBackupPath + ".lock")
            ?? throw new IOException("Future Pinball settings are busy; try again.");

        var backedUp = !File.Exists(fullBackupPath);
        if (backedUp)
        {
            var backup = new OriginalSettings { Values = Capture(allSettings) };
            SafeFile.WriteAllText(
                fullBackupPath,
                JsonSerializer.Serialize(backup, JsonDefaults.Indented)
            );
        }
        else
        {
            ValidateBackup(ReadBackup(fullBackupPath), allSettings);
        }

        KeepScreenSettings(cabinet, fullBackupPath, gamePlayerPath, hadBackup: !backedUp);

        using var currentUser = RegistryKey.OpenBaseKey(
            RegistryHive.CurrentUser,
            RegistryView.Default
        );
        foreach (var setting in settings)
        {
            using var key =
                currentUser.CreateSubKey(setting.RegistryPath, writable: true)
                ?? throw new IOException(
                    $"Couldn't open the Future Pinball registry key {setting.RegistryPath}."
                );
            key.SetValue(setting.Name, setting.Value, RegistryValueKind.DWord);
        }

        return backedUp;
    }

    public static bool RestoreOriginal() => RestoreOriginal(BackupPath, GamePlayerPath, EditorPath);

    public static bool RestoreOriginal(string backupPath, string gamePlayerPath, string editorPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Future Pinball settings are Windows-only.");
        }

        return RestoreOriginalWindows(backupPath, gamePlayerPath, editorPath);
    }

    [SupportedOSPlatform("windows")]
    static bool RestoreOriginalWindows(string backupPath, string gamePlayerPath, string editorPath)
    {
        var fullBackupPath = Path.GetFullPath(backupPath);
        using var gate =
            PlayStats.AcquireLock(fullBackupPath + ".lock")
            ?? throw new IOException("Future Pinball settings are busy; try again.");
        if (!File.Exists(fullBackupPath))
        {
            return false;
        }

        var allSettings = SettingsFor(false, gamePlayerPath, editorPath)
            .Select(s => (s.RegistryPath, s.Name))
            .Distinct()
            .ToHashSet();
        var backup = ReadBackup(fullBackupPath);
        ValidateBackup(backup, allSettings);

        Restore(backup.Values);
        File.Delete(ScreenPath(fullBackupPath));
        return true;
    }

    /// <summary>Where the screen settings are kept while VR or desktop play has changed them.</summary>
    static string ScreenPath(string backupPath) => backupPath + ".screens.json";

    /// <summary>
    /// Before VR or desktop play changes the screen settings, saves what they are. Before cabinet play, puts them
    /// back. With no record yet but an original backup, an earlier version of the app changed them, so the originals
    /// are what's put back.
    /// </summary>
    [SupportedOSPlatform("windows")]
    static void KeepScreenSettings(
        bool cabinet,
        string backupPath,
        string gamePlayerPath,
        bool hadBackup
    )
    {
        bool IsScreen(string registryPath, string name) =>
            registryPath == gamePlayerPath && ScreenSettings.Contains(name);

        var path = ScreenPath(backupPath);
        var screens = File.Exists(path)
            ? JsonSerializer.Deserialize<ScreenState>(File.ReadAllText(path), JsonDefaults.Indented)
                ?? new()
            : new ScreenState
            {
                Changed = hadBackup,
                Values = hadBackup
                    ? ReadBackup(backupPath)
                        .Values.Where(v => IsScreen(v.RegistryPath, v.Name))
                        .ToList()
                    : [],
            };
        if (cabinet)
        {
            if (screens.Changed)
            {
                Restore(screens.Values);
                screens.Changed = false;
            }
        }
        else if (!screens.Changed)
        {
            screens.Values = Capture(ScreenSettings.Select(n => (gamePlayerPath, n)).ToHashSet());
            screens.Changed = true;
        }

        SafeFile.WriteAllText(path, JsonSerializer.Serialize(screens, JsonDefaults.Indented));
    }

    [SupportedOSPlatform("windows")]
    static void Restore(List<SavedSetting> values)
    {
        using var currentUser = RegistryKey.OpenBaseKey(
            RegistryHive.CurrentUser,
            RegistryView.Default
        );
        foreach (var saved in values)
        {
            if (saved.Existed)
            {
                using var key =
                    currentUser.CreateSubKey(saved.RegistryPath, writable: true)
                    ?? throw new IOException(
                        $"Couldn't open the Future Pinball registry key {saved.RegistryPath}."
                    );
                key.SetValue(saved.Name, RestoreValue(saved), saved.Kind!.Value);
            }
            else
            {
                using var key = currentUser.OpenSubKey(saved.RegistryPath, writable: true);
                key?.DeleteValue(saved.Name, throwOnMissingValue: false);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    static List<SavedSetting> Capture(HashSet<(string RegistryPath, string Name)> settings)
    {
        using var currentUser = RegistryKey.OpenBaseKey(
            RegistryHive.CurrentUser,
            RegistryView.Default
        );
        var saved = new List<SavedSetting>(settings.Count);
        foreach (var (registryPath, name) in settings)
        {
            using var key = currentUser.OpenSubKey(registryPath);
            var exists =
                key?.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase) == true;
            if (!exists)
            {
                saved.Add(new SavedSetting { RegistryPath = registryPath, Name = name });
                continue;
            }

            var kind = key!.GetValueKind(name);
            var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value is null)
            {
                throw new InvalidDataException(
                    $"Couldn't back up the existing Future Pinball registry value {name}."
                );
            }

            saved.Add(
                new SavedSetting
                {
                    RegistryPath = registryPath,
                    Name = name,
                    Existed = true,
                    Kind = kind,
                    Value = JsonSerializer.SerializeToElement(value, value.GetType()),
                }
            );
        }

        return saved;
    }

    static OriginalSettings ReadBackup(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<OriginalSettings>(
                    File.ReadAllText(path),
                    JsonDefaults.Indented
                )
                ?? throw new InvalidDataException(
                    "The saved Future Pinball settings backup is empty."
                );
        }
        catch (JsonException e)
        {
            throw new InvalidDataException(
                "The saved Future Pinball settings backup is invalid.",
                e
            );
        }
    }

    static void ValidateBackup(
        OriginalSettings backup,
        HashSet<(string RegistryPath, string Name)> expected
    )
    {
        if (
            backup.Values.Count != expected.Count
            || backup.Values.Any(saved =>
                !expected.Contains((saved.RegistryPath, saved.Name))
                || (saved.Existed && (saved.Kind is null || saved.Value is null))
                || (!saved.Existed && (saved.Kind is not null || saved.Value is not null))
            )
            || backup.Values.Select(saved => (saved.RegistryPath, saved.Name)).Distinct().Count()
                != expected.Count
        )
        {
            throw new InvalidDataException(
                "The saved Future Pinball settings backup doesn't match the settings VRTM manages."
            );
        }
    }

    [SupportedOSPlatform("windows")]
    static object RestoreValue(SavedSetting saved) =>
        saved.Kind switch
        {
            RegistryValueKind.String or RegistryValueKind.ExpandString =>
                saved.Value!.Value.GetString() ?? "",
            RegistryValueKind.DWord => saved.Value!.Value.GetInt32(),
            RegistryValueKind.QWord => saved.Value!.Value.GetInt64(),
            RegistryValueKind.Binary or RegistryValueKind.None =>
                saved.Value!.Value.Deserialize<byte[]>() ?? [],
            RegistryValueKind.MultiString => saved.Value!.Value.Deserialize<string[]>() ?? [],
            _ => throw new InvalidDataException(
                $"The saved Future Pinball registry value {saved.Name} has an unsupported type."
            ),
        };

    sealed record Setting(string RegistryPath, string Name, int Value);

    sealed class OriginalSettings
    {
        public List<SavedSetting> Values { get; set; } = [];
    }

    sealed class ScreenState
    {
        /// <summary>VR or desktop play has changed the screen settings since <see cref="Values"/> were saved.</summary>
        public bool Changed { get; set; }
        public List<SavedSetting> Values { get; set; } = [];
    }

    sealed class SavedSetting
    {
        public string RegistryPath { get; set; } = "";
        public string Name { get; set; } = "";
        public bool Existed { get; set; }
        public RegistryValueKind? Kind { get; set; }
        public JsonElement? Value { get; set; }
    }
}
