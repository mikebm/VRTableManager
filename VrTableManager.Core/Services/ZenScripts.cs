namespace VrTableManager.Services;

/// <summary>
/// The app's own UEVR Lua script for Zen's games. It manages that one file in the game's UEVR
/// scripts folder and leaves any other script alone.
/// </summary>
public static class ZenScripts
{
    public const string CameraScript = "vrtm_camera.lua";

    public static string CameraScriptText()
    {
        using var stream =
            typeof(ZenScripts).Assembly.GetManifestResourceStream(CameraScript)
            ?? throw new InvalidOperationException($"{CameraScript} isn't built into the app.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Puts the camera script into <paramref name="profileDir"/>'s scripts folder, or takes it out
    /// when <paramref name="wanted"/> is false. A copy that differs from this version is kept as .bak.
    /// </summary>
    public static void Apply(string profileDir, bool wanted)
    {
        var path = Path.Combine(profileDir, "scripts", CameraScript);
        var text = wanted ? CameraScriptText() : null;
        if (File.Exists(path))
        {
            if (File.ReadAllText(path) == text)
            {
                return;
            }

            File.Copy(path, path + ".bak", overwrite: true);
            File.Delete(path);
        }

        if (text != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
    }
}
