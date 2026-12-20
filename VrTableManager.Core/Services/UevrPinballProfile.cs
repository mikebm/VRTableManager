using System.Runtime.InteropServices;

namespace VrTableManager.Services;

/// <summary>One UEVR setting the pinball profile sets, and why (shown on the Setup tab).</summary>
public sealed record UevrSetting(string Key, string Value, string Why);

public sealed record UevrApplyResult(bool BackedUp, List<string> Changed);

/// <summary>
/// UEVR settings tuned for Zen's pinball games (Pinball FX, Pinball M), written into the game's
/// UEVR profile (%APPDATA%\UnrealVRMod\&lt;game process&gt;\config.txt) before each VR launch.
///
/// Only the keys below are touched; everything else in the profile stays as UEVR or the user left
/// it. The first time, the original file is copied to config.vrtm-original.txt so it can be restored.
/// Key names are from UEVR's source (mods/VR.hpp, mods/FrameworkConfig.hpp; config.txt uses
/// "&lt;Section&gt;_&lt;Name&gt;").
///
/// Not set here: OpenXR vs OpenVR. UEVR's injector writes Frontend_RequestedRuntime itself on every
/// injection from the choice in its own window, so the app only reads it (<see cref="LastRuntime"/>).
/// </summary>
public static class UevrPinballProfile
{
    public const string SkipScanKey = "VR_Compatibility_SkipUObjectArrayInit";
    public const string ControllersKey = "VR_ControllersAllowed";

    /// <summary>The settings for a launch without the Quest controllers.</summary>
    public static readonly IReadOnlyList<UevrSetting> Settings =
    [
        // Skipping UEVR's object scan was once tried against the startup crash; pfx_fix.dll fixes that.
        new(SkipScanKey, "false", "UEVR's default, which the steady camera script needs."),
        new(
            "VR_DecoupledPitch",
            "true",
            "Keeps the table level instead of tilting and skewing with the game camera's pitch (the usual fix players report)."
        ),
        new("VR_DecoupledPitchUIAdjust", "false", "Keeps menus straight ahead, not tilted down with a table's camera."),
        new(
            "VR_EnableGUI",
            "true",
            "Makes sure the game's menus and score display are drawn in the headset."
        ),
        new(
            "UI_FollowView",
            "false",
            "Menus stay put in the room instead of pinned to your head, so you can look at them and read them. Recenter your view to bring them back in front of you."
        ),
        new("UI_Distance", "3.500000", "Menus 3.5 m away, so they aren't in your face."),
        new("UI_Size", "3.500000", "Menus sized up to stay readable at that distance."),
        new(
            ControllersKey,
            "false",
            "Quest controllers don't send input to the game. Players report they confuse it and can crash it; use a gamepad."
        ),
        new(
            "UI_Framework_MouseEmulation",
            "false",
            "Quest controllers don't act as a mouse pointer on UEVR's menu."
        ),
        new(
            "FrameworkConfig_L3R3LongPress",
            "true",
            "UEVR's own menu needs a long press of both thumbsticks, so it doesn't pop up mid-game."
        ),
        new(
            "FrameworkConfig_MenuOpen",
            "false",
            "UEVR's menu starts closed instead of covering the view."
        ),
        new(
            "FrameworkConfig_RememberMenuState",
            "true",
            "UEVR only uses the setting above when it is told to remember the menu's state."
        ),
    ];

    /// <summary>
    /// The settings for a launch. With <paramref name="questControllers"/>, UEVR passes the VR
    /// controllers to the game as a gamepad.
    /// </summary>
    public static IReadOnlyList<UevrSetting> SettingsFor(bool questControllers) =>
        !questControllers
            ? Settings
            :
            [
                .. Settings.Where(s => s.Key != ControllersKey),
                new(
                    ControllersKey,
                    "true",
                    "Quest controllers play the game as a gamepad. Players report crashes with them; untick the option if you get any."
                ),
                new(
                    "VR_DPadShifting",
                    "false",
                    "A thumb resting on the right controller doesn't turn the nudging stick into a D-pad."
                ),
            ];

    public static string ConfigPath(ZenGame g) =>
        Path.Combine(PfxSetup.ProfileDirFor(g), "config.txt");

    public static string BackupPath(ZenGame g) =>
        Path.Combine(PfxSetup.ProfileDirFor(g), "config.vrtm-original.txt");

    /// <summary>Writes the pinball settings into the game's UEVR profile (creating it if UEVR hasn't yet).</summary>
    public static UevrApplyResult Apply(ZenGame g, bool questControllers = false) =>
        ApplyTo(ConfigPath(g), BackupPath(g), questControllers);

