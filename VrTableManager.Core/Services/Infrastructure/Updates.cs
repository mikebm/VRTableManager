using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using VrTableManager.Models;

namespace VrTableManager.Services;

/// <summary>An installed table whose VPS entry now lists a newer version.</summary>
public sealed record TableUpdate(InstalledTable Table, VpsGame Game, VpsTableFile File)
{
    public string Label =>
        $"v{TableUpdates.InstalledVersion(Table, File) ?? "?"} → v{File.Version ?? "?"}";
}

/// <summary>A downloadable release of a tool (UEVR etc.) on GitHub.</summary>
public sealed record ToolRelease(string Tag, string Url, long Size);

public static class TableUpdates
{
    /// <summary>
    /// Compares each installed table with the VPS entry it was installed from (same table file id).
    /// VPS edits an entry in place when an author releases a new version, so a different version
    /// string means there's an update. Metadata-only edits (new artwork, links) change UpdatedAt
    /// but not the version, so UpdatedAt is only used when neither side has a version.
    /// </summary>
    public static List<TableUpdate> Find(
        IEnumerable<InstalledTable> installed,
        IReadOnlyList<VpsGame> games
    )
    {
        var byId = games.ToDictionary(g => g.Id);
        var result = new List<TableUpdate>();
        foreach (var t in installed)
        {
            var m = t.Manifest;
            if (
                !m.TrackUpdates
                || m.GameId == ""
                || m.TableFileId == ""
                || !byId.TryGetValue(m.GameId, out var game)
            )
            {
                continue;
            }

            var tf = game.TableFiles?.FirstOrDefault(f => f.Id == m.TableFileId);
            if (tf == null)
            {
                continue;
            }

            var newer = !string.IsNullOrWhiteSpace(tf.Version)
                ? !SameVersion(tf.Version, InstalledVersion(t, tf))
                : string.IsNullOrWhiteSpace(m.Version)
                    && tf.UpdatedAt > (m.SourceUpdatedAt ?? long.MaxValue);
            if (newer && tf.Urls?.Any(u => !u.Broken) == true)
            {
                result.Add(new TableUpdate(t, game, tf));
            }
        }
        return result;
    }

    /// <summary>
    /// The version of the table you have: the one saved in vrtm.json, or the one in the table's file name when
    /// that's newer. The saved one is too old when the catalog was behind the download page at install, or when
    /// you replaced the file by hand. A file name version above the catalog's is ignored: it may be a VR room's.
    /// So is a remix's: its file is named after the patch, often with the version of the table it patches.
    /// </summary>
    public static string? InstalledVersion(InstalledTable t, VpsTableFile tf)
    {
        var saved = t.Manifest.Version;
        if (
            string.IsNullOrWhiteSpace(tf.Version)
            || SameVersion(tf.Version, saved)
            || VpuRemix.IsRemix(t.Manifest)
            || TableFileGuess.NameVersion(t.TablePath) is not { } named
        )
        {
            return saved;
        }

        if (TableFileGuess.EqualVersions(named, tf.Version))
        {
            return tf.Version;
        }

        return TableFileGuess.Older(saved, named) && TableFileGuess.Older(named, tf.Version)
            ? named
            : saved;
    }

    public static bool SameVersion(string? a, string? b) => Normalize(a) == Normalize(b);

    static string Normalize(string? v) =>
        (v ?? "").Trim().TrimStart('v', 'V').Trim().ToLowerInvariant();
}

/// <summary>Installs and updates UEVR from github.com/praydog/UEVR (stable releases).</summary>
public static class UevrSetup
{
    const string ReleasesApi = "https://api.github.com/repos/praydog/UEVR/releases?per_page=10";
    const string VersionFile = "vrtm-version.txt";

