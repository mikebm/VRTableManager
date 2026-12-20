using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

public sealed class TableVersionItem
{
    public TableVersionItem(VpsGame game, VpsTableFile file, IAsyncRelayCommand install)
    {
        Game = game;
        File = file;
        Install = install;
    }

    public VpsGame Game { get; }
    public VpsTableFile File { get; }
    public IAsyncRelayCommand Install { get; }

    public string Url => File.Urls?.FirstOrDefault(u => !u.Broken)?.Url ?? "";
    public bool HasUrl => Url != "";
    public string Engine => GameItem.IsFp(File) ? "Future Pinball" : "VPX";
    public bool IsVr =>
        VpsCatalog.IsVpx(File) ? VpsCatalog.IsVrReady(File) : VpsCatalog.HasFeature(File, "VR");

    public string Heading
    {
        get
        {
            var authors = File.Authors is { Count: > 0 } a
                ? string.Join(", ", a)
                : "Unknown author";
            var edition = string.IsNullOrWhiteSpace(File.Edition) ? "" : $" — {File.Edition}";
            return $"{authors}{edition}";
        }
    }

    public string Details
    {
        get
        {
            var host = Uri.TryCreate(Url, UriKind.Absolute, out var u)
                ? u.Host.Replace("www.", "")
                : "no link";
            var updated = File.ReleasedAt is > 0
                ? DateTimeOffset
                    .FromUnixTimeMilliseconds(File.ReleasedAt.Value)
                    .ToString("yyyy-MM-dd")
                : "";
            return $"{Engine} · v{File.Version ?? "?"} · {host}{(updated == "" ? "" : " · " + updated)}";
        }
    }

    public string Features => File.Features is { Count: > 0 } f ? string.Join("  ·  ", f) : "";
    public IReadOnlyList<string> FeatureList => File.Features ?? [];
    public string? Comment => File.Comment;

    /// <summary>A VPU Remix: a .dif patch made from another table, not a table on its own.</summary>
    public bool IsRemix { get; init; }

    /// <summary>The first remix in the list: the "VPU REMIXES" heading goes above it.</summary>
    public bool StartsRemixes { get; init; }

    /// <summary>"Patches JPSalas's table v1.2 — you have it" (remixes only; empty otherwise).</summary>
    public string RemixBase { get; init; } = "";

    /// <summary>
    /// What a remix is made from and whether you have it, for the catalog. <paramref name="baseFile"/> is its VPS
    /// parent (null when VPS doesn't say); <paramref name="installedBase"/> the installed table its patch is tried
    /// on first, if any.
    /// </summary>
    public static string DescribeRemixBase(
        VpsGame? baseGame,
        VpsTableFile? baseFile,
        VpuRemix.BaseCandidate? installedBase,
        VpsGame game,
        VpsTableFile? remix = null
    )
    {
        // The catalog's version of the base is newer than the remix: the patch can't fit it. Unless the base you
        // have is an older version from that entry, which may well be the one.
        var olderYours =
            installedBase is { Exact: true }
            && !TableUpdates.SameVersion(
                CatalogViewModel.BaseManifest(installedBase.Table).Version,
                baseFile?.Version
            );
        if (remix != null && baseFile != null && !olderYours && VpuRemix.Predates(remix, baseFile))
        {
            return $"Made from an older version than the catalog's {VpuRemix.Describe(baseFile)} (it came out "
                + $"{VpuRemix.ReleaseDate(remix)}, before that version) — its page names the one it needs";
        }

        var what =
            baseFile == null
                ? "Patches a table the catalog doesn't name (see its page)"
                : "Patches "
                    + (baseGame != null && baseGame.Id != game.Id ? baseGame.Name + " " : "")
                    + VpuRemix.Describe(baseFile);
        var have =
            installedBase == null ? "not installed: INSTALL gets it first"
            : installedBase.Exact ? "you have it"
            : $"you don't have it (your {installedBase.Table.Manifest.GameName} is another table, so the patch "
                + "almost certainly won't fit it): INSTALL offers it first";
        if (baseFile == null)
        {
            have =
                installedBase == null
                    ? "install that table first"
                    : $"your {installedBase.Table.Manifest.GameName} is tried";
        }

        return $"{what} — {have}";
    }
}
