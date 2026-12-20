using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VrTableManager.Services;

/// <param name="Nightly">A build from VPX's master branch (GitHub Actions), not a published release.</param>
public sealed record VpxRelease(
    string Tag,
    string AssetName,
    string Url,
    long Size,
    bool Nightly = false
);

/// <param name="Latest">Newest BGFX release.</param>
public sealed record VpxReleases(VpxRelease? Latest);

/// <summary>
/// A build the Setup tab's build list offers, so a player can go back to an older one (a nightly that broke
/// something, say). A release knows its download; a nightly stores its run, with its version label loaded from the
/// repository's artifacts in batches and its download looked up when installed (<see cref="VpxSetup.ResolveAsync"/>).
/// </summary>
public sealed record VpxBuildChoice(
    string Label,
    DateTimeOffset Date,
    VpxRelease? Release = null,
    string? ArtifactsUrl = null,
    string? Sha = null
)
{
    /// <summary>The build VPX's folder has now (shown in the list).</summary>
    public bool Installed { get; init; }

    /// <summary>The nightly workflow run this choice represents.</summary>
    public long? RunId { get; init; }

    public override string ToString() => Installed ? Label + " · installed" : Label;
}

/// <summary>Installs Visual Pinball X (BGFX build, which does VR through OpenXR) and prepares a VR settings file.</summary>
public static class VpxSetup
{
    const string ReleasesApi =
        "https://api.github.com/repos/vpinball/vpinball/releases?per_page=30";
    const string VersionFile = "vrtm-version.txt";

    /// <summary>
    /// The version ("10.9.0-7328-01908a0fb") in a BGFX build's asset name for this OS, or null for any other file
    /// and for builds older than 10.9. VPX renamed its builds during 10.9, so both names count: the nightlies from
    /// before the rename keep the old one. Windows has two BGFX (OpenXR VR) builds since: this takes the one with
    /// the Windows editor, the same kind the app installed before, not the standalone one.
    /// </summary>
    static string? BuildVersion(string name)
    {
        string[] prefixes =
        [
            OperatingSystem.IsWindows() ? "VPinballX-Legacy_BGFX-" : "VPinballX-",
            "VPinballX_BGFX-",
        ];
        if (
            prefixes.FirstOrDefault(name.StartsWith) is not { } prefix
            || !name.EndsWith(AssetSuffix)
        )
        {
            return null;
        }

        var version = name[prefix.Length..^AssetSuffix.Length];
        return Version.TryParse(version.Split('-')[0], out var v) && v >= new Version(10, 9)
            ? version
            : null;
    }

    /// <summary>Asset name suffix for this OS.</summary>
    static string AssetSuffix =>
        OperatingSystem.IsWindows() ? "-windows-x64-Release.zip"
        : OperatingSystem.IsMacOS()
            ? (
                RuntimeInformation.OSArchitecture == Architecture.Arm64
                    ? "-macos-arm64-Release.dmg"
                    : "-macos-x64-Release.dmg"
            )
        : "-linux-x64-Release.tar.gz";

    /// <summary>The newest BGFX release, or null.</summary>
    public static async Task<VpxRelease?> FindLatestAsync(
        CancellationToken ct,
        bool nightly = false
    ) => (await FindReleasesAsync(ct, nightly)).Latest;

    /// <summary>
    /// The newest BGFX release. With <paramref name="nightly"/> (the "nightly builds" setting), the newest
    /// master-branch build stands in for the release when it's newer.
    /// </summary>
    public static async Task<VpxReleases> FindReleasesAsync(
        CancellationToken ct,
        bool nightly = false
    )
    {
        var releases = ParseReleases(await GitHubApi.GetStringAsync(ReleasesApi, ct));
        return nightly ? WithNightly(releases, await FindNightlyAsync(ct)) : releases;
    }

    /// <summary>The nightly build in place of the release when it's newer.</summary>
    public static VpxReleases WithNightly(VpxReleases r, VpxRelease? nightly) =>
        nightly == null || (r.Latest != null && !IsNewer(nightly.Tag, r.Latest.Tag))
            ? r
            : new VpxReleases(nightly);

    // Every push to VPX's master branch builds all platforms in the "vpinball" workflow. GitHub only hands
    // workflow artifacts to signed-in users; nightly.link serves the same files publicly.
    const string NightlyRunsApi =
        "https://api.github.com/repos/vpinball/vpinball/actions/workflows/vpinball.yml/runs?branch=master&event=push&status=success&per_page=1";

    // The build list's nightlies: VPX's master branch builds several times a day, so this reaches back about a week.
    const string NightlyRunsListApi =
        "https://api.github.com/repos/vpinball/vpinball/actions/workflows/vpinball.yml/runs?branch=master&event=push&status=success&per_page=60";
    const string RepositoryArtifactsApi =
        "https://api.github.com/repos/vpinball/vpinball/actions/artifacts?per_page=100&page=";
    const string NightlyDownload = "https://nightly.link/vpinball/vpinball/actions/artifacts/";

    /// <summary>The BGFX build from the newest successful master-branch run, or null.</summary>
    public static async Task<VpxRelease?> FindNightlyAsync(CancellationToken ct) =>
        ParseNightlyRuns(await GitHubApi.GetStringAsync(NightlyRunsApi, ct)).FirstOrDefault()
            is { } run
            ? await ResolveAsync(run, ct)
            : null;

    /// <summary>
    /// Every build the build list offers, releases first, each newest first, and with <paramref name="nightly"/>
    /// the recent nightlies too.
    /// </summary>
    public static async Task<List<VpxBuildChoice>> FindBuildsAsync(
        CancellationToken ct,
        bool nightly
    )
    {
        var releases = GitHubApi.GetStringAsync(ReleasesApi, ct);
        var runs = nightly ? GitHubApi.GetStringAsync(NightlyRunsListApi, ct) : null;
        var builds = ParseReleaseList(await releases);
        if (runs != null)
        {
            builds.AddRange(await AddNightlyArtifactTagsAsync(ParseNightlyRuns(await runs), ct));
        }
        // Releases first (a handful, easy to find by version), then the nightlies: by date alone a week of nightlies
        // would bury every release.
        return [.. builds.OrderBy(b => b.Release == null).ThenByDescending(b => b.Date)];
    }