    public static string DefaultDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "VPinball",
            "UEVR"
        );

    public static async Task<ToolRelease?> FindLatestAsync(CancellationToken ct) =>
        ParseLatest(await GitHubApi.GetStringAsync(ReleasesApi, ct));

    /// <summary>
    /// The newest stable release with a UEVR.zip, from GitHub's releases list (newest first); drafts and
    /// pre-releases are skipped.
    /// </summary>
    public static ToolRelease? ParseLatest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            if (rel.GetProperty("draft").GetBoolean() || rel.GetProperty("prerelease").GetBoolean())
            {
                continue;
            }

            foreach (var asset in rel.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() == "UEVR.zip")
                {
                    return new ToolRelease(
                        rel.GetProperty("tag_name").GetString()!,
                        asset.GetProperty("browser_download_url").GetString()!,
                        asset.GetProperty("size").GetInt64()
                    );
                }
            }
        }
        return null;
    }

    /// <summary>Version this app installed; "unknown" for a copy you installed yourself; null if not installed.</summary>
    public static string? InstalledVersion(AppSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.UevrDir) || !File.Exists(PfxSetup.InjectorPath(s)))
        {
            return null;
        }

        var f = Path.Combine(s.UevrDir, VersionFile);
        return File.Exists(f) ? File.ReadAllText(f).Trim() : "unknown";
    }

    /// <summary>
    /// Unpacks UEVR.zip over the UEVR folder. Game profiles live in %APPDATA%\UnrealVRMod,
    /// not here, so updating never touches the Pinball FX profile.
    /// </summary>
    public static async Task InstallAsync(
        AppSettings s,
        ToolRelease rel,
        IProgress<double>? progress,
        CancellationToken ct
    )
    {
        if (string.IsNullOrWhiteSpace(s.UevrDir))
        {
            s.UevrDir = DefaultDir;
        }

        if (Process.GetProcessesByName("UEVRInjector").Length > 0)
        {
            throw new InvalidOperationException("Close UEVRInjector first, then update.");
        }

        var tmp = Path.Combine(Path.GetTempPath(), $"UEVR-{rel.Tag}.zip");
        await Http.DownloadFileAsync(rel.Url, tmp, progress, ct);
        await Task.Run(() => TableInstaller.Extract(tmp, s.UevrDir), ct);
        await File.WriteAllTextAsync(Path.Combine(s.UevrDir, VersionFile), rel.Tag, ct);
        File.Delete(tmp);
    }
}

/// <summary>Installs Future Pinball with desktop BAM and adds BAM-OpenVR beside it.</summary>
public static class FuturePinballSetup
{
    public const string InstallerUrl = "https://www.ravarcade.pl/files/FP-BAM-setup.exe";
    public const string OpenVrUrl = "https://www.ravarcade.pl/files/BAM-OpenVR.zip";

