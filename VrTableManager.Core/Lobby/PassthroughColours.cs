using System.Globalization;

namespace VrTableManager.Lobby;

/// <summary>The background colours offered for the VR lobby's passthrough.</summary>
public static class PassthroughColours
{
    public const string Default = "#FF00FF";

    public static readonly IReadOnlyList<(string Name, string Hex)> All =
    [
        ("Magenta", Default),
        ("Green", "#00FF00"),
        ("Blue", "#0000FF"),
        ("Dark blue", "#000050"), // a dim rim where edges mix with it
    ];

    /// <summary>Where <paramref name="hex"/> is in <see cref="All"/>, or -1.</summary>
    public static int IndexOf(string? hex)
    {
        for (var i = 0; i < All.Count; i++)
        {
            if (string.Equals(All[i].Hex, hex, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>The parts of "#RRGGBB"; the default colour's when <paramref name="hex"/> isn't one.</summary>
    public static (int Red, int Green, int Blue) Rgb(string? hex)
    {
        if (
            hex is not ['#', _, _, _, _, _, _]
            || !int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, null, out var value)
        )
        {
            return Rgb(Default);
        }
        return (value >> 16, (value >> 8) & 0xFF, value & 0xFF);
    }

    /// <summary>"#RRGGBB" from parts of 0 to 255.</summary>
    public static string Hex(int red, int green, int blue) =>
        $"#{Math.Clamp(red, 0, 255):X2}{Math.Clamp(green, 0, 255):X2}{Math.Clamp(blue, 0, 255):X2}";
}