    /// <summary>Every release with a BGFX build for this OS, including releases marked "DO NOT USE".</summary>
    public static List<VpxBuildChoice> ParseReleaseList(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<VpxBuildChoice>();
        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            var name = rel.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var doNotUse = name.StartsWith("DO NOT USE", StringComparison.OrdinalIgnoreCase);
            if (rel.GetProperty("draft").GetBoolean() || BgfxAsset(rel) is not { } asset)
            {
                continue;
            }

            var date = DateOf(rel, "published_at");
            list.Add(
                new VpxBuildChoice(
                    ReleaseLabel(name, asset.Tag, date) + (doNotUse ? " · marked DO NOT USE" : ""),
                    date,
                    Release: asset
                )
            );
        }
        return list;
    }

    /// <summary>
    /// "10.9.0 Beta 2 · release · 7328 · 2026-12-12", from the release's title on GitHub ("Visual Pinball X
    /// 10.9.0 Beta 2"), so a beta says it is one. A release titled another way shows its tag.
    /// </summary>
    static string ReleaseLabel(string name, string tag, DateTimeOffset date)
    {
        const string product = "Visual Pinball X ";
        return name.StartsWith(product) && tag.Split('-') is [_, var build, ..]
            ? $"{name[product.Length..]} · release · {build} · {date:yyyy-MM-dd}"
            : $"{tag} · release · {date:yyyy-MM-dd}";
    }

    /// <summary>"10.9.0 · nightly · 7329 · 2026-12-12 15:23 UTC".</summary>
    static string NightlyLabel(string tag, DateTimeOffset date)
    {
        var parts = tag.TrimStart('v').Split('-');
        var build = parts.Length > 1 ? $" · {parts[1]}" : "";
        return $"{parts[0]} · nightly{build} · {date:yyyy-MM-dd HH:mm} UTC";
    }

    /// <summary>Successful master-branch runs (one nightly build each), newest first.</summary>
    public static List<VpxBuildChoice> ParseNightlyRuns(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<VpxBuildChoice>();
        foreach (var run in doc.RootElement.GetProperty("workflow_runs").EnumerateArray())
        {
            var sha = run.GetProperty("head_sha").GetString() ?? "";
            var date = DateOf(run, "created_at");
            list.Add(
                new VpxBuildChoice(
                    $"Nightly · {date:yyyy-MM-dd HH:mm} UTC · {sha[..Math.Min(9, sha.Length)]}",
                    date,
                    ArtifactsUrl: run.GetProperty("artifacts_url").GetString() + "?per_page=100",
                    Sha: sha
                )
                {
                    RunId = run.GetProperty("id").GetInt64(),
                }
            );
        }
        return list;
    }

    /// <summary>Maps the repository artifact list's BGFX assets to the nightly workflow run IDs.</summary>
    public static IReadOnlyDictionary<long, string> ParseNightlyArtifactTags(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var tags = new Dictionary<long, string>();
        foreach (var artifact in doc.RootElement.GetProperty("artifacts").EnumerateArray())
        {
            if (TryNightlyArtifactTag(artifact, out var runId, out var tag))
            {
                tags[runId] = tag;
            }
        }
        return tags;
    }

    /// <summary>Replaces date/hash-only nightly labels with their full VPX version, build and commit hash.</summary>
    public static List<VpxBuildChoice> WithNightlyArtifactTags(
        IEnumerable<VpxBuildChoice> builds,
        IReadOnlyDictionary<long, string> tags
    ) =>
        [
            .. builds.Select(build =>
                build.RunId is { } runId && tags.TryGetValue(runId, out var tag)
                    ? build with
                    {
                        Label = NightlyLabel(tag, build.Date),
                    }
                    : build
            ),
        ];

    static async Task<List<VpxBuildChoice>> AddNightlyArtifactTagsAsync(
        List<VpxBuildChoice> builds,
        CancellationToken ct
    )
    {
        const int pageSize = 100;
        const int pagesPerBatch = 4;
        var runIds = builds.Select(build => build.RunId).OfType<long>().ToHashSet();
        if (runIds.Count == 0)
        {
            return builds;
        }

        var oldestRun = builds.Min(build => build.Date);
        var tags = new Dictionary<long, string>();
        long totalCount = long.MaxValue;
        bool ProcessPage(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var response = doc.RootElement;
            var artifacts = response.GetProperty("artifacts");
            totalCount = response.GetProperty("total_count").GetInt64();
            foreach (var artifact in artifacts.EnumerateArray())
            {
                if (
                    TryNightlyArtifactTag(artifact, out var runId, out var tag)
                    && runIds.Contains(runId)
                )
                {
                    tags[runId] = tag;
                }
            }

            var olderThanRequestedRuns =
                artifacts.GetArrayLength() > 0
                && artifacts
                    .EnumerateArray()
                    .All(artifact =>
                        TryDateOf(artifact, "created_at", out var date) && date < oldestRun
                    );
            return (artifacts.GetArrayLength() > 0 && olderThanRequestedRuns)
                || runIds.All(runId => tags.ContainsKey(runId));
        }

        var firstPage = await GitHubApi.GetStringAsync(RepositoryArtifactsApi + "1", ct);
        if (!ProcessPage(firstPage) && totalCount > pageSize)
        {
            var lastPage = (int)Math.Ceiling(totalCount / (double)pageSize);
            for (var first = 2; first <= lastPage; first += pagesPerBatch)
            {
                var count = Math.Min(pagesPerBatch, lastPage - first + 1);
                var pages = await Task.WhenAll(
                    Enumerable
                        .Range(first, count)
                        .Select(page => GitHubApi.GetStringAsync(RepositoryArtifactsApi + page, ct))
                );
                var shouldStop = false;
                foreach (var page in pages)
                {
                    if (ProcessPage(page))
                    {
                        shouldStop = true;
                        break;
                    }
                }
                if (shouldStop)
                {
                    break;
                }
            }
        }

        return WithNightlyArtifactTags(builds, tags);
    }

    static bool TryNightlyArtifactTag(JsonElement artifact, out long runId, out string tag)
    {
        runId = 0;
        tag = "";
        if (
            !artifact.TryGetProperty("workflow_run", out var workflowRun)
            || workflowRun.ValueKind != JsonValueKind.Object
            || !workflowRun.TryGetProperty("id", out var id)
            || !id.TryGetInt64(out runId)
            || !artifact.TryGetProperty("name", out var nameElement)
            || nameElement.ValueKind != JsonValueKind.String
            || NightlyTagFromArtifactName(nameElement.GetString() ?? "") is not { } parsedTag
        )
        {
            return false;
        }

        tag = parsedTag;
        return true;
    }

    static string? NightlyTagFromArtifactName(string name) =>
        BuildVersion(name) is { } version ? "v" + version : null;

    static DateTimeOffset DateOf(JsonElement e, string property) =>
        TryDateOf(e, property, out var date) ? date : DateTimeOffset.MinValue;

    static bool TryDateOf(JsonElement e, string property, out DateTimeOffset date)
    {
        date = DateTimeOffset.MinValue;
        return e.TryGetProperty(property, out var d)
            && d.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(d.GetString(), out date);
    }

    /// <summary>
    /// The download for a build in the list: a release's own, or a nightly run's BGFX artifact (null when GitHub
    /// no longer has it: workflow artifacts expire).
    /// </summary>
    public static async Task<VpxRelease?> ResolveAsync(
        VpxBuildChoice build,
        CancellationToken ct
    ) =>
        build.Release
        ?? (
            build.ArtifactsUrl is { } url
                ? ParseNightlyArtifacts(await GitHubApi.GetStringAsync(url, ct))
                : null
        );

    /// <summary>Whether <paramref name="installed"/> (a tag like "v10.8.1-6625-2ad1916b2") is this build.</summary>
    public static bool IsInstalled(VpxBuildChoice build, string? installed) =>
        installed != null
        && (
            build.Release is { } r
                ? installed == r.Tag || SameBuild(installed, r.Tag)
                : build.Sha is { Length: >= 7 } sha
                    && installed.Split('-') is [_, _, var hash, ..]
                    && hash.Length >= 7
                    && sha.StartsWith(hash, StringComparison.OrdinalIgnoreCase)
        );

    public static VpxRelease? ParseNightlyArtifacts(string json)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var a in doc.RootElement.GetProperty("artifacts").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            var tag = NightlyTagFromArtifactName(name);
            if (a.GetProperty("expired").GetBoolean() || tag == null)
            {
                continue;
            }
            return new VpxRelease(
                tag,
                name,
                NightlyDownload + a.GetProperty("id").GetInt64() + ".zip",
                a.GetProperty("size_in_bytes").GetInt64(),
                Nightly: true
            );
        }
        return null;
    }

    public static VpxReleases ParseReleases(string json)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            if (rel.GetProperty("draft").GetBoolean())
            {
                continue;
            }

            var asset = BgfxAsset(rel);
            if (asset == null)
            {
                continue;
            }

            return new VpxReleases(asset);
        }
        return new VpxReleases(null);
    }

    static VpxRelease? BgfxAsset(JsonElement rel)
    {
        foreach (var asset in rel.GetProperty("assets").EnumerateArray())
        {
            var an = asset.GetProperty("name").GetString() ?? "";
            if (BuildVersion(an) != null)
            {
                return new VpxRelease(
                    rel.GetProperty("tag_name").GetString()!,
                    an,
                    asset.GetProperty("browser_download_url").GetString()!,
                    asset.GetProperty("size").GetInt64()
                );
            }
        }
        return null;
    }

    /// <summary>Starts <see cref="DescribeUpdate"/>'s line for a build you picked and are staying on ("Pinned v… → v…").</summary>
    public const string PinnedMark = "Pinned ";

    /// <summary>
    /// The Setup tab's line about VPX updates, and whether to offer one. <paramref name="kept"/> is a build the
    /// player picked from the build list (<see cref="AppSettings.VpxKeptBuild"/>): while it's installed, newer
    /// builds are mentioned but not offered, so going back to an older build doesn't get undone by an update.
    /// </summary>
    public static (string Text, bool HasUpdate) DescribeUpdate(
        VpxReleases r,
        string? installed,
        string? kept = null
    )
    {
        if (r.Latest == null)
        {
            return (
                installed != null
                    ? $"Keeping your installed {installed}."
                    : "No VPX release found for this OS.",
                false
            );
        }

        var latest = r.Latest.Nightly ? $"{r.Latest.Tag} (nightly)" : r.Latest.Tag;
        if (installed == null)
        {
            return ($"Not Installed: latest is {latest}.", false);
        }

        if (installed == r.Latest.Tag || SameBuild(installed, r.Latest.Tag))
        {
            return ($"Up to date ({installed}).", false);
        }
        if (kept != null && (installed == kept || SameBuild(installed, kept)))
        {
            // Drawn like an update line (VersionChange), the pinned build in yellow; still not offered.
            return (
                $"{PinnedMark}{installed} → {latest}. Newer builds aren't installed while you stay on the build you "
                    + "picked: INSTALL / UPDATE VPX on the VPX page installs the newest and turns updates back on.",
                false
            );
        }
        // Don't replace a build newer than the latest release available to this app.
        if (IsNewer(installed, r.Latest.Tag))
        {
            return ($"Keeping your installed {installed}.", false);
        }

        return ($"{installed} → {latest}", true);
    }

    static (Version v, int build) ParseTag(string t)
    {
        var parts = t.TrimStart('v').Split('-');
        return (
            Version.TryParse(parts[0], out var v) ? v : new Version(0, 0),
            parts.Length > 1 && int.TryParse(parts[1], out var n) ? n : 0
        );
    }

    /// <summary>Compares tags like "v10.8.1-5436-af26b2d93" by their version and build number.</summary>
    static bool IsNewer(string a, string b)
    {
        var (va, ba) = ParseTag(a);
        var (vb, bb) = ParseTag(b);
        return va != vb ? va > vb : ba > bb;
    }

    static bool SameBuild(string a, string b) => ParseTag(a) == ParseTag(b);

    /// <summary>
    /// The installed build's tag: the one this app wrote when it installed VPX, else (VPX unzipped by hand into the
    /// folder) read from the program's own version ("10.8.1.5436.af26b2d93" → "v10.8.1-5436-af26b2d93").
    /// </summary>
    public static string? InstalledVersion(AppSettings s)
    {
        if (FindExe(s) is not { } exe)
        {
            return null;
        }

        var f = Path.Combine(s.VpxDir, VersionFile);
        var recorded = File.Exists(f) ? File.ReadAllText(f).Trim() : null;
        var productVersion = FileVersionInfo.GetVersionInfo(exe).ProductVersion;
        return TagFromInstalledMetadata(recorded, productVersion);
    }

    /// <summary>
    /// Uses the saved tag when it contains the version, build and hash; older hash-only markers fall back to VPX's
    /// own product version so Setup can show the full installed build.
    /// </summary>
    public static string? TagFromInstalledMetadata(string? recordedTag, string? productVersion)
    {
        var recorded = recordedTag?.Trim();
        if (HasVersionAndHash(recorded))
        {
            return recorded;
        }

        return TagFromProductVersion(productVersion)
            ?? (string.IsNullOrWhiteSpace(recorded) ? null : recorded);
    }

    static bool HasVersionAndHash(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return false;
        }

        var parts = tag.TrimStart('v').Split('-');
        return parts.Length >= 3
            && Version.TryParse(parts[0], out _)
            && int.TryParse(parts[1], out _)
            && !string.IsNullOrWhiteSpace(parts[2]);
    }

    public static string? TagFromProductVersion(string? productVersion)
    {
        var p = (productVersion ?? "").Trim().Split('.');
        if (p.Length < 4 || !p.Take(4).All(x => int.TryParse(x, out _)))
        {
            return null;
        }

        return $"v{p[0]}.{p[1]}.{p[2]}-{p[3]}" + (p.Length > 4 && p[4] != "" ? "-" + p[4] : "");
    }

    public static async Task InstallAsync(
        AppSettings s,
        VpxRelease rel,
        IProgress<double> progress,
        Action<string> status,
        CancellationToken ct
    )
    {
        // Unzipping over an older install would change it.
        if (WhyNotInstallInto(s.VpxDir) is { } why)
        {
            throw new InvalidOperationException(why);
        }

        var tmp = Path.Combine(Path.GetTempPath(), rel.AssetName);
        status($"Downloading {rel.AssetName} ({rel.Size / 1_048_576} MB)…");
        try
        {
            await Http.DownloadFileAsync(rel.Url, tmp, progress, ct);
        }
        catch
        {
            try
            {
                File.Delete(tmp);
            }
            catch { } // don't leave a half download in Temp
            throw;
        }
        // A nightly comes as a GitHub artifact: always a zip. On Windows that zip is the build itself; elsewhere
        // it holds the .dmg / .tar.gz, which is taken out and used as the download.
        if (rel.Nightly && !rel.AssetName.EndsWith(".zip"))
        {
            var wrapped = tmp + ".zip";
            File.Move(tmp, wrapped, overwrite: true);
            using (var zip = ZipFile.OpenRead(wrapped))
            {
                (
                    zip.GetEntry(rel.AssetName)
                    ?? throw new InvalidDataException(
                        $"{rel.AssetName} wasn't in the nightly download."
                    )
                ).ExtractToFile(tmp, overwrite: true);
            }

            File.Delete(wrapped);
        }

        if (tmp.EndsWith(".dmg"))
        {
            // macOS: hand the disk image to Finder; the user drags the app out.
            Process.Start("open", tmp);
            status("Opened the VPX disk image. Drag VPinballX to Applications.");
            return;
        }

        status("Extracting… (antivirus may scan the new files; this can take a minute)");
        Directory.CreateDirectory(s.VpxDir);
        await Task.Run(() => TableInstaller.Extract(tmp, s.VpxDir), ct);
        await File.WriteAllTextAsync(Path.Combine(s.VpxDir, VersionFile), rel.Tag, ct);
        File.Delete(tmp);
        EnsureVrIni(s);
    }

    /// <summary>
    /// The version ("10.8.1") of a folder whose VPX is all older than 10.9, else null: no VPX there, a 10.9 or later
    /// one, one whose version can't be read, or one this app installed (that one can be updated).
    /// </summary>
    public static string? OldVersion(string dir, Func<string, string?>? productVersion = null)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return null;
        }

        productVersion ??= f => FileVersionInfo.GetVersionInfo(f).ProductVersion;
        var needed = new Version(10, 9);
        try
        {
            // Written by this app's install.
            if (File.Exists(Path.Combine(dir, VersionFile)))
            {
                return null;
            }

            var versions = Executables(
                    dir,
                    new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        MaxRecursionDepth = 2,
                        IgnoreInaccessible = true,
                    }
                )
                .Select(f => Parse(productVersion(f)))
                .OfType<Version>()
                .ToList();
            return versions.Count > 0 && versions.All(v => v < needed)
                ? versions.Max()!.ToString(3)
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        // "10.8.1.5436.af26b2d93", "10, 7, 0, 0" or a tag such as "v10.9.0-7328-01908a0fb".
        static Version? Parse(string? text)
        {
            var parts = (text ?? "").Trim().TrimStart('v').Split('-')[0].Split('.', ',');
            return
                parts.Length >= 3
                && int.TryParse(parts[0], out var major)
                && int.TryParse(parts[1], out var minor)
                && int.TryParse(parts[2], out var patch)
                ? new Version(major, minor, patch)
                : null;
        }
    }

    /// <summary>Why VPX isn't installed or updated into <paramref name="dir"/>, or null.</summary>
    public static string? WhyNotInstallInto(string dir) =>
        OldVersion(dir) is { } old
            ? $"The VPX install folder has VPX {old}. Choose an empty or new folder for VPX 10.9, so that install stays as it is."
            : null;

    static IEnumerable<string> Executables(string dir, EnumerationOptions options) =>
        Directory
            .EnumerateFiles(dir, "VPinballX*", options)
            .Where(f =>
                OperatingSystem.IsWindows()
                    ? f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    : Path.GetExtension(f) == ""
            );

    public static string? FindExe(AppSettings s)
    {
        if (!Directory.Exists(s.VpxDir))
        {
            return null;
        }

        var files = Executables(
                s.VpxDir,
                new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    MatchType = MatchType.Win32,
                    AttributesToSkip = 0,
                    IgnoreInaccessible = false,
                }
            )
            .ToList();
        return files.FirstOrDefault(f =>
                Path.GetFileName(f).Contains("BGFX", StringComparison.OrdinalIgnoreCase)
            ) ?? files.FirstOrDefault();
    }

    /// <summary>The manager's VR overrides on top of the player's own VPinballX.ini (<see cref="VpxIniLayers"/>).</summary>
    public static string VrIniPath(AppSettings s) =>
        Path.Combine(s.VpxDir, "VrTableManager-VR.ini");

    /// <summary>The manager's desktop overrides on top of the player's own VPinballX.ini (<see cref="VpxIniLayers"/>).</summary>
    public static string DesktopIniPath(AppSettings s) =>
        Path.Combine(s.VpxDir, "VrTableManager-Desktop.ini");

    /// <summary>The manager's cabinet overrides on top of the player's own VPinballX.ini (<see cref="VpxIniLayers"/>).</summary>
    public static string CabinetIniPath(AppSettings s) =>
        Path.Combine(s.VpxDir, "VrTableManager-Cabinet.ini");

    /// <summary>
    /// VPX reads [PlayerVR] AskToTurnOn (0 = Enabled, 1 = Autodetect, 2 = Disabled).
    /// These are overrides: the player's own VPinballX.ini stays untouched.
    /// </summary>
    public static void EnsureVrIni(AppSettings s)
    {
        var ini = VrIniPath(s);
        SetOverride(ini, "PlayerVR", "AskToTurnOn", "0");
        var rate = s.VrRefreshRate switch
        {
            72 => 1,
            80 => 2,
            90 => 3,
            120 => 4,
            _ => 0,
        };
        SetOverride(ini, "PlayerVR", "DisplayRefreshRate", rate.ToString());
        SetPlugins(s, ini, vr: true);
        // VPX's default backglass ([PlayerVR] AddBackglass) isn't set here: it's picked per table at launch
        // (VrBackglassFor), or left to VPX's own setting when that's turned off.
        // Controls aren't copied in: VR play inherits the ones in the player's own VPinballX.ini (and keeps
        // following them) unless it has its own (VpxInput.Import, or remapped during VR play).
    }

    /// <summary>
    /// VPX's default backglass for one VR launch: "0" for a VR table, "1" for a desktop or cabinet one, null to leave
    /// VPX's own setting. The PuP and B2S plugins draw into a backglass display VPX only puts in the VR scene when the
    /// table has its own VR backglass, so a desktop table's PuP pack or .directb2s needs VPX's default one added. A
    /// VR table has its own backbox and DMD, and VPX's panel gets in their way. A table without catalog features
    /// (added from a loose file) isn't known either way, so VPX decides. The catalog's VR tag doesn't promise a
    /// backbox (Aliens has none), so your own choice for the table comes first, whatever the automatic setting
    /// says. VPX's table setting still beats this.
    /// </summary>
    public static string? VrBackglassFor(AppSettings s, Models.TableManifest? table) =>
        table?.VrBackglass is { } chosen ? (chosen ? "1" : "0")
        : !s.VrAutoBackglass || table is null || table.Features.Count == 0 ? null
        : table.Features.Any(f =>
            f.Equals("VR", StringComparison.OrdinalIgnoreCase)
            || f.Equals("Hybrid", StringComparison.OrdinalIgnoreCase)
        )
            ? "0"
        : "1";

    /// <summary>
    /// Desktop play: VR off even if the player's own settings turn it on, and the same plugins as VR, so the
    /// table's ROMs, PuP pack and backglass are found in its own folder (without the built-in PinMAME, VPX asks a
    /// separately installed VPinMAME, which looks in its own roms folder).
    /// </summary>
    public static void EnsureDesktopIni(AppSettings s)
    {
        var ini = DesktopIniPath(s);
        SetOverride(ini, "PlayerVR", "AskToTurnOn", "2");
        SetPlugins(s, ini, vr: false);
    }

    /// <summary>
    /// Cabinet play: VR off and the same plugins as desktop play, and VPX's cabinet view of the table. Screens aren't
    /// set unless the player picks them (<see cref="CabinetSetup"/>), so the cabinet's own VPX setup decides them.
    /// </summary>
    public static void EnsureCabinetIni(AppSettings s)
    {
        var ini = CabinetIniPath(s);
        var existed = File.Exists(ini);
        SeedCabinetIni(s);
        if (!existed && !File.Exists(ini))
        {
            // Only the first time, and not for a copy of the desktop file (SeedCabinetIni): that one keeps the view
            // the player had. After that, the view is whatever the player chose.
            SetOverride(ini, "Player", "BGSet", "1");
        }
        SetOverride(ini, "PlayerVR", "AskToTurnOn", "2");
        SetPlugins(s, ini, vr: false);
    }

    /// <summary>
    /// The cabinet lobby used to play tables with the desktop file. For someone who used it
    /// (<see cref="AppSettings.LobbyCabinetMode"/>), the cabinet file starts as a copy of that one, so nothing
    /// changes for them.
    /// </summary>
    public static void SeedCabinetIni(AppSettings s)
    {
        var cabinet = CabinetIniPath(s);
        var desktop = DesktopIniPath(s);
        if (s.LobbyCabinetMode && !File.Exists(cabinet) && File.Exists(desktop))
        {
            File.Copy(desktop, cabinet);
        }
    }

    static void SetPlugins(AppSettings s, string ini, bool vr)
    {
        // VPX's built-in PinMAME reads each table's own pinmame\roms, nvram and alias.txt (where this app
        // puts them); without it VPX falls back to a separately installed VPinMAME and its global roms
        // folder. Serum, VNI and AltSound are its colorization and sound companions, read from the table folder.
        // AlphaDMD turns segment score displays into a DMD picture, for tables that show their scores on a DMD flasher.
        var on = s.UseBuiltInPinmame ? "1" : "0";
        foreach (var plugin in BuiltInPinmamePlugins)
        {
            SetOverride(ini, "Plugin." + plugin, "Enable", on);
        }
        // PinUP Player plugin: plays a table's pupvideos\<pack> on the backglass/DMD; tables without one are unaffected.
        SetOverride(ini, "Plugin." + PupPlugin, "Enable", s.UsePupPlugin ? "1" : "0");
        // FlexDMD stands in for the FlexDMD/UltraDMD components many originals draw their DMD with (Jaws,
        // Mass Effect); B2S shows a table's .directb2s backglass. Set explicitly rather than left to VPX's default.
        var display = s.UseDisplayPlugins ? "1" : "0";
        foreach (var plugin in DisplayPlugins)
        {
            SetOverride(ini, "Plugin." + plugin, "Enable", display);
        }
        if (vr)
        {
            // VPX's ScoreView plugin stays off in VR: turned on, VPX 10.9 (rev 7267) closed while loading it, before
            // the table started (Rocky Legends). Written rather than left out, so a VR ini an earlier build turned it
            // on in is put right.
            SetOverride(ini, "Plugin." + ScoreViewPlugin, "Enable", "0");
        }
    }

    /// <summary>Id of VPX's Score View plugin (plugins\scoreview\plugin.cfg).</summary>
    public const string ScoreViewPlugin = "ScoreView";

    /// <summary>One setting in an override file, taking away any note that VPX's default wins for it there.</summary>
    static void SetOverride(string ini, string section, string key, string value) =>
        VpxIniLayers.SetOverrides(ini, section, [(key, value)]);

    /// <summary>Id of VPX's PinUP Player plugin (plugins\pup\plugin.cfg).</summary>
    public const string PupPlugin = "PUP";

    /// <summary>VPX's plugins for script-drawn DMDs and .directb2s backglasses.</summary>
    public static readonly string[] DisplayPlugins = ["FlexDMD", "B2S"];

    public static readonly string[] BuiltInPinmamePlugins =
    [
        "PinMAME",
        "Serum",
        "VNI",
        "AltSound",
        "AlphaDMD",
    ];

    /// <summary>Which OpenXR runtime VPX will talk to (Windows only).</summary>
    public static string DescribeOpenXrRuntime()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "Check your OpenXR runtime (e.g. SteamVR or Monado).";
        }

        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Khronos\OpenXR\1"
            );
            var path = key?.GetValue("ActiveRuntime") as string;
            if (string.IsNullOrEmpty(path))
            {
                return "No OpenXR runtime found. Install the Meta Quest Link app (or SteamVR / Virtual Desktop).";
            }

            return $"Active OpenXR runtime: {OpenXrRuntimes.NameFor(path)}";
        }
        catch (Exception e)
        {
            return "Couldn't read OpenXR runtime: " + e.Message;
        }
    }
}

