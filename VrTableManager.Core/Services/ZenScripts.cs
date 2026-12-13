using System.Globalization;
using System.Text.RegularExpressions;

namespace VrTableManager.Services;

/// <summary>
/// The app's own UEVR Lua script for Zen's games. It manages that one file in the game's UEVR
/// scripts folder and leaves any other script alone.
/// </summary>
public static class ZenScripts
{
    public const string CameraScript = "vrtm_camera.lua";

    static readonly Regex StartLine = new(@"^local START_MODE, [^\r\n]*", RegexOptions.Multiline);
    static readonly Regex KeyboardLine = new(@"^local KEYBOARD = [^\r\n]*", RegexOptions.Multiline);

    public static string CameraScriptText()
    {
        using var stream =
            typeof(ZenScripts).Assembly.GetManifestResourceStream(CameraScript)
            ?? throw new InvalidOperationException($"{CameraScript} isn't built into the app.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The script with the player's placement, and the keyboard on or off, written into it.</summary>
    public static string CameraScriptText(ZenCamera camera, bool keyboard) =>
        Fill(CameraScriptText(), camera.Normalized(), keyboard);

    static string Fill(string script, ZenCamera camera, bool keyboard) =>
        KeyboardLine.Replace(
            StartLine.Replace(
                script,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"local START_MODE, START_HEIGHT, START_TURN, START_FORWARD = \"{camera.Mode}\", {camera.Height}, {camera.Turn}, {camera.Forward}"
                )
            ),
            "local KEYBOARD = " + (keyboard ? "true" : "false")
        );

    /// <summary>
    /// Puts the camera script into <paramref name="profileDir"/>'s scripts folder, or takes it out
    /// when <paramref name="wanted"/> is false. A copy that was edited, or is from another version of
    /// the app, is kept as .bak; one that only holds another placement is not.
    /// </summary>
    public static void Apply(
        string profileDir,
        bool wanted,
        ZenCamera? camera = null,
        bool keyboard = false
    )
    {
        var path = Path.Combine(profileDir, "scripts", CameraScript);
        var text = wanted ? CameraScriptText(camera ?? new ZenCamera(), keyboard) : null;
        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path);
            if (existing == text)
            {
                return;
            }

            if (Fill(existing, new ZenCamera(), false) != CameraScriptText())
            {
                File.Copy(path, path + ".bak", overwrite: true);
            }

            File.Delete(path);
        }

        if (text != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
    }
}