    public static async Task InstallAsync(
        AppSettings s,
        IProgress<double>? progress,
        Action<string>? status,
        CancellationToken ct
    )
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Future Pinball is Windows-only.");
        }
        if (string.IsNullOrWhiteSpace(s.FpDir))
        {
            s.FpDir = FpSetup.DefaultDir;
        }

        var installerPath = Path.Combine(
            Path.GetTempPath(),
            $"FP-BAM-setup-{Guid.NewGuid():N}.exe"
        );
        try
        {
            status?.Invoke("Downloading the official Future Pinball + BAM installer…");
            await Http.DownloadFileAsync(InstallerUrl, installerPath, progress, ct);
            ct.ThrowIfCancellationRequested();

            status?.Invoke("Running the Future Pinball + BAM installer…");
            using (
                var installer =
                    Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true })
                    ?? throw new InvalidOperationException(
                        "The Future Pinball installer didn't start."
                    )
            )
            {
                await WaitForInstallerAsync(installer, ct);
                if (installer.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        $"The Future Pinball installer exited with code {installer.ExitCode}."
                    );
                }
            }

            if (!File.Exists(Path.Combine(s.FpDir, "Future Pinball.exe")))
            {
                if (FpSetup.AutoDetect() is { } detected)
                {
                    s.FpDir = detected;
                }
            }
            if (!File.Exists(Path.Combine(s.FpDir, "Future Pinball.exe")))
            {
                throw new InvalidOperationException(
                    "Future Pinball wasn't found in the selected folder. Set the folder on Setup → Future Pinball, then install BAM-OpenVR."
                );
            }

            EnsureDesktopBam(s);
            status?.Invoke("Installing BAM-OpenVR alongside desktop BAM…");
            await InstallOpenVrAsync(s, progress, status, ct);
        }
        finally
        {
            if (File.Exists(installerPath))
            {
                File.Delete(installerPath);
            }
        }
    }

    public static void EnsureDesktopBam(AppSettings s)
    {
        if (!File.Exists(FpSetup.LoaderPath(s)))
        {
            throw new InvalidOperationException(
                "Future Pinball was found, but desktop BAM's FPLoader.exe is missing from the selected folder. Rerun the official Future Pinball + BAM installer and choose this folder."
            );
        }
    }

    public static async Task WaitForInstallerAsync(Process installer, CancellationToken ct)
    {
        try
        {
            await installer.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (!installer.HasExited)
            {
                try
                {
                    installer.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (installer.HasExited) { }
            }

            await installer.WaitForExitAsync();
            throw;
        }
    }

    public static async Task InstallOpenVrAsync(
        AppSettings s,
        IProgress<double>? progress,
        Action<string>? status,
        CancellationToken ct
    )
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Future Pinball is Windows-only.");
        }
        if (
            string.IsNullOrWhiteSpace(s.FpDir)
            || !File.Exists(Path.Combine(s.FpDir, "Future Pinball.exe"))
        )
        {
            throw new InvalidOperationException(
                "Install Future Pinball first, then choose its folder on Setup → Future Pinball."
            );
        }
        if (Process.GetProcessesByName("FPLoader").Length > 0)
        {
            throw new InvalidOperationException("Close FPLoader before installing BAM-OpenVR.");
        }

        var archivePath = Path.Combine(Path.GetTempPath(), $"BAM-OpenVR-{Guid.NewGuid():N}.zip");
        try
        {
            status?.Invoke("Downloading BAM-OpenVR…");
            await Http.DownloadFileAsync(OpenVrUrl, archivePath, progress, ct);
            ct.ThrowIfCancellationRequested();
            status?.Invoke("Installing BAM-OpenVR beside desktop BAM…");
            InstallOpenVrArchive(s, archivePath);
        }
        finally
        {
            if (File.Exists(archivePath))
            {
                File.Delete(archivePath);
            }
        }
    }

    public static void InstallOpenVrArchive(AppSettings s, string archivePath)
    {
        if (
            string.IsNullOrWhiteSpace(s.FpDir)
            || !File.Exists(Path.Combine(s.FpDir, "Future Pinball.exe"))
        )
        {
            throw new InvalidOperationException(
                "Choose the folder containing Future Pinball.exe before installing BAM-OpenVR."
            );
        }
        if (!IsOpenVrArchive(archivePath))
        {
            throw new InvalidDataException("The downloaded file isn't a BAM-OpenVR package.");
        }

        TableInstaller.Extract(archivePath, s.FpDir);
        if (!File.Exists(FpSetup.LoaderPath(s, vr: true)))
        {
            throw new InvalidDataException(
                "The BAM-OpenVR package didn't install FPLoader.exe into BAM-OpenVR."
            );
        }
    }

    public static bool IsOpenVrArchive(string archivePath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            var entries = archive
                .Entries.Select(entry => entry.FullName.Replace('\\', '/'))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return entries.Contains("BAM-OpenVR/FPLoader.exe")
                && entries.Contains("BAM-OpenVR/plugins/OpenVR.dll")
                && entries.Contains("BAM-OpenVR/plugins/openvr_api.dll");
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}

/// <summary>BAM is published on ravarcade.pl; this reads its latest version for update status.</summary>
public static partial class BamCheck
{
    public const string DownloadPage = "https://www.ravarcade.pl/";

    public static async Task<string?> LatestAsync(CancellationToken ct)
    {
        var html = await Http.Client.GetStringAsync(DownloadPage, ct);
        return ParseLatest(html);
    }

    /// <summary>Reads "BAM version: v.1.5-412" (the site's format) into "1.5-412".</summary>
    public static string? ParseLatest(string html) =>
        VersionRegex().Match(html) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Version stamped on the installed FPLoader.exe, if it carries one.</summary>
    public static string? InstalledVersion(AppSettings s, bool vr = false)
    {
        var loader = FpSetup.LoaderPath(s, vr);
        if (string.IsNullOrWhiteSpace(s.FpDir) || !File.Exists(loader))
        {
            return null;
        }

        var v = FileVersionInfo.GetVersionInfo(loader);
        return string.IsNullOrWhiteSpace(v.ProductVersion) ? "installed" : v.ProductVersion.Trim();
    }

    [GeneratedRegex(@"BAM\s+version:\s*v\.?\s*([0-9][0-9.]*(?:-[0-9]+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex VersionRegex();
}