/// <summary>Finds Future Pinball and its separate desktop BAM and BAM-OpenVR loaders.</summary>
public static class FpSetup
{
    public static string DefaultDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "VPinball",
            "Future Pinball"
        );

    public static IEnumerable<string> CandidateDirs()
    {
        yield return @"C:\Games\Future Pinball";
        yield return @"C:\Future Pinball";
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Future Pinball"
        );
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Future Pinball"
        );
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "VPinball",
            "Future Pinball"
        );
    }

    public static string? AutoDetect() =>
        OperatingSystem.IsWindows()
            ? CandidateDirs()
                .FirstOrDefault(d => File.Exists(Path.Combine(d, "Future Pinball.exe")))
            : null;

    public static string LoaderPath(AppSettings s, bool vr = false) =>
        Path.Combine(s.FpDir, vr ? "BAM-OpenVR" : "BAM", "FPLoader.exe");

    public static bool HasFuturePinball(AppSettings s) =>
        !string.IsNullOrWhiteSpace(s.FpDir)
        && File.Exists(Path.Combine(s.FpDir, "Future Pinball.exe"));

    public static bool HasBamOpenVr(AppSettings s) => File.Exists(LoaderPath(s, vr: true));

    public static string Describe(AppSettings s)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "Future Pinball is Windows-only.";
        }

        if (!HasFuturePinball(s))
        {
            return "Future Pinball not found. Install it, then choose its folder.";
        }

        var desktop = File.Exists(LoaderPath(s));
        var vr = HasBamOpenVr(s);
        return (desktop, vr) switch
        {
            (true, true) =>
                "Future Pinball + BAM desktop and BAM-OpenVR ready. Start SteamVR before VR play.",
            (true, false) => "Future Pinball + BAM desktop ready. Install BAM-OpenVR for VR play.",
            (false, true) => "Future Pinball + BAM-OpenVR ready for VR. Desktop BAM is missing.",
            _ => "Future Pinball found, but both BAM desktop and BAM-OpenVR are missing.",
        };
    }
}

