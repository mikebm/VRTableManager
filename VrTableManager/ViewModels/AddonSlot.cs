using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

/// <summary>One kind of add-on on a table card (PuP pack, DMD colours or AltSound): what the catalog has, what's installed, updates.</summary>
public sealed partial class AddonSlot : ObservableObject
{
    public AddonSlot(InstalledItem item, AddonKind kind)
    {
        Item = item;
        Kind = kind;
    }

    public InstalledItem Item { get; }
    public AddonKind Kind { get; }

    /// <summary>This menu also offers the PuP display fix and its undo (<see cref="VrDmdFix"/>).</summary>
    public bool ShowsDisplayFix => Kind is AddonKind.Pup or AddonKind.Backglass;

    public string Name =>
        Kind switch
        {
            AddonKind.Pup => "PuP pack",
            AddonKind.AltColor => "DMD colours",
            AddonKind.Backglass => "Backglass",
            _ => "AltSound",
        };
    public string ButtonText =>
        Kind switch
        {
            AddonKind.Pup => "PUP ▾",
            AddonKind.AltColor => "COLOUR DMD ▾",
            AddonKind.Backglass => "BACKGLASS ▾",
            _ => "ALTSOUND ▾",
        };
    public string Tip =>
        Kind switch
        {
            AddonKind.Pup =>
                "PinUP Player pack: videos for the cabinet's backglass and DMD, from the catalog",
            AddonKind.AltColor =>
                "Colour for the DMD (Serum or Pin2DMD colorization), from the catalog",
            AddonKind.Backglass =>
                "The table's .directb2s backglass, from the catalog or a file you have; put beside the table and named like it",
            _ => "Replacement sounds and music for the ROM (AltSound / G-Sound), from the catalog",
        };

    /// <summary>The catalog's files of this kind for the table (set by the view model); empty when it has none.</summary>
    [
        ObservableProperty,
        NotifyPropertyChangedFor(nameof(HasChoices), nameof(ShowButton), nameof(MenuHeader))
    ]
    public partial IReadOnlyList<AddonChoice> Choices { get; set; } = [];

    /// <summary>What's installed (set by the view model).</summary>
    [
        ObservableProperty,
        NotifyPropertyChangedFor(
            nameof(IsInstalled),
            nameof(ShowButton),
            nameof(MenuHeader),
            nameof(FileMenuHeader),
            nameof(Status)
        )
    ]
    public partial AddonState State { get; set; } = AddonState.None;

    /// <summary>A newer catalog version of the installed one.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUpdate), nameof(Status))]
    public partial AddonUpdate? Update { get; set; }

    /// <summary>
    /// A pack you already have can be added from its archive or folder (a table in its own folder; colours and
    /// sounds only for a table that runs a ROM).
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowButton))]
    public partial bool CanAddFile { get; set; }

    /// <summary>The table script uses this kind of add-on (its PuP pack), so the menu shows even with nothing in the catalog.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowButton))]
    public partial bool ScriptWantsIt { get; set; }

    public bool HasChoices => Choices.Count > 0;
    public bool IsInstalled => State.IsInstalled;
    public bool HasUpdate => Update != null;
    public bool ShowButton => HasChoices || IsInstalled || (CanAddFile && ScriptWantsIt);
    public string FileMenuHeader =>
        IsInstalled
            ? $"Replace with a {Name} you already have…"
            : $"Add a {Name} you already have…";
    public string MenuHeader =>
        IsInstalled ? $"Replace {Name}"
        : Choices.Count == 1 ? $"Get {Name}"
        : $"Get {Name} ({Choices.Count} in the catalog)";

    /// <summary>"DMD colours v2.0 installed (Serum)" / "AltSound: new version v1.0 → v1.1" / "" (none).</summary>
    public string Status =>
        Update is { } u ? $"{Name}: new version {u.Label}"
        : State.Tracked is { } t
            ? $"{Name}{(t.Version is { } v ? " v" + v.Trim().TrimStart('v', 'V') : "")} installed"
                + (t.MediaOnly ? " (media only)" : "")
                + Format(t.Location)
        : State.IsInstalled ? $"{Name} installed ({string.Join(", ", State.Folders)})"
        : "";

    static string Format(string? location) =>
        location switch
        {
            AltPacks.SerumFolder => " (Serum)",
            AltPacks.VniFolder => " (Pin2DMD)",
            _ => "",
        };
}
