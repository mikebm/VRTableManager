namespace VrTableManager.Services;

/// <summary>
/// Picture settings for Pinball FX / M in the headset: UEVR's render resolution (config.txt), and
/// engine commands UEVR runs from user_script.txt once it has injected. Nothing is changed while a
/// setting is left as the game or UEVR has it.
/// </summary>
public static class ZenGraphics
{
    const string Header = "# Written by VR Table Manager before each VR launch (Setup, Pinball FX & M).";
    const string ResolutionKey = "OpenXR_ResolutionScale";

    public static void Apply(ZenGame g, AppSettings s) =>
        ApplyTo(PfxSetup.ProfileDirFor(g), s.ZenVrResolution, s.ZenAntiAliasing, s.ZenSharpening);

    /// <param name="resolution">Percent of the headset's render size; 0 leaves it as it is in the profile now.</param>
    public static void ApplyTo(string profileDir, int resolution, string antiAliasing, string sharpening)
    {
        Directory.CreateDirectory(profileDir);
        if (resolution > 0)
        {
            var config = Path.Combine(profileDir, "config.txt");
            var lines = File.Exists(config) ? File.ReadAllLines(config).ToList() : [];
            lines.RemoveAll(l => l.StartsWith(ResolutionKey + "=", StringComparison.OrdinalIgnoreCase));
            var scale = (resolution / 100.0).ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture);
            lines.Add($"{ResolutionKey}={scale}");
            File.WriteAllLines(config, lines.Order(StringComparer.Ordinal));
        }

        var script = Path.Combine(profileDir, "user_script.txt");
        // A script someone wrote by hand stays as it is.
        if (File.Exists(script) && File.ReadLines(script).FirstOrDefault() != Header)
        {
            return;
        }

        var commands = Commands(antiAliasing, sharpening);
        if (commands.Count == 0)
        {
            File.Delete(script);
            return;
        }

        File.WriteAllLines(script, [Header, .. commands]);
    }

    static List<string> Commands(string antiAliasing, string sharpening)
    {
        List<string> commands = antiAliasing switch
        {
            "off" => ["r.NGX.DLSS.Enable 0", "r.DefaultFeature.AntiAliasing 0"],
            "fxaa" => ["r.NGX.DLSS.Enable 0", "r.DefaultFeature.AntiAliasing 1"],
            "taa" => ["r.NGX.DLSS.Enable 0", "r.DefaultFeature.AntiAliasing 2"],
            "dlaa" => Dlss(1, "100"),
            "dlss-quality" => Dlss(1, "66.7"),
            "dlss-balanced" => Dlss(0, "58"),
            "dlss-performance" => Dlss(-1, "50"),
            _ => [],
        };
        if (antiAliasing == "dlaa")
        {
            commands.Add("r.NGX.DLAA.Enable 1");
        }

        if (sharpening is "0" or "0.5" or "1" or "1.5")
        {
            commands.Add($"r.Tonemapper.Sharpen {sharpening}");
        }

        return commands;
    }

    // DLSS takes the place of TAA's upscaling, so TAA has to be on.
    static List<string> Dlss(int quality, string screenPercentage) =>
    [
        "r.DefaultFeature.AntiAliasing 2",
        "r.TemporalAA.Upsampling 1",
        "r.NGX.DLSS.Enable 1",
        $"r.NGX.DLSS.Quality {quality}",
        $"r.ScreenPercentage {screenPercentage}",
    ];
}
