using System.Globalization;
using System.Text.RegularExpressions;

namespace VrTableManager.Services;

/// <summary>
/// Tables made for VPX 10.8+ choose their VR room from a table option rather than a script variable
/// (<c>Table1.Option("VR Room", 0, 4, 1, 4, 0, Array("Off", "Minimal Room", …))</c> in Stranger Things), saved in
/// the table's own .ini under [TableOption]. At "Off" some draw no VR cabinet at all, so its backglass and DMD have
/// nothing to show on. For a VR launch, an option at Off is set to the table's own default room, or the first room
/// when its default is Off too. Such options only act in VR (the script reads them when VPX renders for a headset),
/// so the value is left in the .ini; picking Off again in VPX's menu is undone on the next VR launch.
/// </summary>
public static partial class VrRoomOption
{
    /// <summary>The option as the script declares it; <paramref name="Labels"/> are its Array names, if any.</summary>
    public sealed record Option(
        string Name,
        double Min,
        double Max,
        double Step,
        double Default,
        IReadOnlyList<string> Labels
    )
    {
        /// <summary>The name shown for a value (its Array label), or the number.</summary>
        public string Label(double value)
        {
            var i = (int)Math.Round((value - Min) / (Step > 0 ? Step : 1));
            return i >= 0 && i < Labels.Count
                ? Labels[i]
                : value.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// The script's VR room option ("VR Room", "VRRoom" or "VR_Room") whose lowest value is Off: labelled Off, None
    /// or Disabled, or with no labels at 0. Null when there's none, or several.
    /// </summary>
    public static Option? Find(string script)
    {
        var found = new List<Option>();
        // Options in comments don't count.
        foreach (Match m in OptionRegex().Matches(ScriptText.WithoutComments(script)))
        {
            if (
                !TryNumber(m.Groups["min"].Value, out var min)
                || !TryNumber(m.Groups["max"].Value, out var max)
                || !TryNumber(m.Groups["step"].Value, out var step)
                || !TryNumber(m.Groups["def"].Value, out var def)
                || max <= min
            )
            {
                continue;
            }

            var labels = LabelRegex()
                .Matches(m.Groups["labels"].Value)
                .Select(l => l.Groups[1].Value)
                .ToList();
            var off = labels.Count > 0 ? OffLabelRegex().IsMatch(labels[0]) : min == 0;
            if (
                off
                && found.All(f =>
                    !f.Name.Equals(m.Groups["name"].Value, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                found.Add(new(m.Groups["name"].Value, min, max, step, def, labels));
            }
        }
        return found.Count == 1 ? found[0] : null;
    }

    /// <summary>
    /// For a VR launch: the table's VR room option moved off Off in its .ini, when it's there (or unset with Off as
    /// its default). Returns what changed, for the log, or null. Never throws.
    /// </summary>
    public static string? ForVr(string vpx, string script)
    {
        try
        {
            if (Find(script) is not { } option)
            {
                return null;
            }

            var ini = Path.ChangeExtension(vpx, ".ini");
            var values = IniFile.Read(ini);
            // The key as the .ini has it already: the option's name, or with underscores for its spaces.
            var key =
                new[] { option.Name, option.Name.Replace(' ', '_') }.FirstOrDefault(k =>
                    values.ContainsKey(("TableOption", k))
                )
                ?? option.Name;
            var saved =
                values.TryGetValue(("TableOption", key), out var text) && TryNumber(text, out var v)
                    ? v
                    : (double?)null;
            var current = saved ?? option.Default;
            if (current > option.Min)
            {
                return null;
            }

            var room =
                option.Default > option.Min
                    ? option.Default
                    : option.Min + Math.Max(option.Step, 1);
            room = Math.Min(room, option.Max);
            // As VPX writes them: "4.000000".
            IniFile.Set(
                ini,
                "TableOption",
                key,
                room.ToString("0.000000", CultureInfo.InvariantCulture)
            );
            return $"table option \"{option.Name}\" was {option.Label(current)} (no VR cabinet), set to {option.Label(room)} for VR";
        }
        catch (Exception)
        {
            return null; // the launch goes ahead with the option as it is
        }
    }

    static bool TryNumber(string s, out double v) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    /// <summary><c>X.Option("VR Room", min, max, step, default, unit[, Array("Off", …)])</c>.</summary>
    [GeneratedRegex(
        @"\.Option\(\s*""(?<name>VR[ _]?Room)""\s*,\s*(?<min>[-+.\d]+)\s*,\s*(?<max>[-+.\d]+)\s*,\s*(?<step>[-+.\d]+)\s*,\s*(?<def>[-+.\d]+)\s*,\s*[-+.\d]+\s*(?:,\s*Array\((?<labels>(?:""[^""]*""|[^)""])*)\))?",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex OptionRegex();

    [GeneratedRegex(@"""([^""]*)""")]
    private static partial Regex LabelRegex();

    [GeneratedRegex(@"^\s*(?:Off|None|Disabled|No)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OffLabelRegex();
}