/// <summary>
/// A pinball program this app can launch. Add a new class here (and to <see cref="Engines.All"/>)
/// to support another one, e.g. Pinball FX through UEVR.
/// </summary>
public interface IPinballEngine
{
    /// <summary>Matches <see cref="Models.TableManifest.Engine"/>.</summary>
    string Id { get; }
    string DisplayName { get; }
    bool SupportsDesktopMode { get; }

    /// <summary>One-line readiness summary for the Setup tab.</summary>
    string DescribeSetup(AppSettings s);

    /// <summary>Tables this engine owns that don't come from the file installer (e.g. store-bought tables).</summary>
    IEnumerable<InstalledTable> ListExtraTables(AppSettings s) => [];

    /// <summary>False when the tables belong to a store (Steam/Epic), so the app must not remove files.</summary>
    bool ManagesFiles => true;

    /// <summary>Starts the table and returns the process whose exit means "back to the picker".</summary>
    Task<Process> LaunchAsync(
        AppSettings s,
        InstalledTable table,
        PlayMode mode,
        CancellationToken ct
    );
}

public sealed class VpxEngine : IPinballEngine
{
    public string Id => Models.TableManifest.Vpx;
    public string DisplayName => "Visual Pinball X";
    public bool SupportsDesktopMode => true;