    public static UevrApplyResult ApplyTo(
        string configPath,
        string backupPath,
        bool questControllers = false
    )
    {
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        var backedUp = false;
        if (File.Exists(configPath) && !File.Exists(backupPath))
        {
            File.Copy(configPath, backupPath);
            backedUp = true;
        }

        var lines = File.Exists(configPath) ? File.ReadAllLines(configPath).ToList() : [];
        var changed = new List<string>();
        foreach (var s in SettingsFor(questControllers))
        {
            var i = lines.FindIndex(l =>
                KeyOf(l).Equals(s.Key, StringComparison.OrdinalIgnoreCase)
            );
            var line = $"{s.Key}={s.Value}";
            if (i < 0)
            {
                lines.Add(line);
                changed.Add(s.Key);
            }
            else if (!ValueOf(lines[i]).Equals(s.Value, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = line;
                changed.Add(s.Key);
            }
        }
        // UEVR keeps the file sorted by key; do the same so diffs stay readable.
        lines = lines.Where(l => l.Trim() != "").OrderBy(KeyOf, StringComparer.Ordinal).ToList();
        File.WriteAllLines(configPath, lines);
        return new UevrApplyResult(backedUp, changed);
    }

    public static bool HasBackup(ZenGame g) => File.Exists(BackupPath(g));

    /// <summary>Puts back the profile as it was before the app first changed it.</summary>
    public static bool RestoreOriginal(ZenGame g)
    {
        if (!File.Exists(BackupPath(g)))
        {
            return false;
        }

        File.Copy(BackupPath(g), ConfigPath(g), overwrite: true);
        return true;
    }

    /// <summary>"OpenXR" / "OpenVR" from the last time UEVR's injector ran, or null if unknown.</summary>
    public static string? LastRuntime(ZenGame g) => RuntimeFrom(ConfigPath(g));

    public static string? RuntimeFrom(string configPath)
    {
        if (!File.Exists(configPath))
        {
            return null;
        }

        var line = File.ReadLines(configPath)
            .FirstOrDefault(l => KeyOf(l) == "Frontend_RequestedRuntime");
        var v = line == null ? "" : ValueOf(line).ToLowerInvariant();
        return v.Contains("openxr") ? "OpenXR"
            : v.Contains("openvr") ? "OpenVR"
            : null;
    }

    /// <summary>True when every pinball setting is currently in the profile.</summary>
    public static bool IsApplied(ZenGame g, bool questControllers = false)
    {
        var path = ConfigPath(g);
        if (!File.Exists(path))
        {
            return false;
        }

        var kv = File.ReadAllLines(path)
            .Where(l => l.Contains('='))
            .GroupBy(KeyOf)
            .ToDictionary(x => x.Key, x => ValueOf(x.Last()));
        return SettingsFor(questControllers)
            .All(s =>
                kv.TryGetValue(s.Key, out var v)
                && v.Equals(s.Value, StringComparison.OrdinalIgnoreCase)
            );
    }

    /// <summary>
    /// Makes UEVR inject with the given runtime ("OpenXR" or "OpenVR") without its window being used.
    /// The injector decides from two radio buttons it saves in its own user.config, and writes the
    /// result into the game's config.txt at injection, so both are set here. Returns false when the
    /// injector hasn't run on this PC yet (no user.config to edit), so its window must be used once.
    /// </summary>
    public static bool SetRuntime(ZenGame g, string runtime)
    {
        if (runtime is not ("OpenXR" or "OpenVR"))
        {
            return false;
        }

        SetConfigRuntime(ConfigPath(g), runtime);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var root = Path.Combine(local, "praydog");
        var done = false;
        if (Directory.Exists(root))
        {
            foreach (
                var f in Directory.EnumerateFiles(root, "user.config", SearchOption.AllDirectories)
            )
            {
                if (f.Contains("UEVRInjector", StringComparison.OrdinalIgnoreCase))
                {
                    SetInjectorRuntime(f, runtime);
                    done = true;
                }
            }
        }

        return done;
    }

    public static void SetConfigRuntime(string configPath, string runtime)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        var lines = File.Exists(configPath) ? File.ReadAllLines(configPath).ToList() : [];
        var line =
            "Frontend_RequestedRuntime="
            + (runtime == "OpenXR" ? "openxr_loader.dll" : "openvr_api.dll");
        var i = lines.FindIndex(l => KeyOf(l) == "Frontend_RequestedRuntime");
        if (i < 0)
        {
            lines.Add(line);
        }
        else
        {
            lines[i] = line;
        }

        lines = lines.Where(l => l.Trim() != "").OrderBy(KeyOf, StringComparer.Ordinal).ToList();
        File.WriteAllLines(configPath, lines);
    }

    /// <summary>Sets the injector's saved OpenXR/OpenVR radio buttons in its user.config.</summary>
    public static void SetInjectorRuntime(string userConfigPath, string runtime)
    {
        var doc = System.Xml.Linq.XDocument.Load(userConfigPath);
        var settings = doc.Descendants("setting").ToList();
        void Set(string name, bool on)
        {
            var el = settings.FirstOrDefault(e => (string?)e.Attribute("name") == name);
            if (el == null)
            {
                return;
            }

            var value = el.Element("value");
            if (value == null)
            {
                el.Add(new System.Xml.Linq.XElement("value", on ? "True" : "False"));
            }
            else
            {
                value.Value = on ? "True" : "False";
            }
        }

        Set("OpenXRRadio", runtime == "OpenXR");
        Set("OpenVRRadio", runtime == "OpenVR");
        doc.Save(userConfigPath);
    }

    static string KeyOf(string line) =>
        line.IndexOf('=') is var i and > 0 ? line[..i].Trim() : line.Trim();

    static string ValueOf(string line) =>
        line.IndexOf('=') is var i and > 0 ? line[(i + 1)..].Trim() : "";
}

/// <summary>Is an Xbox-style (XInput) gamepad plugged in? Windows only; null when it can't tell.</summary>
public static partial class Gamepad
{
    public static bool? IsConnected()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            for (uint i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out _) == 0)
                {
                    return true; // ERROR_SUCCESS
                }
            }

            return false;
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct XInputState
    {
        public uint PacketNumber;
        public ushort Buttons;
        public byte LeftTrigger,
            RightTrigger;
        public short ThumbLX,
            ThumbLY,
            ThumbRX,
            ThumbRY;
    }

    [DllImport("xinput1_4.dll")]
    static extern uint XInputGetState(uint userIndex, out XInputState state);
}
