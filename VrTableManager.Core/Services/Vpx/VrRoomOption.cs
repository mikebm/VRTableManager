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

        /// <summary>
        /// The script's value that VPX saves as 1 when the Array is an on/off pair ("Off"/"On", "On"/"Off",
        /// "Hide"/"Show", "False"/"True"): it saves those as 1 or 0, not as the value. Null for other options.
        /// </summary>
        double? OnValue =>
            Labels.Count != 2
                ? null
                : (Labels[0].Trim().ToLowerInvariant(), Labels[1].Trim().ToLowerInvariant()) switch
                {
                    ("off", "on") or ("hide", "show") or ("false", "true") => Max,
                    ("on", "off") or ("show", "hide") or ("true", "false") => Min,
                    _ => null,
                };

        /// <summary>The script's value for one saved in the .ini.</summary>
        internal double FromSaved(double saved) =>
            OnValue is not { } on ? saved
            : saved != 0 ? on
            : Min + Max - on;

        /// <summary>The value as VPX saves it.</summary>
        internal double ToSaved(double value) =>
            OnValue is not { } on ? value
            : value == on ? 1
            : 0;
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
            // VPX's key, else the name itself, as older builds saved it.
            var id = Key(option.Name);
            var key = values.ContainsKey(("TableOption", id)) ? id : option.Name;
            double? saved = null;
            var readable = false;
            if (values.TryGetValue(("TableOption", key), out var text))
            {
                saved = Read(option, text, out var whole);
                readable = whole && key == id;
            }
            var current = saved ?? option.Default;
            if (current > option.Min)
            {
                // Saved in a way VPX doesn't read: written again as it does.
                if (saved != null && !readable)
                {
                    Save(ini, option, current);
                }
                return null;
            }

            var room =
                option.Default > option.Min
                    ? option.Default
                    : option.Min + Math.Max(option.Step, 1);
            room = Math.Min(room, option.Max);
            Save(ini, option, room);
            return $"table option \"{option.Name}\" was {option.Label(current)} (no VR cabinet), set to {option.Label(room)} for VR";
        }
        catch (Exception)
        {
            return null; // the launch goes ahead with the option as it is
        }
    }

    /// <summary>
    /// For a VR launch of a table with a PuP pack: its VR PuP option turned on in the table's .ini ("VR PUP
    /// Backglass" with "Pup Off" and "Pup On" in Teenage Mutant Ninja Turtles, off by default), or the pack never
    /// shows. Only when the .ini has no value for it: a choice made in VPX's menu stays. Returns what changed, for
    /// the log, or null. Never throws.
    /// </summary>
    public static string? PupOnForVr(string vpx, string script)
    {
        try
        {
            string? done = null;
            var ini = Path.ChangeExtension(vpx, ".ini");
            var values = IniFile.Read(ini);
            foreach (Match m in PupOptionRegex().Matches(ScriptText.WithoutComments(script)))
            {
                var name = m.Groups["name"].Value;
                var labels = LabelRegex()
                    .Matches(m.Groups["labels"].Value)
                    .Select(l => l.Groups[1].Value)
                    .ToList();
                var on = labels.FindIndex(l => OnWordRegex().IsMatch(l));
                if (
                    !name.Contains("VR", StringComparison.OrdinalIgnoreCase)
                    || on < 0
                    || !labels.Any(l => OffWordRegex().IsMatch(l))
                    || !TryNumber(m.Groups["min"].Value, out var min)
                    || !TryNumber(m.Groups["step"].Value, out var step)
                    || !TryNumber(m.Groups["max"].Value, out var max)
                    || !TryNumber(m.Groups["def"].Value, out var def)
                )
                {
                    continue;
                }

                var option = new Option(name, min, max, step, def, labels);
                var want = min + on * (step > 0 ? step : 1);
                if (values.TryGetValue(("TableOption", Key(name)), out var text))
                {
                    // A whole number is what VPX reads. "2.000000", as this app wrote it, is written again.
                    if (Read(option, text, out var whole) is { } chosen && !whole)
                    {
                        Save(ini, option, chosen);
                        values = IniFile.Read(ini);
                        done = $"table option \"{name}\" saved again as {option.Label(chosen)}, so VPX reads it";
                    }
                    continue;
                }
                // A value saved under the name, as older builds did, is a choice too, unless it's already on.
                var named = values.TryGetValue(("TableOption", name), out var old);
                if (named ? Read(option, old!, out _) != want : def == want)
                {
                    continue;
                }

                Save(ini, option, want);
                values = IniFile.Read(ini);
                done = $"table option \"{name}\" set to {labels[on]} for the PuP pack";
            }

            return done;
        }
        catch (Exception)
        {
            return null; // the launch goes ahead with the option as it is
        }
    }

    /// <summary>VPX's .ini key for an option: its name with "_" for all but letters and digits.</summary>
    static string Key(string name) => NotAlphanumeric().Replace(name.Trim(), "_");

    /// <summary>
    /// The script's value for the text in the .ini, or null. <paramref name="whole"/>: it's a whole number, the
    /// only kind VPX reads for a choice. A decimal one ("2.000000") holds the script's value.
    /// </summary>
    static double? Read(Option option, string text, out bool whole)
    {
        whole = int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n);
        return whole ? option.FromSaved(n)
            : TryNumber(text, out var v) ? v
            : null;
    }

    /// <summary>Under VPX's key, as VPX reads it: "4", not "4.000000".</summary>
    static void Save(string ini, Option option, double value) =>
        IniFile.Set(
            ini,
            "TableOption",
            Key(option.Name),
            option.ToSaved(value).ToString(CultureInfo.InvariantCulture)
        );

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NotAlphanumeric();

    static bool TryNumber(string s, out double v) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    /// <summary><c>X.Option("VR Room", min, max, step, default, unit[, Array("Off", …)])</c>.</summary>
    [GeneratedRegex(
        @"\.Option\(\s*""(?<name>VR[ _]?Room)""\s*,\s*(?<min>[-+.\d]+)\s*,\s*(?<max>[-+.\d]+)\s*,\s*(?<step>[-+.\d]+)\s*,\s*(?<def>[-+.\d]+)\s*,\s*[-+.\d]+\s*(?:,\s*Array\((?<labels>(?:""[^""]*""|[^)""])*)\))?",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex OptionRegex();

    [GeneratedRegex(
        @"\.Option\(\s*""(?<name>[^""\r\n]*PUP[^""\r\n]*)""\s*,\s*(?<min>[-+.\d]+)\s*,\s*(?<max>[-+.\d]+)\s*,\s*(?<step>[-+.\d]+)\s*,\s*(?<def>[-+.\d]+)\s*,\s*[-+.\d]+\s*,\s*Array\((?<labels>(?:""[^""]*""|[^)""])*)\)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex PupOptionRegex();

    [GeneratedRegex(@"\bOn\b", RegexOptions.IgnoreCase)]
    private static partial Regex OnWordRegex();

    [GeneratedRegex(@"\bOff\b", RegexOptions.IgnoreCase)]
    private static partial Regex OffWordRegex();

    [GeneratedRegex(@"""([^""]*)""")]
    private static partial Regex LabelRegex();

    [GeneratedRegex(@"^\s*(?:Off|None|Disabled|No)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OffLabelRegex();
}