    public string DescribeSetup(AppSettings s) =>
        VpxSetup.InstalledVersion(s) is { } v
            ? $"Installed: {v}. {VpxSetup.DescribeOpenXrRuntime()}"
            : "Not installed.";

    public Task<Process> LaunchAsync(
        AppSettings s,
        InstalledTable table,
        PlayMode mode,
        CancellationToken ct
    ) =>
        // Off the caller's thread: preparing can copy a large table and wait for PINemHi's monitor.
        Task.Run(() => Launcher.StartVpx(s, table.TablePath, mode, table.Manifest));
}

public sealed class FuturePinballEngine : IPinballEngine
{
    public string Id => Models.TableManifest.FuturePinball;
    public string DisplayName => "Future Pinball (BAM)";

    public bool SupportsDesktopMode => true;

    public string DescribeSetup(AppSettings s) => FpSetup.Describe(s);

    public Task<Process> LaunchAsync(
        AppSettings s,
        InstalledTable table,
        PlayMode mode,
        CancellationToken ct
    ) => Task.FromResult(Launcher.StartFp(s, table.TablePath, mode));
}

public static class Engines
{
    public static readonly IReadOnlyList<IPinballEngine> All =
    [
        new VpxEngine(),
        new FuturePinballEngine(),
        new PinballFxUevrEngine(),
        new PinballMUevrEngine(),
    ];

    public static IPinballEngine For(string id) => All.FirstOrDefault(e => e.Id == id) ?? All[0];
}

public static class Launcher
{
    public static Process StartVpx(
        AppSettings s,
        string tablePath,
        PlayMode mode,
        Models.TableManifest? table = null
    )
    {
        var vr = mode == PlayMode.Vr;
        var exe =
            VpxSetup.FindExe(s)
            ?? throw new InvalidOperationException(
                "Visual Pinball X isn't installed yet (Setup tab)."
            );
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
        };
        // First, so everything after reads the table as it will be played.
        var pinemhi = PinemhiLaunch.Prepare(s, tablePath, table, vr, PlaySession.Log);
        if (!s.ApplyVpxSettings)
        {
            foreach (var a in VpxArgs(null, tablePath))
            {
                psi.ArgumentList.Add(a);
            }

            var roomSwitchLaunch = PrepareTableLaunch(
                tablePath,
                vr,
                s,
                cabinetBackglass: null,
                pinemhi?.Panel,
                pinemhi?.Code
            );
            return StartVpxProcess(psi, roomSwitchLaunch, s.UsePupPlugin, pinemhi);
        }

        switch (mode)
        {
            case PlayMode.Vr:
                VpxSetup.EnsureVrIni(s);
                break;
            case PlayMode.Cabinet:
                VpxSetup.EnsureCabinetIni(s);
                break;
            default:
                VpxSetup.EnsureDesktopIni(s);
                break;
        }
        // Only in this launch's play file, not the overrides: the next table gets its own pick.
        var extra = new List<(string, string, string)>();
        // A VR cabinet's backglass panel whose PuP pack draws a backglass: VPX's backglass, moved onto the cabinet by
        // the script copy (VrBackglass). Without it on, the PuP plugin's backglass shows nowhere in VR.
        // One read of the table for both: whether to move VPX's backglass, and whether the table shows VPX's
        // Backglass window itself.
        var (cabinetBackglass, ownDisplay) = vr
            ? VrBackglass.ForLaunch(
                tablePath,
                place: s.UsePupPlugin && s.VrAutoBackglass && table?.VrBackglass != false
            )
            : (null, false);
        if (cabinetBackglass != null)
        {
            extra.Add(("PlayerVR", "AddBackglass", "1"));
            // VPX's backglass is bigger than the panel and can't be resized: PuP's picture is fitted to the panel.
            var padX = cabinetBackglass.PadX.ToString(
                System.Globalization.CultureInfo.InvariantCulture
            );
            var padY = cabinetBackglass.PadY.ToString(
                System.Globalization.CultureInfo.InvariantCulture
            );
            extra.Add(("Plugin." + VpxSetup.PupPlugin, "BGPadLeft", padX));
            extra.Add(("Plugin." + VpxSetup.PupPlugin, "BGPadRight", padX));
            extra.Add(("Plugin." + VpxSetup.PupPlugin, "BGPadTop", padY));
            extra.Add(("Plugin." + VpxSetup.PupPlugin, "BGPadBottom", padY));
        }
        else if (
            ownDisplay
            && table?.VrBackglass != true
            && (s.VrAutoBackglass || VrDmdFix.HasBackup(tablePath))
        )
        {
            // The table shows VPX's Backglass window itself (a cabinet screen fixed with VrDmdFix): VPX would add its
            // own backglass as well, low over the playfield, and it stays in the way. A table this app fixed gets
            // this whatever the automatic backglass setting says: the fix is what put the display there.
            extra.Add(("PlayerVR", "AddBackglass", "0"));
        }
        else if (vr && VpxSetup.VrBackglassFor(s, table) is { } backglass)
        {
            extra.Add(("PlayerVR", "AddBackglass", backglass));
        }
        if (s.UsePupPlugin && PupRootFor(tablePath) is { } pupFolder)
        {
            extra.Add(("Plugin." + VpxSetup.PupPlugin, "PUPFolder", pupFolder));
        }
        // Fit VR to the player: a real cabinet's lockbar height and eye position until they pick their own, and in
        // real-size mode this table's own lockbar width (never kept, or the next table would get it).
        List<(string Section, string Key)> notKept = [];
        if (vr)
        {
            var fit = VrFit.LaunchSettings(s, VpxIniLayers.Effective(s, vr: true), tablePath);
            extra.AddRange(fit.Extra);
            notKept.AddRange(fit.NotKept);
            if (fit.Extra.Count > 0)
            {
                PlaySession.Log(
                    $"{Path.GetFileName(tablePath)}: VR fit "
                        + string.Join(", ", fit.Extra.Select(e => $"{e.Key} = {e.Value}"))
                );
            }
        }
        var play = VpxIniLayers.Build(
            s,
            mode,
            extra: extra,
            notKept: notKept,
            // A position the table keeps for itself isn't everyone's, and a height change in the headset is this
            // table's own (VrFit.OwnPositionKeys, KeepTableHeight), as is a graphics setting its .ini sets
            // (VpxGraphics.OwnTableKeys, e.g. its render scale). All read the table's .ini when it closes.
            // With VR placement left to VPX (VrFitByVpx), positions are saved the way VPX saves them, for every table.
            afterPlay: vr && tablePath.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)
                ? s.VrFitByVpx
                    ? new VpxIniLayers.AfterPlay(NotKept: () => VpxGraphics.OwnTableKeys(tablePath))
                    : new VpxIniLayers.AfterPlay(
                        NotKept: () =>
                            VrFit
                                .OwnPositionKeys(tablePath)
                                .Concat(VpxGraphics.OwnTableKeys(tablePath)),
                        After: (before, after) => VrFit.KeepTableHeight(tablePath, before, after)
                    )
                : null
        );
        foreach (var a in VpxArgs(play.Path, tablePath))
        {
            psi.ArgumentList.Add(a);
        }

        var launch = PrepareTableLaunch(
            tablePath,
            vr,
            s,
            cabinetBackglass,
            pinemhi?.Panel,
            pinemhi?.Code
        );
        var proc = StartVpxProcess(psi, launch, s.UsePupPlugin, pinemhi);
        VpxIniLayers.SaveBackOnExit(proc, play, PlaySession.Log);
        return proc;
    }

    /// <summary>
    /// The installed VPX has its own frontend (a table list it shows when started with no command). Newer builds
    /// come with docs\Frontend.md, which is what's looked for.
    /// </summary>
    public static bool HasVpxFrontend(AppSettings s) =>
        VpxSetup.FindExe(s) is { } exe
        && File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "docs", "Frontend.md"));

    /// <summary>A VPX is open: a second one would share, and overwrite, the file the first runs with.</summary>
    public static bool IsVpxRunning(AppSettings s) =>
        VpxSetup.FindExe(s) is { } exe
        && Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Length > 0;

    /// <summary>
    /// Tables started from the frontend get none of a launch's preparation, so PuP packs left on their VR layout
    /// are put on their desktop one first.
    /// </summary>
    static void DesktopPupLayouts(AppSettings s)
    {
        foreach (var table in TableInstaller.Scan(s))
        {
            var dir = Path.Combine(Path.GetDirectoryName(table.TablePath)!, PupPacks.FolderName);
            try
            {
                foreach (var pack in PupPackOptions.SwitchFor(dir, vr: false))
                {
                    PlaySession.Log($"PuP pack switched to its desktop layout ({pack})");
                }
            }
            catch (Exception e)
            {
                PlaySession.Log($"{dir}: couldn't switch the PuP pack's layout: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Starts VPX's own frontend with the cabinet settings, listing the manager's table folders. What's changed in
    /// it is saved as cabinet settings when it closes.
    /// </summary>
    public static Process StartVpxFrontend(AppSettings s)
    {
        if (!HasVpxFrontend(s))
        {
            throw new InvalidOperationException(
                "The installed Visual Pinball X doesn't have its own frontend. A newer version is needed."
            );
        }

        if (IsVpxRunning(s))
        {
            throw new InvalidOperationException(
                "Visual Pinball is already running. Close it first."
            );
        }

        if (s.UsePupPlugin)
        {
            DesktopPupLayouts(s);
        }

        var exe = VpxSetup.FindExe(s)!;
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
        };
        if (!s.ApplyVpxSettings)
        {
            return Process.Start(psi) ?? throw new InvalidOperationException("VPX didn't start.");
        }

        VpxSetup.EnsureCabinetIni(s);
        // The folders already set up in VPX stay, with the manager's added.
        var folders = VpxIniLayers
            .Effective(s, PlayMode.Cabinet)
            .GetValueOrDefault(("Frontend", "TableFolders"), "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(s.AllTablesDirs)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var play = VpxIniLayers.Build(
            s,
            PlayMode.Cabinet,
            extra: [("Frontend", "TableFolders", string.Join(";", folders))]
        );
        psi.ArgumentList.Add("-Ini");
        psi.ArgumentList.Add(play.Path);
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("VPX didn't start.");
        VpxIniLayers.SaveBackOnExit(proc, play, PlaySession.Log);
        return proc;
    }

    static Process StartVpxProcess(
        ProcessStartInfo psi,
        VrRoomSwitch.Launch roomSwitchLaunch,
        bool fixPupRoot,
        PinemhiLaunch? pinemhi
    )
    {
        // Before VPX: its monitor reads the table's score as it was before the game.
        var scores = pinemhi == null ? null : PinemhiSession.Begin(pinemhi, PlaySession.Log);
        Process proc;
        try
        {
            proc = Process.Start(psi) ?? throw new InvalidOperationException("VPX didn't start.");
        }
        catch
        {
            scores?.Abort();
            LogRoomSwitchRestore(roomSwitchLaunch, fixPupRoot);
            throw;
        }
        scores?.Watch(proc);
        VrRoomSwitch.RestoreOnExit(proc, roomSwitchLaunch, fixPupRoot, PlaySession.Log);
        return proc;
    }

    static void LogRoomSwitchRestore(VrRoomSwitch.Launch launch, bool fixPupRoot)
    {
        if (VrRoomSwitch.Restore(launch, fixPupRoot) is { } changed)
        {
            PlaySession.Log($"{Path.GetFileName(launch.Vpx)}: {changed}");
        }
    }

    static VrRoomSwitch.Launch PrepareTableLaunch(
        string tablePath,
        bool vr,
        AppSettings s,
        VrBackglass.Placement? cabinetBackglass,
        PinemhiPanel.Spec? scorePanel,
        PinemhiRomless.Snippet? romlessCode
    )
    {
        var roomSwitchLaunch = VrRoomSwitch.PrepareForLaunch(
            tablePath,
            vr,
            s.AutoVrRoom,
            s.UsePupPlugin,
            cabinetBackglass,
            scorePanel,
            romlessCode
        );
        try
        {
            if (roomSwitchLaunch.Changed is { } changed)
            {
                PlaySession.Log($"{Path.GetFileName(tablePath)}: {changed}");
            }
            // A VR room picked from VPX's table options (Stranger Things), left at Off: no VR cabinet at all.
            if (
                vr
                && s.AutoVrRoom
                && tablePath.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)
            )
            {
                try
                {
                    if (
                        RomAudio.Script(tablePath) is { } script
                        && VrRoomOption.ForVr(tablePath, script) is { } room
                    )
                    {
                        PlaySession.Log($"{Path.GetFileName(tablePath)}: {room}");
                    }
                }
                catch (Exception e)
                {
                    // Only a convenience: a table whose script can't be read plays as it is.
                    PlaySession.Log(
                        $"{Path.GetFileName(tablePath)}: VR room option skipped: {e.Message}"
                    );
                }
            }
            // PuP packs on the layout for this launch: the VR one (packs installed before VR layouts were chosen, or
            // copied from another install, get theirs now, once), or the pack's desktop one for desktop play.
            if (s.UsePupPlugin)
            {
                var pupDir = Path.Combine(Path.GetDirectoryName(tablePath)!, PupPacks.FolderName);
                foreach (var pack in PupPackOptions.SwitchFor(pupDir, vr))
                {
                    PlaySession.Log(
                        $"{Path.GetFileName(tablePath)}: PuP pack switched to its {(vr ? "VR" : "desktop")} layout ({pack})"
                    );
                }
                if (vr)
                {
                    foreach (var pack in PupPackOptions.SetUpOnce(pupDir))
                    {
                        PlaySession.Log(
                            $"{Path.GetFileName(tablePath)}: PuP pack switched to its VR layout ({pack})"
                        );
                    }
                    // After the layout: the VR cabinet has speakers of its own.
                    foreach (var pack in PupPackOptions.DropCabinetFrames(pupDir))
                    {
                        PlaySession.Log(
                            $"{Path.GetFileName(tablePath)}: PuP pack's speaker-panel frame or stranded FullDMD backdrop turned off ({pack}; its screens.pup is in {PupPackOptions.FrameMarker})"
                        );
                    }
                }
                // After the switch: a pack put back on its VR layout by this launch gets them too.
                foreach (var pack in PupPackOptions.WriteMissingEchoes(pupDir))
                {
                    PlaySession.Log(
                        $"{Path.GetFileName(tablePath)}: PuP pack's layout files written as its .bat does ({pack})"
                    );
                }
            }
            return roomSwitchLaunch;
        }
        catch
        {
            LogRoomSwitchRestore(roomSwitchLaunch, s.UsePupPlugin);
            throw;
        }
    }

    /// <summary>
    /// The PinUP Player plugin's folder for this launch: the table's own folder, when it has a pupvideos\.
    /// The plugin finds the pack there either way, but until the pack opens, a script's PuPlayer.GetRoot is the
    /// plugin's global folder, which is empty when none is set. Scripts that build paths from it as they load
    /// (<c>PuPlayer.GetRoot &amp; "\" &amp; cGameName</c>) need it to be the table's pupvideos\. The plugin
    /// (10.8.1 rev 6625) returns it without a trailing backslash, unlike PinUP Player itself; scripts that leave
    /// the backslash out get one from <see cref="PupRootPaths"/>.
    /// </summary>
    public static string? PupRootFor(string tablePath)
    {
        var dir = Path.GetDirectoryName(tablePath);
        return dir != null && Directory.Exists(Path.Combine(dir, PupPacks.FolderName)) ? dir : null;
    }

    /// <summary>
    /// In VPX 10.8.1, -Play runs the player on its own (no editor) and the process exits when the
    /// table closes. -Minimized / -ExtMinimized only apply to editor commands; combining them with
    /// -Play is a command-line error ("must be used in conjunction with a command that uses the
    /// Win32 editor"), so they must not be passed.
    /// </summary>
    public static List<string> VpxArgs(string? iniPath, string tablePath)
    {
        var args = new List<string>();
        if (iniPath != null)
        {
            args.AddRange(["-Ini", iniPath]);
        }

        args.AddRange(["-Play", tablePath]);
        return args;
    }

    public static Process StartFp(AppSettings s, string tablePath, PlayMode mode)
    {
        var vr = mode == PlayMode.Vr;
        var loader = FpSetup.LoaderPath(s, vr);
        if (!File.Exists(loader))
        {
            throw new InvalidOperationException(
                vr
                    ? "BAM-OpenVR's FPLoader.exe wasn't found (Setup → Future Pinball)."
                    : "BAM's desktop FPLoader.exe wasn't found (Setup → Future Pinball)."
            );
        }

        if (s.ApplyFpRecommendedSettings)
        {
            FuturePinballProfile.Apply(mode);
        }

        return Process.Start(FpStartInfo(s, tablePath, vr))!;
    }

    public static ProcessStartInfo FpStartInfo(AppSettings s, string tablePath, bool vr)
    {
        var loader = FpSetup.LoaderPath(s, vr);
        return new ProcessStartInfo(loader)
        {
            WorkingDirectory = Path.GetDirectoryName(loader)!,
            // Verb "runas" needs the shell, which means arguments go in as one string.
            UseShellExecute = s.FpRunAsAdmin,
            Verb = s.FpRunAsAdmin ? "runas" : "",
            Arguments = $"/open \"{tablePath}\" /play /exit",
        };
    }
}
