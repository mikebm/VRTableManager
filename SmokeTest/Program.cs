using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    if (!ok)
    {
        failures++;
    }
}

var testTablesRoot = Environment.GetEnvironmentVariable("VRTM_TEST_TABLES_DIR");
if (!string.IsNullOrWhiteSpace(testTablesRoot) && !Directory.Exists(testTablesRoot))
{
    Console.WriteLine($"SKIP  local table checks (directory not found: {testTablesRoot})");
    testTablesRoot = null;
}

// Live checks call GitHub's API, which allows 60 unauthenticated calls an hour per address: they run only with
// VRTM_LIVE=1, and GitHub being unreachable or rate-limited skips them. The parsing they rely on is checked offline.
var live = Environment.GetEnvironmentVariable("VRTM_LIVE") == "1";

// Live checks ask GitHub itself, not the answers the app kept (and never write into the app's cache).
GitHubApi.CacheDir = Path.Combine(Path.GetTempPath(), "vrtm-smoke-github-" + Environment.ProcessId);
GitHubApi.FreshFor = TimeSpan.Zero;
async Task Live(string what, Func<Task> check)
{
    if (!live)
    {
        Console.WriteLine($"SKIP  {what} (live GitHub check; set VRTM_LIVE=1 to run it)");
        return;
    }
    try
    {
        await check();
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
    {
        Console.WriteLine($"SKIP  {what} (GitHub unavailable: {e.Message})");
    }
}

// 1. Catalog. The spreadsheet lives on GitHub Pages: outside a live run (releases), use the copy the app saved,
// and download it only when there's none yet.
var games = live
    ? await VpsCatalog.LoadAsync(forceRefresh: false)
    : VpsCatalog.LoadCached() ?? await VpsCatalog.LoadAsync(forceRefresh: false);
var vrGames = games
    .Where(g => g.TableFiles!.Any(t => VpsCatalog.IsVpx(t) && VpsCatalog.IsVrReady(t)))
    .ToList();
var fpGames = games.Where(g => g.TableFiles!.Any(t => t.TableFormat == "FP")).ToList();
Console.WriteLine(
    $"catalog: {games.Count} games with supported tables, {vrGames.Count} VPX VR-ready, {fpGames.Count} with FP tables"
);
Check(games.Count > 500, "catalog loads");
Check(vrGames.Count > 50, "VR filter finds tables");
var hosts = games
    .SelectMany(g => g.TableFiles!)
    .Where(VpsCatalog.IsVpx)
    .Select(t => t.Urls?.FirstOrDefault()?.Url)
    .OfType<string>()
    .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var x) ? x.Host.Replace("www.", "") : "?")
    .GroupBy(h => h)
    .OrderByDescending(g => g.Count())
    .Take(8);
Console.WriteLine("top VPX hosts: " + string.Join(", ", hosts.Select(h => $"{h.Key}={h.Count()}")));

// 2. Installer with a cabinet-style pack: Tables/x.vpx, VPinMAME/roms/rom.zip, Music/a.mp3, plus a VR variant.
var root = Path.Combine(Path.GetTempPath(), "vrtm-smoke-" + Guid.NewGuid().ToString("N")[..6]);
var src = Path.Combine(root, "src");
Directory.CreateDirectory(Path.Combine(src, "Tables"));
Directory.CreateDirectory(Path.Combine(src, "VPinMAME", "roms"));
Directory.CreateDirectory(Path.Combine(src, "Music", "TestTable"));
File.WriteAllText(Path.Combine(src, "Tables", "Test Table 1.0.vpx"), "desktop");
File.WriteAllText(Path.Combine(src, "Tables", "Test Table VR 1.0.vpx"), "vr");
File.WriteAllText(Path.Combine(src, "Tables", "Test Table.directb2s"), "b2s");
File.WriteAllText(Path.Combine(src, "Music", "TestTable", "theme.mp3"), "mp3");
using (
    var rom = ZipFile.Open(
        Path.Combine(src, "VPinMAME", "roms", "tt_l1.zip"),
        ZipArchiveMode.Create
    )
)
{
    rom.CreateEntry("rom.bin");
}

var pack = Path.Combine(root, "pack.zip");
ZipFile.CreateFromDirectory(src, pack);

var settings = new AppSettings
{
    TablesDir = Path.Combine(root, "tables"),
    VpxDir = Path.Combine(root, "vpx"),
};
var game = new VpsGame
{
    Id = "g1",
    Name = "Test Table",
    Manufacturer = "Williams",
    Year = 1992,
    RomFiles = [new VpsFile { Version = "tt_l1" }],
};
var tf = new VpsTableFile
{
    Id = "t1",
    TableFormat = "VPX",
    Version = "1.0",
    Features = ["VR"],
    Authors = ["Someone"],
};
var inst = await TableInstaller.InstallAsync(
    pack,
    game,
    tf,
    settings,
    s => Console.WriteLine("   " + s),
    CancellationToken.None
);
var folder = Path.Combine(settings.TablesDir, "Test Table (Williams 1992)");
Check(inst.Folder == folder, "table gets its own folder named Name (Manufacturer Year)");
Check(
    Path.GetFileName(inst.TablePath) == "Test Table VR 1.0.vpx",
    "VR build chosen as the main table"
);
Check(
    File.Exists(Path.Combine(folder, "pinmame", "roms", "tt_l1.zip")),
    "ROM moved to pinmame/roms"
);
Check(File.Exists(Path.Combine(folder, "music", "TestTable", "theme.mp3")), "music folder merged");
Check(File.Exists(Path.Combine(folder, "Test Table.directb2s")), "backglass kept");
Check(inst.MissingRoms.Count == 0, "no missing ROMs");

// Store engines (Pinball FX) may add their own entries on this PC; only look at file tables.
var scanned = TableInstaller.Scan(settings).Where(t => t.IsVpx).ToList();
Check(
    scanned.Count == 1 && scanned[0].Manifest.GameId == "g1",
    "scan finds the table via its manifest"
);
TableInstaller.Remove(scanned[0]);
Check(!Directory.Exists(folder), "remove deletes the table folder");

// 2a. Another table file of an installed game gets a folder of its own; reinstalling the same one reuses its folder.
var first = await TableInstaller.InstallAsync(
    pack,
    game,
    tf,
    settings,
    _ => { },
    CancellationToken.None
);
var tf2 = new VpsTableFile
{
    Id = "t2",
    TableFormat = "VPX",
    Version = "2.0",
    Authors = ["Other"],
};
var second = await TableInstaller.InstallAsync(
    pack,
    game,
    tf2,
    settings,
    _ => { },
    CancellationToken.None
);
Check(
    second.Folder == folder + " (2)" && first.Folder == folder,
    "a second table file of the game installs beside the first, not over it"
);
var both = TableInstaller.Scan(settings).Where(t => t.IsVpx).ToList();
Check(
    both.Count == 2
        && both.Any(t => t.Manifest.TableFileId == "t1")
        && both.Any(t => t.Manifest.TableFileId == "t2"),
    "both builds stay listed with their own manifest"
);
var again = await TableInstaller.InstallAsync(
    pack,
    game,
    tf,
    settings,
    _ => { },
    CancellationToken.None
);
Check(again.Folder == folder, "reinstalling the same table file goes back into its folder");
foreach (var t in TableInstaller.Scan(settings).Where(t => t.IsVpx))
{
    TableInstaller.Remove(t);
}

// 2b. roms\ and VPinMAME\nvram\ beside a .vpx at the archive's root end up where PinMAME looks.
var flat = Path.Combine(root, "flat");
Directory.CreateDirectory(Path.Combine(flat, "roms"));
Directory.CreateDirectory(Path.Combine(flat, "VPinMAME", "nvram"));
File.WriteAllText(Path.Combine(flat, "Test Table 1.0.vpx"), "desktop");
File.WriteAllText(Path.Combine(flat, "VPinMAME", "nvram", "tt_l1.nv"), "nv");
using (var rom = ZipFile.Open(Path.Combine(flat, "roms", "tt_l1.zip"), ZipArchiveMode.Create))
{
    rom.CreateEntry("rom.bin");
}

var flatPack = Path.Combine(root, "flat.zip");
ZipFile.CreateFromDirectory(flat, flatPack);
var flatInst = await TableInstaller.InstallAsync(
    flatPack,
    game,
    new VpsTableFile { Id = "t1", TableFormat = "VPX" },
    settings,
    _ => { },
    CancellationToken.None
);
Check(
    File.Exists(Path.Combine(flatInst.Folder, "pinmame", "roms", "tt_l1.zip"))
        && !Directory.Exists(Path.Combine(flatInst.Folder, "roms")),
    "roms\\ beside the .vpx moves to pinmame\\roms"
);
Check(
    File.Exists(Path.Combine(flatInst.Folder, "pinmame", "nvram", "tt_l1.nv"))
        && !Directory.Exists(Path.Combine(flatInst.Folder, "VPinMAME")),
    "VPinMAME\\nvram beside the .vpx moves to pinmame\\nvram"
);
TableInstaller.Remove(flatInst);

// 3. Path-traversal entries are ignored
var evil = Path.Combine(root, "evil.zip");
using (var z = ZipFile.Open(evil, ZipArchiveMode.Create))
{
    z.CreateEntry("../../escaped.txt");
    z.CreateEntry("ok.vpx");
}
TableInstaller.Extract(evil, Path.Combine(root, "x"));
Check(
    !File.Exists(Path.Combine(root, "..", "escaped.txt"))
        && File.Exists(Path.Combine(root, "x", "ok.vpx")),
    "zip-slip entries skipped"
);

// 4. VR ini
VpxSetup.EnsureVrIni(settings);
var ini = File.ReadAllText(VpxSetup.VrIniPath(settings));
Check(ini.Contains("[PlayerVR]") && ini.Contains("AskToTurnOn = 0"), "VR ini enables VR");

// VPX 10.8.1 rejects -Minimized/-ExtMinimized with -Play ("must be used in conjunction with a
// command that uses the Win32 editor"), so the launch line must be just [-Ini x] -Play table.
var vrArgs = Launcher.VpxArgs(@"C:\vpx\VrTableManager-VR.ini", @"C:\t\x.vpx");
Check(
    vrArgs.SequenceEqual(["-Ini", @"C:\vpx\VrTableManager-VR.ini", "-Play", @"C:\t\x.vpx"]),
    "VR launch args: -Ini <vr ini> -Play <table>"
);
Check(
    Launcher.VpxArgs(null, @"C:\t\x.vpx").SequenceEqual(["-Play", @"C:\t\x.vpx"]),
    "desktop launch args: -Play <table>"
);
Check(
    !vrArgs.Any(a => a.Contains("Minimized", StringComparison.OrdinalIgnoreCase)),
    "no editor-only -Minimized/-ExtMinimized flags"
);

// Browser downloader against a local mock table site (login must not be interrupted; one click per step).
Check(
    BrowserDownloader.IsAuthUrl("https://vpuniverse.com/login/")
        && BrowserDownloader.IsAuthUrl("https://www.vpforums.org/index.php?app=core&section=login")
        && BrowserDownloader.IsAuthUrl("https://pinballnirvana.com/forums/sign-in"),
    "recognises login pages"
);
Check(
    !BrowserDownloader.IsAuthUrl("https://vpuniverse.com/files/file/123-authors-edition/"),
    "table pages with 'author' aren't login pages"
);
using (var site = new MockTableSite())
{
    var profile = Path.Combine(root, "browser-profile");
    await using var browser = new BrowserDownloader(profile, headless: true);
    var statuses = new List<string>();
    var got = await browser.DownloadAsync(
        site.FileUrl,
        Path.Combine(root, "dl"),
        ["VR"],
        s =>
        {
            lock (statuses)
            {
                statuses.Add(s);
            }
        },
        CancellationToken.None
    );
    var log = site.Log.ToList();
    Console.WriteLine("   mock site requests: " + string.Join(", ", log));
    var loginAt = log.IndexOf("login-page");
    var postAt = log.IndexOf("login-post");
    Check(
        loginAt >= 0 && postAt > loginAt && !log.Skip(loginAt + 1).Take(postAt - loginAt - 1).Any(),
        "waits on the login page until the user submits (no navigation mid-login)"
    );
    Check(
        site.Count("login-page") == 1 && site.Count("login-post") == 1,
        "login page loaded once, submitted once"
    );
    Check(site.Count("picker") == 1, "opens the file picker once");
    Check(
        site.Count("file-2") == 1 && site.Count("file-1") == 0,
        "requests the VR file exactly once, never the desktop one"
    );
    Check(site.Count("nav-downloads") == 0, "never follows the Downloads menu");
    Check(
        Path.GetFileName(got) == "Test Table VR.zip" && File.Exists(got),
        "saves the downloaded file"
    );
    await browser.DisposeAsync(); // a profile can only be open in one browser at a time

    // A ROM page with every version of the machine's ROM: take them all. A new downloader on the same
    // profile must still be signed in (sign-ins persist between app runs).
    await using var browser2 = new BrowserDownloader(profile, headless: true);
    var roms = await browser2.DownloadAllAsync(
        site.RomPageUrl,
        Path.Combine(root, "dl-roms"),
        _ => { },
        CancellationToken.None
    );
    Check(site.Count("rom-page-signed-out") == 0, "sign-in remembered by the browser profile");
    Check(
        roms.Select(Path.GetFileName)
            .Order()
            .SequenceEqual(["afm_11.zip", "afm_113.zip", "afm_113b.zip"])
            && site.Count("rom-picker") == 1
            && site.Count("rom-afm_113b") == 1,
        "downloads every file on a multi-file ROM page, once each"
    );

    var afm = new InstalledTable(
        new TableManifest { Engine = TableManifest.Vpx, RomNames = ["afm_113b"] },
        Path.Combine(root, "afm", "afm.vpx"),
        Path.Combine(root, "afm")
    );
    var placedAll = RomInstaller.InstallAll(roms, afm, "afm_113b");
    Check(
        placedAll.Count == 3
            && afm.MissingRoms.Count == 0
            && File.Exists(Path.Combine(afm.Folder, "pinmame", "roms", "afm_113.zip")),
        "installs the whole ROM family (parent beside the clone)"
    );

    // Two downloads at once, each in its own tab and folder. Each file takes 4 s to start on the
    // mock site, so running them one after the other would take over 8 s.
    var before2 = site.Count("file-2");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var pair = await Task.WhenAll(
        browser2.DownloadAsync(
            site.FileUrl,
            Path.Combine(root, "dl-a"),
            ["VR"],
            _ => { },
            CancellationToken.None
        ),
        browser2.DownloadAsync(
            site.FileUrl2,
            Path.Combine(root, "dl-b"),
            ["VR"],
            _ => { },
            CancellationToken.None
        )
    );
    sw.Stop();
    Console.WriteLine($"   two parallel downloads took {sw.Elapsed.TotalSeconds:F1} s");
    Check(
        pair[0] != pair[1]
            && File.Exists(pair[0])
            && File.Exists(pair[1])
            && Path.GetDirectoryName(pair[0])!.EndsWith("dl-a")
            && Path.GetDirectoryName(pair[1])!.EndsWith("dl-b"),
        "parallel downloads each land in their own job's folder"
    );
    Check(
        site.Count("file-2") - before2 == 2 && sw.Elapsed < TimeSpan.FromSeconds(7.5),
        "two downloads run at the same time (not one after the other)"
    );

    Check(
        !BrowserDownloader.SameFilePage(
            "https://www.vpforums.org/index.php",
            "https://www.vpforums.org/index.php?app=downloads&showfile=99"
        )
            && BrowserDownloader.SameFilePage(
                "https://vpforums.org/index.php?s=abc123&app=downloads&showfile=99",
                "https://www.vpforums.org/index.php?app=downloads&showfile=99"
            )
            && BrowserDownloader.SameFilePage(
                "https://vpuniverse.com/files/file/721-x/",
                "https://vpuniverse.com/files/file/721-x"
            ),
        "same-page check uses the query (VPForums is all /index.php) but ignores session ids"
    );

    // VPForums (IP.Board 3): once signed in, its Sign Out link contains "section=login". The download
    // must carry on after sign-in instead of waiting for a sign-in that already happened.
    using var vpfLimit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    string? vpfFile = null;
    try
    {
        vpfFile = await browser2.DownloadAsync(
            site.VpfFileUrl,
            Path.Combine(root, "dl-vpf"),
            [],
            _ => { },
            vpfLimit.Token
        );
    }
    catch (OperationCanceledException) { }
    Console.WriteLine(
        "   VPForums-style requests: " + string.Join(", ", site.Log.Where(l => l.StartsWith("vpf")))
    );
    Check(
        site.Count("vpf-login-post") == 1
            && vpfFile != null
            && Path.GetFileName(vpfFile) == "afm_113b.zip",
        "VPForums: the download carries on after signing in"
    );
}

// 5. URL classification
Check(
    BrowserDownloader.IsDirectFileUrl("https://github.com/a/b/releases/download/v1/t.zip"),
    "GitHub asset is direct"
);
Check(
    !BrowserDownloader.IsDirectFileUrl("https://vpuniverse.com/files/file/24896-rise-against/"),
    "VPU page goes through browser"
);

// 6. Latest VPX release (live: GitHub's releases API; the parsing is checked offline below)
await Live(
    "finds the newest BGFX Windows build",
    async () =>
    {
        var vpxReleases = await VpxSetup.FindReleasesAsync(CancellationToken.None);
        var rel = vpxReleases.Latest;
        Console.WriteLine($"latest VPX: {rel?.Tag} {rel?.AssetName} {rel?.Size / 1_048_576} MB");
        Check(rel?.Tag.StartsWith("v10.9") == true, "finds the newest BGFX Windows build");
    }
);
{
    static string Rel(string tag, string name) =>
        $$"""{"draft":false,"name":"{{name}}","tag_name":"{{tag}}","assets":[{"name":"{{(OperatingSystem.IsWindows() ? "VPinballX-Legacy_BGFX-" : "VPinballX-")}}{{tag.TrimStart('v')}}-windows-x64-Release.zip","browser_download_url":"https://x/{{tag}}.zip","size":1}]}""";
    var markedReleases = VpxSetup.ParseReleases(
        $"[{Rel("v10.9.1-5436-a", "DO NOT USE - v10.9.1-5436-a")},{Rel("v10.9.1-3788-b", "DO NOT USE - v10.9.1-3788-b")}]"
    );
    Check(
        markedReleases.Latest?.Tag == "v10.9.1-5436-a"
            && VpxSetup.DescribeUpdate(markedReleases, "v10.9.1-3788-b").HasUpdate,
        "newest VPX release is offered even when marked DO NOT USE"
    );
    Check(
        !VpxSetup.DescribeUpdate(new VpxReleases(null), null).HasUpdate,
        "nothing to install when no BGFX release is available"
    );
    var mixed = VpxSetup.ParseReleases(
        $"[{Rel("v10.9.2-100-c", "DO NOT USE - v10.9.2-100-c")},{Rel("v10.9.1-5436-a", "v10.9.1")}]"
    );
    Check(
        mixed.Latest?.Tag == "v10.9.2-100-c",
        "the newest release is offered even when marked DO NOT USE"
    );
    Check(
        VpxSetup.DescribeUpdate(mixed, "v10.9.1-5436-a").HasUpdate,
        "older install: offers the newest build"
    );
    Check(
        !VpxSetup.DescribeUpdate(mixed, "v10.9.2-100-c").HasUpdate,
        "never offers an older build over a newer install"
    );
    // Nightly builds (GitHub Actions artifacts of VPX's master branch).
    var artifacts =
        $$"""{"artifacts":[{"id":7,"name":"VPinballX-Legacy_GL-10.9.2-6625-ab-windows-x64-Release.zip","size_in_bytes":1,"expired":false},{"id":8,"name":"{{(OperatingSystem.IsWindows() ? "VPinballX-Legacy_BGFX-" : "VPinballX-")}}10.9.2-6625-ab{{(OperatingSystem.IsWindows() ? "-windows-x64-Release.zip" : OperatingSystem.IsMacOS() ? (System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "-macos-arm64-Release.dmg" : "-macos-x64-Release.dmg") : "-linux-x64-Release.tar.gz")}}","size_in_bytes":5,"expired":false}]}""";
    var n = VpxSetup.ParseNightlyArtifacts(artifacts);
    Check(
        n is { Nightly: true, Tag: "v10.9.2-6625-ab", Size: 5 }
            && n.Url == "https://nightly.link/vpinball/vpinball/actions/artifacts/8.zip",
        "nightly: picks the BGFX artifact for this OS and its nightly.link download"
    );
    Check(
        VpxSetup.ParseNightlyArtifacts(
            artifacts.Replace("\"expired\":false}]", "\"expired\":true}]")
        ) == null,
        "nightly: expired artifacts are skipped"
    );
    Check(
        VpxSetup.ParseNightlyArtifacts(
            artifacts.Replace(
                OperatingSystem.IsWindows() ? "VPinballX-Legacy_BGFX-" : "VPinballX-",
                "VPinballX_BGFX-"
            )
        )
            is { Tag: "v10.9.2-6625-ab" },
        "nightly: a 10.9 build under VPX's earlier name is still found"
    );
    Check(
        VpxSetup.ParseNightlyArtifacts(artifacts.Replace("10.9.2", "10.8.1")) == null,
        "nightly: builds older than 10.9 aren't offered"
    );
    var withN = VpxSetup.WithNightly(mixed, n);
    Check(
        withN.Latest == n
            && VpxSetup.DescribeUpdate(withN, "v10.9.2-100-c") is { HasUpdate: true } u
            && u.Text.Contains("(nightly)"),
        "nightly setting: a newer nightly is offered over the newest release"
    );
    Check(
        VpxSetup.WithNightly(mixed, n! with { Tag = "v10.9.1-100-old" }).Latest?.Tag
            == "v10.9.2-100-c",
        "nightly setting: an older nightly never replaces a release"
    );
    Check(
        !VpxSetup.DescribeUpdate(mixed, "v10.9.2-6625-ab").HasUpdate,
        "nightly off: an installed nightly is kept, not downgraded"
    );
}

// 6b. Live nightly lookup (GitHub's API; ParseNightlyRuns/ParseNightlyArtifacts are checked offline)
await Live(
    "finds the newest nightly BGFX build",
    async () =>
    {
        var nightly = await VpxSetup.FindNightlyAsync(CancellationToken.None);
        Console.WriteLine(
            $"newest VPX nightly: {nightly?.Tag} {nightly?.Url} {nightly?.Size / 1_048_576} MB"
        );
        Check(nightly?.Tag.StartsWith("v10.9") == true, "finds the newest nightly BGFX build");
    }
);

// 6a. VR Table Manager's own updates
{
    Check(
        AppUpdater.IsNewer("1.2.0", "1.1.9")
            && AppUpdater.IsNewer("1.2.0", "1.2.0-beta.1")
            && !AppUpdater.IsNewer("1.2.0-beta.1", "1.2.0")
            && !AppUpdater.IsNewer("1.2.0", "1.2.0")
            && !AppUpdater.IsNewer("1.1.0", "1.10.0"),
        "app update: version order (releases above their betas)"
    );
    var appRel = AppUpdater.ParseLatest(
        """
        {"draft":false,"prerelease":false,"tag_name":"v1.3.0","html_url":"https://github.com/x/y/releases/tag/v1.3.0","body":"notes",
         "assets":[{"name":"VrTableManager-1.3.0-win-x64.zip","browser_download_url":"https://x/z.zip","size":5},
                   {"name":"VrTableManager-1.3.0-win-x64.zip.sha256","browser_download_url":"https://x/z.sha256","size":1}]}
        """
    );
    Check(
        appRel is { Version: "1.3.0", Url: "https://x/z.zip", Sha256Url: "https://x/z.sha256" },
        "app update: reads the release zip and its checksum"
    );
    Check(
        AppUpdater.IsDevBuild,
        "app update: a build from the repo is recognised (never self-updates)"
    );
}

// 6b. Copy tables from another VPX install
{
    var other = Path.Combine(root, "other-vpx");
    Directory.CreateDirectory(Path.Combine(other, "Tables", "Folder Table"));
    File.WriteAllText(Path.Combine(other, "Tables", "Folder Table", "Folder Table.vpx"), "");
    File.WriteAllText(Path.Combine(other, "Tables", "Loose Table.vpx"), "");
    File.WriteAllText(Path.Combine(other, "Tables", "Loose Table.directb2s"), "b2s");
    File.WriteAllText(Path.Combine(other, "Tables", "Unrelated.vpx"), "");
    var into = new AppSettings
    {
        TablesDir = Path.Combine(root, "import-into"),
        VpxDir = Path.Combine(root, "no-vpx"),
    };
    Directory.CreateDirectory(Path.Combine(into.TablesDir, "Unrelated"));
    Check(
        TableImport.FindTablesDir(other) == Path.Combine(other, "Tables"),
        "import: finds the Tables folder of a VPX install"
    );
    var imported = TableImport.Import(other, into, _ => { }, CancellationToken.None);
    Check(
        imported.Copied.Count == 2
            && imported.Skipped.SequenceEqual(["Unrelated"])
            && imported.Failed.Count == 0,
        $"import: copies new tables, skips ones already there ({imported.Copied.Count} copied, {imported.Skipped.Count} skipped)"
    );
    Check(
        File.Exists(Path.Combine(into.TablesDir, "Loose Table", "Loose Table.directb2s"))
            && File.Exists(Path.Combine(into.TablesDir, "Folder Table", "vrtm.json")),
        "import: loose table gets its own folder with its backglass"
    );
    Check(
        TableInstaller.Scan(into).Count(t => t.Manifest.GameName is "Loose Table" or "Folder Table")
            == 2,
        "import: copied tables are listed"
    );
}

// 6b1. A VPX 10.8 setup with every table in one folder and PuP packs in PinUPSystem\PUPVideos beside it
{
    var old = Path.Combine(root, "flat-108", "Visual Pinball");
    var oldTables = Path.Combine(old, "Tables");
    var pupVideos = Path.Combine(root, "flat-108", "PinUPSystem", "PUPVideos");
    Directory.CreateDirectory(oldTables);
    Directory.CreateDirectory(Path.Combine(pupVideos, "afm_113b"));
    File.WriteAllText(Path.Combine(pupVideos, "afm_113b", "screens.pup"), "x");
    Directory.CreateDirectory(Path.Combine(pupVideos, "jaws50"));
    File.WriteAllText(Path.Combine(pupVideos, "jaws50", "screens.pup"), "x");
    // A ROM table with no PuP in its script: its pack follows the DMD, named after the ROM.
    File.WriteAllText(
        Path.Combine(oldTables, "AttackFromMars VPW 2.0.vpx"),
        "Const cGameName = \"afm_113b\"\r\nLoadVPM \"01560000\", \"WPC.VBS\", 3.26\r\n"
    );
    File.WriteAllText(
        Path.Combine(oldTables, "Attack from Mars (Bally 1995).directb2s"),
        "afm b2s"
    );
    File.WriteAllText(Path.Combine(oldTables, "Star Wars Episode I.vpx"), "");
    File.WriteAllText(Path.Combine(oldTables, "Star Wars.directb2s"), "sw b2s");
    Directory.CreateDirectory(Path.Combine(old, "VPinMAME", "roms"));
    Directory.CreateDirectory(Path.Combine(old, "VPinMAME", "nvram"));
    File.WriteAllText(Path.Combine(old, "VPinMAME", "roms", "afm_113.zip"), "parent");
    File.WriteAllText(Path.Combine(old, "VPinMAME", "nvram", "afm_113b.nv"), "install's");
    var into = new AppSettings
    {
        TablesDir = Path.Combine(root, "flat-108-into"),
        VpxDir = Path.Combine(root, "no-vpx"),
    };
    var firstImport = TableImport.Import(old, into, _ => { }, CancellationToken.None);
    var afmDir = Path.Combine(into.TablesDir, "AttackFromMars VPW 2.0");
    Check(
        firstImport.Copied.Count == 2
            && File.Exists(Path.Combine(afmDir, PupPacks.FolderName, "afm_113b", "screens.pup"))
            && !Directory.Exists(Path.Combine(afmDir, PupPacks.FolderName, "jaws50")),
        "import 10.8: a ROM table's PuP pack named after its ROM comes from the shared PUPVideos"
    );
    Check(
        File.ReadAllText(Path.Combine(afmDir, "AttackFromMars VPW 2.0.directb2s")) == "afm b2s"
            && !File.Exists(
                Path.Combine(into.TablesDir, "Star Wars Episode I", "Star Wars Episode I.directb2s")
            ),
        "import 10.8: a backglass named differently is matched by name, under the table's name; a near miss isn't"
    );

    // Imported before this: the folder lacks the pack and backglass. Importing again fills them in only.
    Directory.Delete(Path.Combine(afmDir, PupPacks.FolderName), recursive: true);
    File.Delete(Path.Combine(afmDir, "AttackFromMars VPW 2.0.directb2s"));
    File.WriteAllText(Path.Combine(afmDir, "notes.txt"), "mine");
    var nvram = Path.Combine(afmDir, "pinmame", "nvram", "afm_113b.nv");
    var nvramCopied = File.Exists(nvram);
    File.WriteAllText(nvram, "played");
    // PinMAME (not here) would have said the clone needs its parent set.
    var afmManifestPath = Path.Combine(afmDir, "vrtm.json");
    var afmManifest = System.Text.Json.JsonSerializer.Deserialize<TableManifest>(
        File.ReadAllText(afmManifestPath)
    )!;
    afmManifest.RomParents = ["afm_113"];
    File.WriteAllText(afmManifestPath, System.Text.Json.JsonSerializer.Serialize(afmManifest));
    var secondImport = TableImport.Import(old, into, _ => { }, CancellationToken.None);
    Check(
        secondImport.Copied.Count == 0
            && secondImport.Filled.SequenceEqual(["AttackFromMars VPW 2.0"])
            && File.Exists(Path.Combine(afmDir, PupPacks.FolderName, "afm_113b", "screens.pup"))
            && File.Exists(Path.Combine(afmDir, "AttackFromMars VPW 2.0.directb2s"))
            && File.ReadAllText(Path.Combine(afmDir, "pinmame", "roms", "afm_113.zip")) == "parent"
            && nvramCopied
            && File.ReadAllText(nvram) == "played"
            && File.Exists(Path.Combine(afmDir, "notes.txt"))
            && !Directory
                .EnumerateDirectories(
                    afmDir,
                    "*" + TableImport.PartialSuffix,
                    SearchOption.AllDirectories
                )
                .Any(),
        "import 10.8: importing again gives tables copied earlier what they lack, and keeps the rest"
    );
    var third = TableImport.Import(old, into, _ => { }, CancellationToken.None);
    Check(third.Filled.Count == 0, "import 10.8: nothing to add the next time");

    string[] b2s =
    [
        "Attack from Mars (Bally 1995).directb2s",
        "Medieval Madness (Williams 1997).directb2s",
        "Medieval Madness Remake.directb2s",
        "Star Wars.directb2s",
        "afm_113b.directb2s",
        "The Addams Family (Bally 1992).directb2s",
    ];
    Check(
        TableImport.OtherNamedBackglass("Some Table.vpx", b2s, "afm_113b") == "afm_113b.directb2s"
            && TableImport.OtherNamedBackglass("Addams_Family_VPW_v2.1.vpx", b2s, null)
                == "The Addams Family (Bally 1992).directb2s"
            && TableImport.OtherNamedBackglass("Medieval Madness DarthVito.vpx", b2s, null) == null
            && TableImport.OtherNamedBackglass("Attack From Mars Chrome Edition.vpx", b2s, null)
                == "Attack from Mars (Bally 1995).directb2s"
            && TableImport.OtherNamedBackglass("Star Wars Trilogy.vpx", b2s, null) == null,
        "import backglass match: by ROM, by the same words, by all of a longer name; not by two words"
    );
    Check(
        TableImport.OtherNamedBackglass(
            "Terminator 3 (Stern 2003).vpx",
            ["Terminator 2 (Williams 1991).directb2s"],
            null
        ) == null
            && TableImport.OtherNamedBackglass(
                "Terminator 2 VPW 1.1.vpx",
                ["Terminator 2 (Williams 1991).directb2s"],
                null
            ) == "Terminator 2 (Williams 1991).directb2s"
            && TableImport.OtherNamedBackglass(
                "Medieval Madness.vpx",
                ["Medieval Madness (Williams 1997).directb2s", "Medieval Madness VR.directb2s"],
                null
            ) == null,
        "import backglass match: a sequel's number counts, a version doesn't; two that fit equally, no guess"
    );
}

// 6b2. Shared Music folder of another install: what a table plays is picked out by the script's string literals
{
    var shared = Path.Combine(root, "shared-music");
    Directory.CreateDirectory(Path.Combine(shared, "Other"));
    foreach (var f in new[] { "tna1.mp3", "tna10.mp3", "unrelated.mp3", "Other\\song.ogg" })
    {
        File.WriteAllText(Path.Combine(shared, f), "x");
    }
    var tableDir = Path.Combine(root, "music-table");
    Directory.CreateDirectory(tableDir);
    var (n, uses) = SharedMusic.Copy(
        "dim MusicSubDirectory : MusicSubDirectory = \"TNA\\\"\r\nm_main = MusicSubDirectory & \"TNA\" & songnro & \".mp3\"\r\n'x = \"unrelated.mp3\"\r\n",
        [shared],
        tableDir
    );
    Check(
        n == 2
            && uses
            && File.Exists(Path.Combine(tableDir, "music", "tna1.mp3"))
            && File.Exists(Path.Combine(tableDir, "music", "tna10.mp3"))
            && !File.Exists(Path.Combine(tableDir, "music", "unrelated.mp3")),
        "import music: run-time built names are matched by their literal prefix, other tracks left"
    );
    var (n2, _) = SharedMusic.Copy("PlayMusic \"Other\\song.ogg\"", [shared], tableDir);
    Check(
        n2 == 1 && File.Exists(Path.Combine(tableDir, "music", "Other", "song.ogg")),
        "import music: a subfolder the script names is copied"
    );
}

// 6c. A release's lobby (no shared library source next to it) is never rebuilt
{
    var relLobby = Path.Combine(root, "release", "VrLobby");
    var dll = Path.Combine(relLobby, ".godot", "mono", "temp", "bin", "Debug", "VrLobby.dll");
    Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
    File.WriteAllText(dll, "");
    File.WriteAllText(Path.Combine(relLobby, "Main.cs.uid"), "uid://x"); // written by Godot's first-run import, after the build
    File.SetLastWriteTimeUtc(dll, DateTime.UtcNow.AddHours(-1));
    Check(!LobbyRunner.NeedsBuild(relLobby), "release lobby: prebuilt code is used, not rebuilt");

    // An exported lobby (VrLobby.exe with its .pck) next to the app is run as it is.
    var app = Path.Combine(root, "exported-app");
    var exe = Path.Combine(app, "VrLobby", LobbyRunner.ExportedExe);
    Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
    File.WriteAllText(exe, "");
    Check(LobbyRunner.FindExported(app) == null, "exported lobby: not without its .pck");
    File.WriteAllText(Path.Combine(app, "VrLobby", "VrLobby.pck"), "");
    Check(LobbyRunner.FindExported(app) == exe, "exported lobby: found next to the app");
    // Since 0.12 in VrLobby\bin, on the app's .NET; an install updated from an older release keeps the old copy too.
    var binExe = Path.Combine(app, "VrLobby", "bin", LobbyRunner.ExportedExe);
    Directory.CreateDirectory(Path.GetDirectoryName(binExe)!);
    File.WriteAllText(binExe, "");
    File.WriteAllText(Path.ChangeExtension(binExe, ".pck"), "");
    Check(
        LobbyRunner.FindExported(app) == binExe,
        "exported lobby: VrLobby\\bin is preferred to an older release's VrLobby"
    );
    Check(
        LobbyDotnet.IsExported(exe)
            && !LobbyDotnet.IsExported(Path.Combine(app, "Godot_v4_mono_win64.exe")),
        "exported lobby: returned to without the app's .NET; the editor still gets it"
    );

    // An install updated from before 0.12: the old lobby goes once the new one is there, and nothing else does.
    string OldInstall(string name, bool withNew)
    {
        var dir = Path.Combine(root, name);
        var lobby = Path.Combine(dir, "VrLobby");
        foreach (var d in new[] { "data_VrLobby_windows_x86_64", Path.Combine("dof", "x64") })
        {
            Directory.CreateDirectory(Path.Combine(lobby, d));
        }
        File.WriteAllText(Path.Combine(lobby, "data_VrLobby_windows_x86_64", "coreclr.dll"), "");
        File.WriteAllText(Path.Combine(lobby, "dof", "x64", "DofBridge.exe"), "");
        foreach (
            var f in new[] { "VrLobby.exe", "VrLobby.console.exe", "VrLobby.pck", "notes.txt" }
        )
        {
            File.WriteAllText(Path.Combine(lobby, f), "");
        }
        if (withNew)
        {
            Directory.CreateDirectory(Path.Combine(lobby, "bin", "dof", "x64"));
            foreach (
                var f in new[]
                {
                    "VrLobby.exe",
                    "VrLobby.pck",
                    Path.Combine("dof", "x64", "DofBridge.exe"),
                }
            )
            {
                File.WriteAllText(Path.Combine(lobby, "bin", f), "");
            }
        }
        return dir;
    }

    var onlyOld = OldInstall("old-only", withNew: false);
    Check(
        LobbyRunner.RemoveOldExport(onlyOld).Count == 0
            && File.Exists(Path.Combine(onlyOld, "VrLobby", "VrLobby.exe")),
        "old lobby: kept while there's no new one in VrLobby\\bin"
    );

    var updated = OldInstall("updated", withNew: true);
    var gone = LobbyRunner.RemoveOldExport(updated);
    var updLobby = Path.Combine(updated, "VrLobby");
    Check(
        gone.Count == 5
            && !File.Exists(Path.Combine(updLobby, "VrLobby.exe"))
            && !File.Exists(Path.Combine(updLobby, "VrLobby.console.exe"))
            && !File.Exists(Path.Combine(updLobby, "VrLobby.pck"))
            && !Directory.Exists(Path.Combine(updLobby, "data_VrLobby_windows_x86_64"))
            && !Directory.Exists(Path.Combine(updLobby, "dof"))
            && File.Exists(Path.Combine(updLobby, "notes.txt"))
            && File.Exists(Path.Combine(updLobby, "bin", "VrLobby.exe"))
            && File.Exists(Path.Combine(updLobby, "bin", "dof", "x64", "DofBridge.exe")),
        "old lobby: removed after an update, the new one and other files kept"
    );
    Check(
        LobbyRunner.RemoveOldExport(updated).Count == 0,
        "old lobby: nothing to do the next time"
    );

    var running = OldInstall("running", withNew: true);
    using (
        new FileStream(
            Path.Combine(running, "VrLobby", "VrLobby.exe"),
            FileMode.Open,
            FileAccess.Read,
            FileShare.None
        )
    )
    {
        Check(
            LobbyRunner.RemoveOldExport(running).Count == 0
                && File.Exists(Path.Combine(running, "VrLobby", "VrLobby.pck"))
                && Directory.Exists(
                    Path.Combine(running, "VrLobby", "data_VrLobby_windows_x86_64")
                ),
            "old lobby: left alone while its exe is in use (that lobby running)"
        );
    }
    Check(LobbyRunner.RemoveOldExport(running).Count == 5, "old lobby: removed on a later start");
}
Console.WriteLine(VpxSetup.DescribeOpenXrRuntime());

// 7. Pinball FX + UEVR engine
var vdf =
    "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\SteamLibrary\"\n\t}\n}";
var libs = PfxSetup.ParseLibraryFolders(vdf);
Check(
    libs.SequenceEqual([@"C:\Program Files (x86)\Steam", @"D:\SteamLibrary"]),
    "parses Steam libraryfolders.vdf"
);
Check(
    PfxSetup.ParseInstallDir(
        "\"AppState\"\n{\n\t\"appid\"\t\t\"2328760\"\n\t\"installdir\"\t\t\"Pinball FX\"\n}"
    ) == "Pinball FX",
    "parses appmanifest installdir"
);
var epic = PfxSetup.ParseEpicManifest(
    """{"DisplayName":"Pinball FX","InstallLocation":"E:\\Epic\\PinballFX","CatalogNamespace":"ns","CatalogItemId":"item","AppName":"app"}"""
);
Check(
    epic?.LaunchUri == "com.epicgames.launcher://apps/ns%3Aitem%3Aapp?action=launch&silent=true"
        && epic.InstallDir == @"E:\Epic\PinballFX",
    "parses Epic manifest"
);
Check(
    PfxSetup.ParseEpicManifest("""{"DisplayName":"Pinball FX3","InstallLocation":"x"}""") == null,
    "ignores Pinball FX3 (not Unreal)"
);
var pfx = Engines.For(TableManifest.PinballFx);
Check(pfx is PinballFxUevrEngine && !pfx.ManagesFiles, "PFX engine registered and store-owned");
var fake = new InstalledTable(
    new TableManifest { Engine = TableManifest.PinballFx, GameName = "Pinball FX" },
    root,
    root
);
try
{
    TableInstaller.Remove(fake);
    Check(false, "refuses to remove store games");
}
catch (InvalidOperationException)
{
    Check(Directory.Exists(root), "refuses to remove store games");
}
var detected = PfxSetup.Detect();
Console.WriteLine(
    $"this PC: Pinball FX {(detected == null ? "not found" : $"{detected.Store} at {detected.InstallDir}")}; UEVR {(PfxSetup.AutoDetectUevr() ?? "not found")}; profile {(PfxSetup.HasProfile ? "present" : "absent")}"
);

// 8. VR lobby: library, A–Z navigation, filters, saved state (shared Core code the Godot lobby uses)
var fx = LobbyFixture.Create(Path.Combine(root, "lobby"));
var lobbySettings = AppSettings.LoadFrom(fx.Settings);

// Store games (Pinball FX / Pinball M) installed on this PC show up too; leave them out of the fixture counts.
var lib = LobbyLibrary.Load(lobbySettings).Where(t => ZenGames.For(t.Engine) == null).ToList();
Check(lib.Count == 103, $"lobby library: 100 VPX + hand-installed + 2 FP ({lib.Count})");
var mmT = lib.Single(t => t.Id == fx.MedievalMadness);
Check(mmT.Subtitle == "Visual Pinball X  ·  Williams 1997  ·  v2.1", "subtitle: " + mmT.Subtitle);
Check(
    mmT.MissingRoms.SequenceEqual(["mm_109c"]) && mmT.ImgUrl == LobbyFixture.ArtUrl,
    "missing ROM and artwork from the manifest"
);
Check(
    lib.Any(t => t.Title == "Attack From Mars Hand" && t.Engine == TableManifest.Vpx)
        && lib.Count(t => t.Badge == "FP") == 2,
    "hand-installed table uses its folder name; FP tables badged"
);
Check(
    LobbyNav.LetterOf("The Getaway") == "G"
        && LobbyNav.LetterOf("24") == "#"
        && LobbyNav.LetterOf("x-men") == "X",
    "letters: 'The' skipped, digits under #, case-insensitive"
);

var lobbyState = LobbyState.Load(Path.Combine(root, "lobby-state.json"));
var all = LobbyNav.Apply(lib, "All", lobbyState);
Check(all.Groups.Count == 27 && all.Groups[13].Label == "M", "A–Z rail has # + 26 letters");
var mIdx = all.Groups[13].Index;
Check(all.List[mIdx].Title == "Mars Attacks", "M group starts at Mars Attacks");
int at = 0,
    hops = 0;
while (LobbyNav.GroupAt(all.Groups, at) != 13 && hops < 30)
{
    at = LobbyNav.Jump(all.Groups, at, 1);
    hops++;
}
Check(at == mIdx && hops <= 13, $"reach M in {hops} jumps instead of {mIdx} single steps");
Check(LobbyNav.Jump(all.Groups, mIdx + 2, -1) == mIdx, "up inside a group goes to its first table");
Check(
    LobbyNav.GroupAt(all.Groups, LobbyNav.Jump(all.Groups, mIdx, -1)) == 12,
    "up at a group start goes to the previous letter"
);
{
    var lastStart = all.Groups.Last(g => g.Index != -1).Index;
    var firstStart = all.Groups.First(g => g.Index != -1).Index;
    Check(
        LobbyNav.JumpWrap(all.Groups, all.List.Count - 1, 1) == firstStart,
        "down from the last letter wraps round to the first table"
    );
    Check(
        LobbyNav.JumpWrap(all.Groups, firstStart, -1) == lastStart,
        "up from the first letter wraps round to the last letter's start"
    );
    Check(
        LobbyNav.JumpWrap(all.Groups, mIdx, 1) == LobbyNav.Jump(all.Groups, mIdx, 1),
        "away from the ends, the wrapping jump is the plain jump"
    );
}
Check(
    LobbyNav.GroupForKey(all.Groups, 'm') == 13 && LobbyNav.GroupForKey(all.Groups, '2') == 0,
    "typed keys map to letters, digits to #"
);
var letterRuns = all
    .List.Select(t => LobbyNav.Letters.IndexOf(LobbyNav.LetterOf(t.Title)))
    .ToList();
Check(
    letterRuns.Zip(letterRuns.Skip(1)).All(p => p.First <= p.Second)
        && all.List.FindIndex(t => t.Title == "The Getaway")
            < all.List.FindIndex(t => t.Title == "Gorgar"),
    "every rail letter is one contiguous run (\"The Getaway\" sorts under G, digits first)"
);

// Cabinet art for the VR lobby: backglass from VPS, playfield from the table image, attract sound from the table folder
VpsGame G(string id, string? img, params string?[] b2s) =>
    new()
    {
        Id = id,
        ImgUrl = img,
        B2sFiles = b2s.Select(u => new VpsFile { ImgUrl = u }).ToList(),
    };
Check(
    LobbyArt.BackglassUrl(G("a", "game.webp", null, "", "b2s1.webp", "b2s2.webp")) == "b2s1.webp"
        && LobbyArt.BackglassUrl(G("b", "game.webp")) == "game.webp"
        && LobbyArt.BackglassUrl(G("c", null)) == null,
    "backglass: first backglass picture, else the game's image, else none"
);
var fullDmd = G("d", null, "photo.webp", "clean.webp");
fullDmd.B2sFiles![0].Features = ["FullDMD"];
var onlyFullDmd = G("e", null, "photo.webp");
onlyFullDmd.B2sFiles![0].Features = ["FullDMD"];
Check(
    LobbyArt.BackglassUrl(fullDmd) == "clean.webp"
        && LobbyArt.BackglassUrl(onlyFullDmd) == "photo.webp",
    "backglass: a listing not marked FullDMD comes first (those are mostly photos of a backbox)"
);
var bgIndex = LobbyArt.BackglassIndex([
    G("x", null, "bx.webp"),
    G("y", null),
    G("x", null, "dup.webp"),
]);
Check(
    bgIndex.Count == 1 && bgIndex["x"] == "bx.webp",
    "backglass index skips games with no picture and duplicate ids"
);
var store = new LobbyTable(
    "pfx",
    TableManifest.PinballFx,
    "Pinball FX",
    "",
    "Zen",
    0,
    "header.jpg",
    [],
    new InstalledTable(new TableManifest { Engine = TableManifest.PinballFx }, root, root)
);
Check(
    LobbyArt.PlayfieldUrl(store) == null
        && LobbyArt.BackglassFor(store, bgIndex) == "header.jpg"
        && LobbyArt.PlayfieldUrl(mmT) == LobbyFixture.ArtUrl
        && LobbyArt.BackglassFor(mmT, bgIndex) == null,
    "store games' landscape header goes on the backglass; VPX table image on the playfield"
);
var mmFolder = Path.GetDirectoryName(fx.MedievalMadness)!;
Check(LobbyArt.AttractSound(mmT) == null, "no sound file: no attract sound");
Directory.CreateDirectory(Path.Combine(mmFolder, "music"));
File.WriteAllBytes(Path.Combine(mmFolder, "music", "track01.ogg"), [1, 2, 3]);
File.WriteAllBytes(Path.Combine(mmFolder, "music", "Attract Loop.mp3"), [1, 2, 3]);
Check(
    Path.GetFileName(LobbyArt.AttractSound(mmT)) == "Attract Loop.mp3",
    "attract sound prefers names like \"attract\""
);
Check(
    LobbyArt.AttractSound(lib.First(t => t.Badge == "FP")) == null,
    "no attract sound for Future Pinball (shared Tables folder)"
);
Check(
    VpsCatalog.LoadCached(Path.Combine(root, "missing.json")) == null,
    "no cached catalog: no backglass index, no network"
);

// Full-resolution playfield straight out of a .vpx (a synthetic one, so this doesn't depend on installed tables)
byte[] Rec(string tag, byte[] data) =>
    [
        .. BitConverter.GetBytes(4 + data.Length),
        .. System.Text.Encoding.ASCII.GetBytes(tag),
        .. data,
    ];
byte[] Str(string s) =>
    [.. BitConverter.GetBytes(s.Length), .. System.Text.Encoding.Latin1.GetBytes(s)];
byte[] I32(int v) => BitConverter.GetBytes(v);
byte[] ImageStream(string name, int w, int h, byte[] pic) =>
    [
        .. Rec("NAME", Str(name)),
        .. Rec("WDTH", I32(w)),
        .. Rec("HGHT", I32(h)),
        .. Rec("JPEG", []),
        .. Rec("NAME", Str(name)),
        .. Rec("SIZE", I32(pic.Length)),
        .. Rec("DATA", pic),
        .. Rec("ENDB", []),
        .. Rec("ENDB", []),
    ];
byte[] fakePng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
var fakeVpx = Path.Combine(root, "fake table.vpx");
using (var cfb = OpenMcdf.RootStorage.Create(fakeVpx))
{
    var gs = cfb.CreateStorage("GameStg");
    void Put(string name, byte[] bytes)
    {
        using var s = gs.CreateStream(name);
        s.Write(bytes, 0, bytes.Length);
    }
    Put("GameData", [.. Rec("LEFT", I32(0)), .. Rec("IMAG", Str("ball")), .. Rec("TOPX", I32(0))]); // names a ball texture, like some tables
    Put("Image0", ImageStream("ball", 128, 128, [9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9]));
    Put("Image1", ImageStream("Playfield_4K", 2048, 4096, fakePng));
    Put("Image2", ImageStream("LightOverlay", 3000, 6000, [7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7]));
}
var fakeImages = VpxImages.ListImages(fakeVpx);
Check(
    VpxImages.PlayfieldImageName(fakeVpx) == "ball"
        && fakeImages.Count == 3
        && fakeImages[1] is { Name: "Playfield_4K", Width: 2048, Height: 4096 },
    "reads the table's playfield name and every image's name and size from a .vpx"
);
Check(
    VpxImages.ExtractPlayfield(fakeVpx)?.SequenceEqual(fakePng) == true,
    "named playfield isn't playfield-shaped: picks the playfield-named portrait image (not a bigger light overlay)"
);
var artCache = Path.Combine(root, "img-cache");
var cachedPf = VpxImages.CachedPlayfield(fakeVpx, artCache);
Check(
    cachedPf != null
        && File.ReadAllBytes(cachedPf).SequenceEqual(fakePng)
        && VpxImages.CachedPlayfield(fakeVpx, artCache) == cachedPf,
    "extracted once into the image cache, then reused"
);
File.WriteAllText(Path.Combine(root, "not a table.vpx"), "this is not a compound file");
Check(
    VpxImages.CachedPlayfield(Path.Combine(root, "not a table.vpx"), artCache) == null,
    "a damaged .vpx falls back quietly (no crash)"
);
Check(
    LobbyArt.PlayfieldSource(mmT) == LobbyArt.VpxScheme + fx.MedievalMadness,
    "VPX tables take their playfield from the table file first"
);

// A table's own VR cabinet: a synthetic .vpx with two cabinet parts (raw and zlib-compressed meshes),
// a playfield bolt and a VR-room floor that must be left out, and a 10.8-style nested material.
byte[] F32(params float[] v) => v.SelectMany(BitConverter.GetBytes).ToArray();
byte[] WStr(string s) =>
    [.. BitConverter.GetBytes(s.Length), .. System.Text.Encoding.Unicode.GetBytes(s)];
byte[] Zip(byte[] raw)
{
    using var ms = new MemoryStream();
    using (
        var z = new System.IO.Compression.ZLibStream(
            ms,
            System.IO.Compression.CompressionLevel.Optimal
        )
    )
    {
        z.Write(raw);
    }

    return ms.ToArray();
}
byte[] Prim(
    string name,
    float[] verts8,
    ushort[] idx,
    bool compress,
    float[] pos,
    float[] size,
    float rotZ = 0,
    float traX = 0,
    string? mat = null,
    string? image = null
)
{
    var vb = F32(verts8);
    var ib = idx.SelectMany(BitConverter.GetBytes).ToArray();
    var recs = new List<byte>(BitConverter.GetBytes(19)); // item type: primitive
    recs.AddRange(Rec("VPOS", F32(pos[0], pos[1], pos[2], 0)));
    recs.AddRange(Rec("VSIZ", F32(size[0], size[1], size[2], 0)));
    recs.AddRange(Rec("RTV2", F32(rotZ)));
    recs.AddRange(Rec("RTV3", F32(traX)));
    recs.AddRange(Rec("NAME", WStr(name)));
    if (mat != null)
    {
        recs.AddRange(Rec("MATR", Str(mat)));
    }
    if (image != null)
    {
        recs.AddRange(Rec("IMAG", Str(image)));
    }

    recs.AddRange(Rec("U3DM", I32(1)));
    recs.AddRange(Rec("M3VN", I32(verts8.Length / 8)));
    if (compress)
    {
        var z = Zip(vb);
        recs.AddRange(Rec("M3CY", I32(z.Length)));
        recs.AddRange(Rec("M3CX", z));
    }
    else
    {
        recs.AddRange(Rec("M3DX", vb));
    }

    recs.AddRange(Rec("M3FN", I32(idx.Length)));
    if (compress)
    {
        var z = Zip(ib);
        recs.AddRange(Rec("M3CJ", I32(z.Length)));
        recs.AddRange(Rec("M3CI", z));
    }
    else
    {
        recs.AddRange(Rec("M3DI", ib));
    }

    recs.AddRange(Rec("ENDB", []));
    return [.. recs];
}

// x,y,z, nx,ny,nz, u,v
float[] tri = [0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 1, 1, 0, 0, 1, 0, 0, 0, 1, 0, 1];
var cabVpx = Path.Combine(root, "cabinet table.vpx");
using (var cfb = OpenMcdf.RootStorage.Create(cabVpx))
{
    var gs = cfb.CreateStorage("GameStg");
    void Put(string name, byte[] bytes)
    {
        using var s = gs.CreateStream(name);
        s.Write(bytes, 0, bytes.Length);
    }
    byte[] chrome =
    [
        .. Rec("TYPE", I32(1)),
        .. Rec("NAME", Str("Chrome")),
        .. Rec("ROUG", F32(0.9f)),
        .. Rec("BASE", I32(0x00C8D2DC)),
        .. Rec("ENDB", []),
    ];
    Put(
        "GameData",
        [
            .. Rec("LEFT", F32(0)),
            .. Rec("TOPX", F32(0)),
            .. Rec("RGHT", F32(952)),
            .. Rec("BOTM", F32(2162)),
            .. Rec("MATR", chrome),
        ]
    );
    // Body: scaled ×2, translated 10 along x, then turned 90° about z, then placed at (100, 200, 0).
    Put(
        "GameItem0",
        Prim(
            "PinCab_Cabinet",
            tri,
            [0, 1, 2],
            compress: false,
            pos: [100, 200, 0],
            size: [2, 2, 2],
            rotZ: 90,
            traX: 10,
            mat: "Chrome"
        )
    );
    Put(
        "GameItem1",
        Prim(
            "PinCab_Legs",
            tri,
            [0, 1, 2],
            compress: true,
            pos: [100, 200, -1000],
            size: [100, 100, 100]
        )
    );
    Put(
        "GameItem2",
        Prim("Bolt12", tri, [0, 1, 2], compress: false, pos: [400, 900, 10], size: [5, 5, 5])
    );
    Put(
        "GameItem3",
        Prim(
            "VR_Room_Floor",
            tri,
            [0, 1, 2],
            compress: false,
            pos: [100, 200, -1100],
            size: [300, 300, 1]
        )
    );
    Put(
        "GameItem4",
        Prim(
            "PinCab_Glass",
            tri,
            [0, 1, 2],
            compress: false,
            pos: [100, 200, 50],
            size: [50, 50, 1]
        )
    );
    Put(
        "GameItem5",
        Prim(
            "PinCab_Backglass",
            tri,
            [0, 1, 2],
            compress: false,
            pos: [100, -100, 300],
            size: [50, 50, 1]
        )
    );
}
var cab = VpxCabinet.Load(cabVpx, frontZ: 0.7f);
Check(
    cab != null
        && cab.Parts.Select(p => p.Name)
            .OrderBy(n => n)
            .SequenceEqual(["PinCab_Backglass", "PinCab_Cabinet", "PinCab_Legs"]),
    "VR cabinet: cabinet parts read (raw and compressed meshes); playfield bolt, playfield glass and room floor left out, backglass kept: "
        + string.Join(", ", cab?.Parts.Select(p => p.Name) ?? [])
);
if (cab != null)
{
    var body = cab.Parts.Single(p => p.Name == "PinCab_Cabinet");
    System.Numerics.Vector3 V(int i) =>
        new(body.Positions[i * 3], body.Positions[i * 3 + 1], body.Positions[i * 3 + 2]);
    var s = VpxCabinet.VpuToMetres;
    // VPX: (1,0,0)·2 + (10,0,0) → rotate 90° → (0,12) vs (0,10): +2 along VPX y = towards the player = lobby +z.
    var e1 = V(1) - V(0);
    var e2 = V(2) - V(0);
    Check(
        Math.Abs(e1.X) < 1e-5
            && Math.Abs(e1.Y) < 1e-5
            && Math.Abs(e1.Z - 2 * s) < 1e-5
            && Math.Abs(e2.X + 2 * s) < 1e-5
            && Math.Abs(e2.Z) < 1e-5,
        $"VPX transform order (scale → translate → rotate → position) and axis mapping: e1={e1}, e2={e2}"
    );
    Check(body.Indices.SequenceEqual([0, 1, 2]), "triangle order kept as VPX has it");
    Check(Math.Abs(body.Normals[1] - 1) < 1e-5, "normals follow the axes (VPX up → lobby up)");
    Check(
        body.Material is { Name: "Chrome", IsMetal: true } m
            && Math.Abs(m.Roughness - 0.9f) < 1e-6
            && m.Rgb.R > 0.85f
            && m.Rgb.B < 0.8f,
        "10.8-style nested material read (metal, roughness, colour 0x00BBGGRR)"
    );
    Check(
        Math.Abs(cab.Min.Y) < 1e-5
            && Math.Abs(cab.Max.Z - 0.7f) < 1e-5
            && Math.Abs(cab.Min.X + cab.Max.X) < 1e-5,
        "cabinet anchored: floor at 0, front edge at 0.7 m, centred across"
    );
}
File.WriteAllText(Path.Combine(root, "desktop only.vpx"), "not a compound file");

// Leveling: back legs touch at z = -0.7, front legs 15 cm up at z = 0.6 → tipped by atan(0.15 / 1.3).
{
    float[] legs = [0, 0, -0.7f, 0, 0.15f, 0.6f, 0, 1.0f, 0];
    var tilt = VpxCabinet.LevelingTilt([legs]);
    Check(
        MathF.Abs(tilt - MathF.Atan2(0.15f, 1.3f)) < 1e-4f,
        "leveling tilt from the lowest front and back points"
    );
    Check(
        VpxCabinet.LevelingTilt([
            [0, 0, -0.7f, 0, 0, 0.6f],
        ]) == 0
            && VpxCabinet.LevelingTilt([
                [0, 0, -0.7f, 0, 0.6f, 0.6f],
            ]) == 0,
        "no tilt for a level cabinet, nor an implausible one (no front legs)"
    );
}
Check(
    VpxCabinet.Load(Path.Combine(root, "desktop only.vpx")) == null
        && VpxCabinet.Load(fakeVpx) == null,
    "no VR cabinet (or a damaged file): null, so the lobby keeps its generic cabinet"
);
Check(
    VpxCabinet.LooksLikeCabinetPart("TAFCabLeft")
        && VpxCabinet.LooksLikeCabinetPart("TAFCabFront1")
        && VpxCabinet.LooksLikeCabinetPart("PinCab_Rails")
        && !VpxCabinet.LooksLikeCabinetPart("ZipCable")
        && !VpxCabinet.LooksLikeCabinetPart("Vocabulary")
        && !VpxCabinet.LooksLikeCabinetPart("TAFcabLeft"), // camel-case means a capital C
    "cabinet parts: camel-case Cab panels (AC/DC's TAFCabLeft) count, words that merely contain cab don't"
);

// Parts the script hides in VR, and side walls of a few big triangles.
var vrHideVpx = Path.Combine(root, "vr hide table.vpx");
using (var cfb = OpenMcdf.RootStorage.Create(vrHideVpx))
{
    var gs = cfb.CreateStorage("GameStg");
    void Put(string name, byte[] bytes)
    {
        using var s = gs.CreateStream(name);
        s.Write(bytes, 0, bytes.Length);
    }
    var code = System.Text.Encoding.Latin1.GetBytes(
        string.Join(
            "\r\n",
            "Sub Options",
            "  If RenderingMode = 2 or VRTest Then BM_Rails.visible = 0",
            "  If RenderingMode = 2 Then",
            "    BM_Rails_DT.visible = 0",
            "    If NoLegs Then",
            "      PinCab_Legs.visible = 0",
            "    End If",
            "  Else",
            "    PinCab_Cabinet.visible = 0",
            "  End If",
            "End Sub"
        )
    );
    Put(
        "GameData",
        [
            .. Rec("LEFT", F32(0)),
            .. Rec("TOPX", F32(0)),
            .. Rec("RGHT", F32(952)),
            .. Rec("BOTM", F32(2162)),
            .. Rec("CODE", []),
            .. I32(code.Length),
            .. code,
        ]
    );
    var item = 0;
    foreach (var name in new[] { "PinCab_Cabinet", "PinCab_Legs", "BM_Rails", "BM_Rails_DT" })
    {
        Put(
            $"GameItem{item++}",
            Prim(
                name,
                tri,
                [0, 1, 2],
                compress: false,
                pos: [100, 200, -200 * item],
                size: [50, 50, 50]
            )
        );
    }
    // A tapered side wall the length of the playfield (tall at the back, low at the front), and a post.
    float[] wall =
    [
        .. new float[] { 0, 0, 0, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 0, 397, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 2110, 20, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 2110, 0, 1, 0, 0, 0, 0 },
    ];
    Put(
        $"GameItem{item++}",
        Prim(
            "Primitive111",
            wall,
            [0, 1, 2, 0, 2, 3],
            compress: false,
            pos: [0, 0, 0],
            size: [1, 1, 1],
            image: "railleft"
        )
    );
    Put(
        $"GameItem{item}",
        Prim(
            "Post",
            tri,
            [0, 1, 2],
            compress: false,
            pos: [400, 900, 20],
            size: [20, 20, 20],
            image: "post"
        )
    );
}
var vrHidden = VpxCabinet.Load(vrHideVpx)?.Parts.Select(p => p.Name).Order().ToList() ?? [];
Check(
    vrHidden.SequenceEqual(["PinCab_Cabinet", "PinCab_Legs"]),
    "parts the script hides in VR are left out (not the Else branch's, or an option's): "
        + string.Join(", ", vrHidden)
);
var wallToys = VpxCabinet.Toys(vrHideVpx, int.MaxValue)?.Parts.Select(p => p.Name).ToList() ?? [];
Check(
    wallToys.Contains("Post") && !wallToys.Contains("Primitive111"),
    "3D toys: a tapered side wall of two triangles isn't a toy: " + string.Join(", ", wallToys)
);

// A VR cabinet whose rails are hidden until an option shows them, and a baked mesh with a side wall in it.
var railVpx = Path.Combine(root, "hidden rails table.vpx");
using (var cfb = OpenMcdf.RootStorage.Create(railVpx))
{
    var gs = cfb.CreateStorage("GameStg");
    void Put(string name, byte[] bytes)
    {
        using var s = gs.CreateStream(name);
        s.Write(bytes, 0, bytes.Length);
    }
    Put(
        "GameData",
        [
            .. Rec("LEFT", F32(0)),
            .. Rec("TOPX", F32(0)),
            .. Rec("RGHT", F32(952)),
            .. Rec("BOTM", F32(2162)),
        ]
    );
    Put(
        "GameItem0",
        Prim(
            "PinCab_Cabinet",
            tri,
            [0, 1, 2],
            compress: false,
            pos: [100, 200, 0],
            size: [50, 50, 50]
        )
    );
    byte[] rails = Prim(
        "PinCab_Rails",
        tri,
        [0, 1, 2],
        compress: false,
        pos: [100, 200, -200],
        size: [50, 50, 50]
    );
    // Hidden in the file, and outside the VR collection.
    Put(
        "GameItem1",
        [.. rails[..^Rec("ENDB", []).Length], .. Rec("TVIS", I32(0)), .. Rec("ENDB", [])]
    );
    Put("Collection0", [.. Rec("NAME", WStr("VRCab")), .. Rec("ITEM", WStr("PinCab_Cabinet"))]);
    // Two quads in one mesh: one flat on the left edge the length of the table, one in the middle.
    float[] baked =
    [
        .. new float[] { 0, 100, 0, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 100, 300, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 2000, 300, 1, 0, 0, 0, 0 },
        .. new float[] { 400, 100, 0, 1, 0, 0, 0, 0 },
        .. new float[] { 400, 100, 300, 1, 0, 0, 0, 0 },
        .. new float[] { 400, 2000, 300, 1, 0, 0, 0, 0 },
        // 6-8: the tall back end of the left wall, too short to be told by its length.
        .. new float[] { 0, 10, 250, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 10, 400, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 60, 400, 1, 0, 0, 0, 0 },
        // 9-10: with vertex 6, a lower face joined to it.
        .. new float[] { 0, 60, 100, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 100, 100, 1, 0, 0, 0, 0 },
        // 11-13: a short, low face at the edge, on its own.
        .. new float[] { 0, 200, 0, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 200, 100, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 250, 100, 1, 0, 0, 0, 0 },
        // 14-16: a tall one half way down the table (a figure at the edge).
        .. new float[] { 0, 1000, 100, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 1000, 400, 1, 0, 0, 0, 0 },
        .. new float[] { 0, 1040, 400, 1, 0, 0, 0, 0 },
    ];
    Put(
        "GameItem2",
        Prim(
            "Parts_BM_Dark_Room",
            baked,
            [0, 1, 2, 3, 4, 5, 6, 7, 8, 6, 9, 10, 11, 12, 13, 14, 15, 16],
            compress: false,
            pos: [0, 0, 0],
            size: [1, 1, 1],
            image: "bake"
        )
    );
}
Check(
    VpxCabinet.Load(railVpx)?.Parts.Any(p => p.Name == "PinCab_Rails") == true,
    "a VR cabinet with no rails shown takes its hidden ones (an option shows them)"
);
var bakedToy = VpxCabinet
    .Toys(railVpx, int.MaxValue)
    ?.Parts.FirstOrDefault(p => p.Name == "Parts_BM_Dark_Room");
Check(
    bakedToy?.Indices.SequenceEqual([3, 4, 5, 11, 12, 13, 14, 15, 16]) == true,
    "3D toys: a side wall baked into a mesh, its tall back end and what's joined to that are cut out, the rest kept: "
        + string.Join(",", bakedToy?.Indices ?? [])
);

var lit = new VpxToyModel
{
    Parts =
    [
        new() { Name = "A_BM_Dark_Room", Image = "bake" },
        new() { Name = "A_LM_GI", Image = "broken" },
        new() { Name = "B_BM_Dark_Room", Image = "bake" },
        new() { Name = "B_LM_GI", Image = "fine" },
    ],
};
VpxCabinet.DropLightmaps(lit, image => image == "broken");
Check(
    lit.Parts.Select(p => (p.Name, p.SelfLit))
        .SequenceEqual([("A_BM_Dark_Room", 0.3f), ("B_BM_Dark_Room", 0f), ("B_LM_GI", 0f)]),
    "3D toys: a lightmap whose picture didn't read is left out, and its bake brightened"
);

// OpenEXR, read with VPX's FreeImage: only where one is pointed at.
var freeImageDir = Environment.GetEnvironmentVariable("VRTM_TEST_VPX_DIR");
if (string.IsNullOrWhiteSpace(freeImageDir))
{
    Console.WriteLine("SKIP  OpenEXR reading (set VRTM_TEST_VPX_DIR to a VPX folder)");
}
else
{
    ExrPicture.LibraryFolder = freeImageDir;
    // Two wide, four high, uncompressed floats: red 0.5 in the top half, green far above white, blue 0.5.
    byte[] Exr(bool withAlpha)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        void Text(string s) => w.Write([.. System.Text.Encoding.ASCII.GetBytes(s), 0]);
        void Attribute(string name, string type, byte[] value)
        {
            Text(name);
            Text(type);
            w.Write(value.Length);
            w.Write(value);
        }
        var channels = withAlpha ? "ABGR" : "BGR";
        byte[] list =
        [
            .. channels.SelectMany(c =>
                (byte[])[(byte)c, 0, .. I32(2), .. I32(0), .. I32(1), .. I32(1)]
            ),
            0,
        ];
        byte[] window = [.. I32(0), .. I32(0), .. I32(1), .. I32(3)];
        w.Write([0x76, 0x2F, 0x31, 0x01, 2, 0, 0, 0]);
        Attribute("channels", "chlist", list);
        Attribute("compression", "compression", [0]);
        Attribute("dataWindow", "box2i", window);
        Attribute("displayWindow", "box2i", window);
        Attribute("lineOrder", "lineOrder", [0]);
        Attribute("pixelAspectRatio", "float", F32(1));
        Attribute("screenWindowCenter", "v2f", [.. F32(0), .. F32(0)]);
        Attribute("screenWindowWidth", "float", F32(1));
        w.Write((byte)0);
        var lineBytes = channels.Length * 2 * sizeof(float);
        var first = ms.Position + 4 * sizeof(long);
        for (var y = 0; y < 4; y++)
        {
            w.Write(first + y * (8 + lineBytes));
        }
        for (var y = 0; y < 4; y++)
        {
            w.Write(y);
            w.Write(lineBytes);
            foreach (var c in channels)
            {
                var v = c switch
                {
                    'R' => y < 2 ? 0.5f : 0f,
                    'G' => 100f,
                    _ => 0.5f,
                };
                w.Write(v);
                w.Write(v);
            }
        }
        return ms.ToArray();
    }

    var whole = ExrPicture.Decode(Exr(false), 4);
    var half = ExrPicture.Decode(Exr(false), 2);
    var seeThrough = ExrPicture.Decode(Exr(true), 2);
    Check(
        whole is { Width: 2, Height: 4 }
            && half is { Width: 1, Height: 2 }
            && half.Value.Rgba.SequenceEqual<byte>([188, 255, 188, 255, 0, 255, 188, 255]),
        "OpenEXR: halved to fit, top row first, mid values kept and bright ones below white: "
            + string.Join(",", half?.Rgba ?? [])
    );
    Check(seeThrough?.Rgba[3] == 128, "OpenEXR: alpha is kept");
    Check(
        ExrPicture.Decode(Exr(false)[..40], 4) == null,
        "OpenEXR: a cut-off file reads as nothing"
    );
}

// Optional diagnostics against real tables. The smoke suite never inspects a user's table library by default.
string? Installed(string fragment) =>
    testTablesRoot != null
        ? Directory
            .GetFiles(testTablesRoot, "*.vpx", SearchOption.AllDirectories)
            .FirstOrDefault(f => f.Contains(fragment, StringComparison.OrdinalIgnoreCase))
        : null;
Dictionary<string, VpxCabinetPart>? PartsOf(string vpx) =>
    VpxCabinet
        .Load(vpx)
        ?.Parts.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
void WithTable(string fragment, string what, Func<string, bool> ok)
{
    if (Installed(fragment) is { } vpx)
    {
        Check(ok(vpx), what);
    }
    else
    {
        Console.WriteLine(
            testTablesRoot == null
                ? $"SKIP  {what} (set VRTM_TEST_TABLES_DIR to run local table checks)"
                : $"SKIP  {what} (no table matching \"{fragment}\" in VRTM_TEST_TABLES_DIR)"
        );
    }
}

// VPU Remix check on real tables: every selected table must read as a VPX, or a remix made from it would be refused
// as "wrong version" (decal fonts and drag points are written outside the usual records).
{
    var real =
        testTablesRoot != null
            ? Directory
                .GetFiles(testTablesRoot, "*.vpx", SearchOption.AllDirectories)
                .OrderBy(f => new FileInfo(f).Length)
                .Take(12)
                .ToList()
            : [];
    if (real.Count == 0)
    {
        Console.WriteLine(
            testTablesRoot == null
                ? "SKIP  remix: local table check (set VRTM_TEST_TABLES_DIR to run it)"
                : "SKIP  remix: no VPX tables in VRTM_TEST_TABLES_DIR"
        );
    }
    else
    {
        var bad = real.Where(f => !VpuRemix.LooksLikeVpx(f)).Select(Path.GetFileName).ToList();
        Check(
            bad.Count == 0,
            $"remix: installed tables read as VPX ({real.Count} checked{(bad.Count > 0 ? "; not: " + string.Join(", ", bad) : "")})"
        );
    }
}

// A recorded lobby video's frame: a band of back-board art on top, then the playfield. PlayfieldMatch finds the band
// against the playfield picture; a frame that's all playfield, or one the picture doesn't resemble, isn't cut.
{
    var rng = new Random(7);
    int pw = PlayfieldMatch.PlayfieldW,
        ph = PlayfieldMatch.PlayfieldH,
        fw = PlayfieldMatch.FrameW,
        fh = PlayfieldMatch.FrameH;
    // A smooth made-up playfield (blobs, so it still looks alike when scaled), sampled at any size.
    var blobs = Enumerable
        .Range(0, 40)
        .Select(_ =>
            (
                X: rng.NextDouble(),
                Y: rng.NextDouble(),
                R: 0.04 + rng.NextDouble() * 0.1,
                V: rng.NextDouble()
            )
        )
        .ToArray();
    float Field(double x, double y) =>
        (float)
            Math.Clamp(
                blobs.Sum(b =>
                    Math.Exp(-((x - b.X) * (x - b.X) + (y - b.Y) * (y - b.Y)) / (b.R * b.R))
                    * (b.V - 0.5)
                ) + 0.5,
                0,
                1
            );
    float[] Picture(int w, int h, double band, Func<double, double, float> above)
    {
        var px = new float[w * h];
        var bandRows = (int)(h * band);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                double u = (x + 0.5) / w;
                px[y * w + x] =
                    y < bandRows
                        ? above(u, (y + 0.5) / Math.Max(bandRows, 1))
                        : Field(u, (y - bandRows + 0.5) / (h - bandRows));
            }
        }
        return px;
    }
    var playfield = Picture(pw, ph, 0, (_, _) => 0);
    var withBand = Picture(
        fw,
        fh,
        0.09,
        (u, v) => (float)(0.5 + 0.4 * Math.Sin(u * 40) * Math.Cos(v * 9))
    );
    var allPlayfield = Picture(fw, fh, 0, (_, _) => 0);
    var unlike = Enumerable.Range(0, fw * fh).Select(_ => (float)rng.NextDouble()).ToArray();
    var found = PlayfieldMatch.TopTrim(withBand, playfield);
    Console.WriteLine($"   recorded-video band: found {found:P1} (made 9%)");
    Check(
        found is > 0.075 and < 0.105
            && PlayfieldMatch.TopTrim(allPlayfield, playfield) == 0
            && PlayfieldMatch.TopTrim(unlike, playfield) == 0,
        "recorded lobby video: the back-art band above the playfield is found and cut; no band, or no likeness, cuts nothing"
    );
}
WithTable(
    "AC-DC Premium VR Room",
    "AC/DC's cabinet: outer panels (one front panel, not its near copy), the side art its script sets, and the backboard (a VPX wall)",
    vpx =>
        PartsOf(vpx) is { } named
        && named.ContainsKey("TAFCabLeft")
        && named.ContainsKey("TAFCabRight")
        && named.ContainsKey("TAFCabFront") != named.ContainsKey("TAFCabFront1")
        && named.GetValueOrDefault("LeftCab")?.Image == "sidecabL"
        && named.GetValueOrDefault("BackboardWallOff") is { Image: "backboard", VertexCount: 16 }
);
WithTable(
    "Attack from Mars (Bally 1995) g5k",
    "AFM's cabinet: its rear wall, and one coin-door key (not both copies the script swaps between)",
    vpx =>
        PartsOf(vpx) is { } named
        && named.ContainsKey("REARWALL")
        && named.ContainsKey("VR_Key") != named.ContainsKey("VR_KeyShake")
);
foreach (var vpw in new[] { "Fish Tales (Williams 1992) VPW", "Metallica Premium Monsters" })
{
    WithTable(
        vpw,
        $"{vpw}: the back board, taken out of the VPW baked mesh",
        vpx => PartsOf(vpx) is { } named && named.ContainsKey("BM_Parts_BackBoard")
    );
}

// The saved 3D toys within Setup's size (ToyFiles.Prune): the files used longest ago go, never the one just
// written, and with no limit nothing goes.
{
    var toyDir = Directory.CreateTempSubdirectory("vrtm-toys-").FullName;
    var now = DateTime.UtcNow;
    string Toy(string name, int kb, int minutesAgo)
    {
        var f = Path.Combine(toyDir, name + ".toys");
        File.WriteAllBytes(f, new byte[kb * 1024]);
        File.SetLastWriteTimeUtc(f, now.AddMinutes(-minutesAgo));
        return f;
    }
    var oldest = Toy("a", 400, 30);
    var older = Toy("b", 400, 20);
    var newest = Toy("c", 400, 10);
    var justWritten = Toy("d", 400, 40); // written now, but its date says otherwise: kept as `keep`
    Check(ToyFiles.Prune(0, null, toyDir) == 0, "toy cache: no limit deletes nothing");
    var dropped = ToyFiles.Prune(1000 * 1024, justWritten, toyDir);
    Check(
        dropped == 2
            && !File.Exists(oldest)
            && !File.Exists(older)
            && File.Exists(newest)
            && File.Exists(justWritten)
            && ToyFiles.SizeBytes(toyDir) == 800 * 1024,
        "toy cache: over its size, the tables used longest ago go, never the one just written"
    );
    Check(
        ToyFiles.ClearAll(toyDir) == 800 * 1024 && ToyFiles.SizeBytes(toyDir) == 0,
        "toy cache: clearing it deletes every table's toys"
    );

    // PREPARE TABLES first drops the toys it can't use (a table updated since, an older format): left in, they filled
    // the size chosen on Setup and nothing was prepared until the cache was cleared by hand.
    string Saved(string vpx)
    {
        var f = ToyFiles.FileFor(vpx, toyDir);
        File.WriteAllBytes(f, new byte[300 * 1024]);
        return f;
    }
    var updated = Path.Combine(toyDir, "Updated.vpx");
    var unchanged = Path.Combine(toyDir, "Unchanged.vpx");
    var notListed = Path.Combine(toyDir, "NotListed.vpx");
    var never = Path.Combine(toyDir, "NeverRead.vpx");
    var (fUpdated, fUnchanged, fNotListed) = (Saved(updated), Saved(unchanged), Saved(notListed));
    var dropStale = ToyFiles.DropStale([updated, unchanged, never], vpx => vpx != updated, toyDir);
    Check(
        dropStale == 1
            && !File.Exists(fUpdated)
            && File.Exists(fUnchanged)
            && File.Exists(fNotListed)
            && ToyFiles.SizeBytes(toyDir) == 600 * 1024,
        "toy cache: PREPARE TABLES drops toys saved for an older copy of their table, so they don't fill the space"
    );
    Directory.Delete(toyDir, true);
}

// The lobby's optional 3D toys (VpxCabinet.Toys): the baked toys, not the playfield, the lightmaps, the back board the
// cabinet already has, a flipper's raised pose or a slingshot's other frames; and over the budget, nothing but the count.
WithTable(
    "Fish Tales (Williams 1992) VPW",
    "Fish Tales's toys: the boat, reel and ramps, one pose each, in playfield space",
    vpx =>
        VpxCabinet.Toys(vpx, int.MaxValue) is { OverBudget: false } toys
        && toys.Parts.Select(p => p.Name).ToHashSet() is var names
        && names.IsSupersetOf([
            "BM_Parts",
            "BM_Reel",
            "BM_MetalRamps",
            "BM_FlipperLDown",
            "BM_LeftSling1",
        ])
        && !names.Overlaps([
            "BM_Playfield",
            "BM_FlipperLUp",
            "BM_LeftSling2",
            "BM_RampCoversAlt",
            "BM_Parts_BackBoard",
        ])
        && !names.Any(n => n.StartsWith("LM_", StringComparison.OrdinalIgnoreCase))
        // Centred on the playfield and standing on it: x within half its width, nothing much below it.
        && toys.Parts.All(p =>
            Enumerable
                .Range(0, p.VertexCount)
                .All(i =>
                    Math.Abs(p.Positions[i * 3]) < toys.PlayfieldSize.X * 0.6f
                    && p.Positions[i * 3 + 1] > -0.16f
                )
        )
        && VpxCabinet.Toys(vpx, 1000) is { OverBudget: true, Parts.Count: 0 } over
        && over.Vertices == toys.Vertices
);
WithTable(
    "JAWS 50Th Anniversary",
    "JAWS: rail screws left out; its back art (Wall15, 2.7 cm up in VPX) stretched down to the playfield, the black board behind it gone",
    vpx =>
        VpxCabinet.Load(vpx) is { } model
        && model.Parts.All(p => p.VertexCount <= 30_000)
        && !model.Parts.Any(p =>
            p.Name.StartsWith("RightRailscrew", StringComparison.OrdinalIgnoreCase)
        )
        && !model.Parts.Any(p => p.Name == "Wall007")
        && model.Parts.FirstOrDefault(p => p.Name == "Wall15") is { } art
        && model.PlayfieldCorners is [var back, ..]
        // The art's foot, where the back of the playfield is: within a few millimetres of the playfield.
        && Enumerable.Range(0, art.VertexCount).Min(i => art.Positions[i * 3 + 1]) - back.Y
            is > -0.01f
                and < 0.006f
);

// The low wooden boards on the playfield's edges (about an inch tall): without them the playfield picture's dark
// edge showed as a gap round the playfield.
foreach (
    var (table, boards) in new[]
    {
        ("JAWS 50Th Anniversary", new[] { "Wall98", "Wall64" }),
        ("AC-DC Premium VR Room", new[] { "sidewood" }),
        ("Medieval Madness (Williams 1997)_DarthVito", new[] { "Wall271", "Wall272" }),
        ("Attack from Mars (Bally 1995) g5k", new[] { "WOODRAILS" }),
    }
)
{
    WithTable(
        table,
        $"{table}: the low side boards round the playfield ({string.Join(", ", boards)})",
        vpx => PartsOf(vpx) is { } named && boards.All(named.ContainsKey)
    );
}
WithTable(
    "Elvira and the Party Monsters",
    "Elvira: its art board and what hangs on it, not the VR kit's dark board over it; the printed inner walls the script shows",
    vpx =>
        PartsOf(vpx) is { } named
        && named.ContainsKey("background")
        && !named.ContainsKey("Pincab_Backwall")
        && named.ContainsKey("MSWall")
        && named.ContainsKey("deadheadsframe")
        && named.ContainsKey("Cab_Black")
);
WithTable(
    "Dungeons and Dragons (Bally 1987)",
    "Dungeons & Dragons: its back picture standing 9% in from the back edge (\"Backdrop\")",
    vpx => PartsOf(vpx) is { } named && named.ContainsKey("Backdrop")
);

// Each part built from a VPX wall, on its own: nearly every triangle's front faces where its normals point (Godot's
// front face is clockwise seen from in front, so (c−a)×(b−a) points out of it). A box wall is only 8 triangles,
// too few to show in a count over a whole cabinet.
foreach (
    var wallTable in new[]
    {
        "AC-DC Premium VR Room",
        "Monster Bash (Williams 1998)",
        "Mass Effect 1.7.2",
        "KISS (Stern 2015)",
        "JAWS 50Th Anniversary",
        "JohnWick",
    }
)
{
    WithTable(
        wallTable,
        $"{wallTable}: every wall part faces out (triangles along their normals)",
        vpx =>
        {
            var wallNames = VpxCabinet
                .ListWalls(vpx)
                .Select(w => w.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var walls =
                VpxCabinet.Load(vpx)?.Parts.Where(p => wallNames.Contains(p.Name)).ToList() ?? [];
            if (walls.Count == 0)
            {
                return false; // each of these tables has at least one wall in its cabinet
            }
            foreach (var part in walls)
            {
                int agree = 0,
                    total = 0;
                for (var k = 0; k + 2 < part.Indices.Length; k += 3)
                {
                    System.Numerics.Vector3 P(int i) =>
                        new(
                            part.Positions[i * 3],
                            part.Positions[i * 3 + 1],
                            part.Positions[i * 3 + 2]
                        );
                    System.Numerics.Vector3 N(int i) =>
                        new(part.Normals[i * 3], part.Normals[i * 3 + 1], part.Normals[i * 3 + 2]);
                    int a = part.Indices[k],
                        b = part.Indices[k + 1],
                        c = part.Indices[k + 2];
                    var face = System.Numerics.Vector3.Cross(P(c) - P(a), P(b) - P(a));
                    if (face.LengthSquared() < 1e-14f)
                    {
                        continue;
                    }
                    total++;
                    if (System.Numerics.Vector3.Dot(face, N(a) + N(b) + N(c)) > 0)
                    {
                        agree++;
                    }
                }
                if (total == 0 || agree < total * 0.95)
                {
                    Console.WriteLine(
                        $"   {part.Name}: {agree} of {total} triangles face along their normals"
                    );
                    return false;
                }
            }
            return true;
        }
    );
}
var realCab = Installed("Medieval Madness");
if (realCab != null)
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var model = VpxCabinet.Load(realCab);
    var size = model == null ? default : model.Max - model.Min;
    Console.WriteLine(
        $"this PC's Medieval Madness cabinet: {model?.Parts.Count} parts, {size.X:F2}x{size.Y:F2}x{size.Z:F2} m, {sw.ElapsedMilliseconds} ms"
    );
    Check(
        model != null
            && size.X is > 0.6f and < 0.9f
            && size.Y is > 1.7f and < 2.2f
            && model.Parts.Any(p => p.Name == "PinCab_Backglass"),
        "a real VR table's cabinet comes out real-size (≈0.7 m wide, ≈1.9 m tall) with its backglass"
    );
    // Stands on all four legs: the lowest point in the front fifth and in the back fifth both on the floor.
    if (model != null)
    {
        float LowIn(float from, float to) =>
            model
                .Parts.SelectMany(p =>
                    Enumerable
                        .Range(0, p.Positions.Length / 3)
                        .Where(i => p.Positions[i * 3 + 2] >= from && p.Positions[i * 3 + 2] <= to)
                        .Select(i => p.Positions[i * 3 + 1])
                )
                .DefaultIfEmpty(9f)
                .Min();
        var fifth = (model.Max.Z - model.Min.Z) / 5;
        float front = LowIn(model.Max.Z - fifth, model.Max.Z),
            back = LowIn(model.Min.Z, model.Min.Z + fifth);
        Console.WriteLine(
            $"   tipped {model.Tilt * 180 / MathF.PI:0.0}°: front low {front:0.000} m, back low {back:0.000} m, playfield slope {model.PlayfieldSlope * 180 / MathF.PI:0.0}°"
        );
        Check(
            model.Tilt > 0 && front < 0.01f && back < 0.01f && model.PlayfieldSlope > 0.03f,
            "a real VR cabinet is tipped to stand on its front and back legs, playfield sloping down to the player"
        );
    }
    // Godot's front face is clockwise as seen from in front, so (c−a)×(b−a) points out of it. On a real cabinet
    // nearly every triangle's front should face where its own normals point, or the lobby lights it inside out.
    int agree = 0,
        total = 0;
    foreach (var part in model?.Parts ?? [])
    {
        for (var k = 0; k + 2 < part.Indices.Length; k += 3)
        {
            System.Numerics.Vector3 P(int i) =>
                new(part.Positions[i * 3], part.Positions[i * 3 + 1], part.Positions[i * 3 + 2]);
            System.Numerics.Vector3 N(int i) =>
                new(part.Normals[i * 3], part.Normals[i * 3 + 1], part.Normals[i * 3 + 2]);
            int a = part.Indices[k],
                b = part.Indices[k + 1],
                c = part.Indices[k + 2];
            var face = System.Numerics.Vector3.Cross(P(c) - P(a), P(b) - P(a));
            if (face.LengthSquared() < 1e-14f)
            {
                continue;
            }

            total++;
            if (System.Numerics.Vector3.Dot(face, N(a) + N(b) + N(c)) > 0)
            {
                agree++;
            }
        }
    }

    Console.WriteLine($"   front faces along their normals: {agree} of {total} triangles");
    Check(
        total > 0 && agree > total * 0.9,
        $"a real cabinet's front faces point where its normals do ({agree * 100 / Math.Max(total, 1)}%)"
    );
}
else
{
    Console.WriteLine(
        "SKIP  real Medieval Madness cabinet check (set VRTM_TEST_TABLES_DIR to run local table checks)"
    );
}
var realAfm = Installed("Attack from Mars");
if (realAfm != null)
{
    var pf = VpxImages.ExtractPlayfield(realAfm);
    var pick = VpxImages.PickPlayfield(
        VpxImages.ListImages(realAfm),
        VpxImages.PlayfieldImageName(realAfm)
    );
    Console.WriteLine(
        $"this PC's Attack from Mars: playfield '{pick?.Name}' {pick?.Width}x{pick?.Height}, {pf?.Length / 1024} KB"
    );
    Check(
        pf != null && pick!.Height >= 2048 && pf[0] == 0x89,
        "a real table gives its full-resolution playfield (≥ 2048 px tall)"
    );
}
else
{
    Console.WriteLine(
        "SKIP  real Attack from Mars playfield check (set VRTM_TEST_TABLES_DIR to run local table checks)"
    );
}
if (VpsCatalog.LoadCached() is { } cachedGames)
{
    var realIndex = LobbyArt.BackglassIndex(cachedGames);
    Console.WriteLine(
        $"cached VPS catalog: {cachedGames.Count} games, {realIndex.Count} with a backglass picture"
    );
    Check(
        realIndex.Count > 1000,
        "this PC's cached VPS catalog gives backglass pictures for most games"
    );
}
var maker = LobbyNav.Apply(lib, "Manufacturer", lobbyState);
Check(
    maker
        .Groups.Select(g => g.Label)
        .SequenceEqual(["Bally", "Data East", "Gottlieb", "Stern", "Unknown", "Williams"]),
    "manufacturer groups"
);
var decade = LobbyNav.Apply(lib, "Decade", lobbyState);
Check(
    decade
        .Groups.Select(g => g.Label)
        .SequenceEqual(["1970s", "1980s", "1990s", "2000s", "2010s", "2020s", "Unknown"]),
    "decade groups, no year last"
);
Check(LobbyNav.Apply(lib, "Future Pinball", lobbyState).List.Count == 2, "Future Pinball filter");
lobbyState.ToggleFavourite(all.List[5].Id);
lobbyState.ToggleFavourite(all.List[50].Id);
Check(LobbyNav.Apply(lib, "Favourites", lobbyState).List.Count == 2, "favourites filter");
lobbyState.MarkPlayed(all.List[3].Id);
lobbyState.MarkPlayed(all.List[9].Id);
lobbyState.MarkPlayed(all.List[3].Id);
Check(
    LobbyNav
        .Apply(lib, "Recently played", lobbyState)
        .List.Select(t => t.Id)
        .SequenceEqual([all.List[3].Id, all.List[9].Id]),
    "recently played: newest first, no duplicates"
);
Check(
    LobbyNav.LastPlayedIndex(all.List, lobbyState) == 3
        && LobbyNav.LastPlayedIndex(all.List.Where((_, i) => i != 3).ToList(), lobbyState) == 8
        && LobbyNav.LastPlayedIndex(LobbyNav.Apply(lib, "Favourites", lobbyState).List, lobbyState)
            == -1,
    "lobby opens on the last table played; the one before if this filter hasn't it; none → -1"
);
lobbyState.Filter = "Decade";
lobbyState.View = "wall";
lobbyState.Save();
var reloaded = LobbyState.Load(Path.Combine(root, "lobby-state.json"));
Check(
    reloaded.Favourites.Count == 2
        && reloaded.Recent.Count == 2
        && reloaded.Filter == "Decade"
        && reloaded.View == "wall",
    "lobby state survives a restart"
);

// Your collections from the manager, as lobby filters after the built-in ones.
{
    var statePath = Path.Combine(root, "lobby-state.json");
    var colPath = TableCollections.PathBeside(statePath);
    TableCollections.Mutate(
        c =>
        {
            c.Create("Party");
            c.Set("Party", all.List[7].Id, true);
            c.Set("Party", all.List[2].Id, true);
            c.Create("Empty one");
        },
        colPath
    );
    var cs = LobbyState.Load(statePath);
    Check(
        LobbyNav
            .FiltersFor(cs)
            .Take(LobbyNav.Filters.Length + 2)
            .SequenceEqual([.. LobbyNav.Filters, "Party", "Empty one"]),
        "lobby: collections are filters after the built-in ones"
    );
    var party = LobbyNav.Apply(lib, "Party", cs);
    Check(
        party.List.Select(t => t.Id).SequenceEqual([all.List[2].Id, all.List[7].Id])
            && party.Groups.Count == 27,
        "lobby: a collection shows its tables A–Z, with the letter rail"
    );
    Check(
        LobbyNav.Apply(lib, "Empty one", cs).List.Count == 0
            && LobbyText
                .Empty("Empty one", lib.Count, cs.IsCollection("Empty one"))
                .Contains("Collections")
            && !cs.IsCollection("Favourites"),
        "lobby: an empty collection says how to fill it"
    );
    cs.Filter = "party";
    Check(
        !cs.KeepFilterValid() && cs.Filter == "Party",
        "lobby: a collection filter keeps the collection's spelling"
    );
    cs.Save();
    TableCollections.Mutate(c => c.Delete("Party"), colPath);
    Check(
        cs.RefreshCollections() && cs.KeepFilterValid() && cs.Filter == "All",
        "lobby: a collection deleted in the manager falls back to All"
    );
    Check(
        LobbyState.Load(statePath).Filter == "All",
        "lobby: a saved filter for a deleted collection loads as All"
    );
    File.Delete(colPath);
    // Smart collections in the lobby: a saved one, and ready-made ones only when they have something.
    TableCollections.Mutate(
        c => c.SaveSmart(new SmartRule { Name = "Bally only", Maker = "Bally" }),
        colPath
    );
    var ss = LobbyState.Load(statePath);
    var lobbyFilters = LobbyNav.FiltersFor(ss, lib);
    Check(
        lobbyFilters[^1] == "Bally only"
            && lobbyFilters.Contains("Needs a ROM")
            && LobbyNav.FiltersFor(ss).Length >= lobbyFilters.Length,
        "lobby: smart collections come last; ready-made ones are left out when empty"
    );
    var bally = LobbyNav.Apply(lib, "Bally only", ss);
    Check(
        ss.IsSmart("Bally only")
            && bally.List.Count > 0
            && bally.List.All(t => t.Manufacturer == "Bally")
            && bally.List.Count == lib.Count(t => t.Manufacturer == "Bally"),
        $"lobby: a saved smart collection shows the tables it matches ({bally.List.Count})"
    );
    Check(
        LobbyNav.Apply(lib, "Needs a ROM", ss).List.All(t => t.MissingRoms.Count > 0)
            && LobbyNav.Apply(lib, "Needs a ROM", ss).List.Any(t => t.Title == mmT.Title),
        "lobby: the ready-made Needs a ROM shows tables missing their ROM"
    );
    Check(
        LobbyText.Empty("Never played", lib.Count, false, true).Contains("fills itself"),
        "lobby: an empty smart collection says it fills itself"
    );
    // B from a ready-made smart one that's just emptied moves on to the next filter, not back to All.
    var allFilters = LobbyNav.FiltersFor(ss);
    var emptied = SmartCollections.BuiltInNames.FirstOrDefault(n => !lobbyFilters.Contains(n));
    if (emptied != null)
    {
        ss.Filter = emptied;
        var next = LobbyNav.NextFilter(ss, lib);
        Check(
            next != "All"
                && lobbyFilters.Contains(next)
                && Array.IndexOf(allFilters, next) > Array.IndexOf(allFilters, emptied),
            $"lobby: B from an emptied smart collection ({emptied}) moves on to {next}"
        );
    }
    else
    {
        Console.WriteLine(
            "SKIP  lobby: B from an emptied smart collection (none empty in the fixture)"
        );
    }
    ss.Filter = "Decade";
    Check(
        LobbyNav.NextFilter(ss, lib) == lobbyFilters[Array.IndexOf(lobbyFilters, "Decade") + 1],
        "lobby: B from Decade goes on to what comes after it (collections, then smart ones)"
    );

    // Handing the headset to a table: stay up while the runtime still draws the lobby.
    Check(
        !LobbyHandover.StepAside(false, LobbyShown.Hidden, 10)
            && !LobbyHandover.StepAside(true, LobbyShown.Focused, 10),
        "hand-over: nothing to step aside for until the table runs and has the focus"
    );
    Check(
        !LobbyHandover.StepAside(true, LobbyShown.Hidden, 0.25)
            && LobbyHandover.StepAside(true, LobbyShown.Hidden, 0.5),
        "hand-over: once the lobby isn't drawn, it steps aside within half a second"
    );
    Check(
        !LobbyHandover.StepAside(true, LobbyShown.Visible, 5)
            && !LobbyHandover.StepAside(true, LobbyShown.Visible, 19.75)
            && LobbyHandover.StepAside(true, LobbyShown.Visible, LobbyHandover.VisibleGrace),
        "hand-over: still drawn while the table loads, the loading screen stays up (20 s at most)"
    );
    File.Delete(colPath);
    reloaded.Save(); // put back the state the checks below expect
}
Check(
    LobbyNav.RepeatInterval(0) == 0.3 && LobbyNav.RepeatInterval(3) == 0.05,
    "stick repeat speeds up from 0.3 s to 0.05 s"
);

// Lobby wording for play stats and empty filters
var t0 = new DateTime(2026, 10, 18, 20, 0, 0);
Check(
    LobbyText.Duration(0.4) == null
        && LobbyText.Duration(45) == "45 min"
        && LobbyText.Duration(200) == "3 h 20 min"
        && LobbyText.Duration(120) == "2 h",
    "time played formatting"
);
Check(
    LobbyText.Ago(t0.AddSeconds(-30), t0) == "just now"
        && LobbyText.Ago(t0.AddMinutes(-30), t0) == "30 min ago"
        && LobbyText.Ago(t0.AddHours(-5), t0) == "today"
        && LobbyText.Ago(t0.AddHours(-22), t0) == "yesterday"
        && LobbyText.Ago(t0.AddDays(-4), t0) == "4 days ago",
    "last-played formatting"
);
var textStats = new PlayStats();
textStats.RecordPlay(@"C:\T\a.vpx", t0.AddMinutes(-30), TimeSpan.FromMinutes(45));
Check(
    LobbyText.Stats(textStats, @"C:\T\a.vpx", t0)
        == "Played 1×  ·  45 min  ·  last played 30 min ago"
        && LobbyText.Stats(textStats, @"C:\T\b.vpx", t0) == "Not played yet",
    "stats line"
);
Check(
    LobbyText.Empty("Most played", 5).StartsWith("No plays counted")
        && LobbyText.Empty("Pinball M", 5).Contains("isn't installed")
        && LobbyText.Empty("All", 0).StartsWith("Install tables"),
    "empty-filter messages"
);

// Height adjustment (grip + stick in the lobby)
var h = 0.0;
for (var i = 0; i < 90; i++)
{
    h = LobbyHeight.Step(h, 1.0, 1 / 90.0); // full stick up for 1 s
}

Check(Math.Abs(h - 0.3) < 1e-9, $"full stick moves 30 cm per second ({h:F3} m)");
Check(LobbyHeight.Step(h, 0.1, 1.0) == h, "stick inside the dead zone doesn't drift");
for (var i = 0; i < 900; i++)
{
    h = LobbyHeight.Step(h, -1.0, 1 / 90.0); // 10 s down
}

Check(h == -LobbyHeight.Max, "clamped at −60 cm");
Check(
    LobbyHeight.Clamp(double.NaN) == 0 && LobbyHeight.Clamp(5) == 0.6,
    "bad saved values are clamped"
);
Check(
    LobbyHeight.Format(0.12) == "Height +12 cm"
        && LobbyHeight.Format(-0.051) == "Height −5 cm"
        && LobbyHeight.Format(0.001) == "Height: default",
    "readout text"
);
reloaded.HeightOffset = 0.12;
reloaded.Save();
Check(
    LobbyState.Load(Path.Combine(root, "lobby-state.json")).HeightOffset == 0.12,
    "height survives a restart"
);
File.WriteAllText(Path.Combine(root, "bad-height.json"), """{"HeightOffset": 9}""");
Check(
    LobbyState.Load(Path.Combine(root, "bad-height.json")).HeightOffset == LobbyHeight.Max,
    "out-of-range saved height is clamped on load"
);

// 9. Headless play mode the lobby uses: launch through the engine, wait for exit, start the lobby again.
//    A harmless system exe stands in for VPX and for the lobby.
var playArgs = PlaySession.BuildArgs(
    fx.MedievalMadness,
    PlayMode.Vr,
    fx.Settings,
    @"C:\Lobby Dir\lobby.exe",
    ["--", "--select=C:\\T (1)\\x.vpx"]
);
var parsed = PlaySession.Parse([.. playArgs]);
Check(
    parsed.TablePath == fx.MedievalMadness
        && parsed.Mode == PlayMode.Vr
        && parsed.SettingsPath == fx.Settings
        && parsed.ReturnExe == @"C:\Lobby Dir\lobby.exe"
        && parsed.ReturnArgs.SequenceEqual(["--", "--select=C:\\T (1)\\x.vpx"]),
    "play args round-trip"
);
var stand = Path.Combine(Environment.SystemDirectory, "where.exe");
File.Copy(stand, Path.Combine(fx.VpxDir, "VPinballX_BGFX64.exe"), overwrite: true);

// Find the repo from the test's own folder, or from the current folder when built elsewhere (-o).
string? FindRepo(string? start)
{
    while (start != null && !Directory.Exists(Path.Combine(start, "VrTableManager.Core")))
    {
        start = Path.GetDirectoryName(start);
    }

    return start;
}
var repo = FindRepo(AppContext.BaseDirectory) ?? FindRepo(Directory.GetCurrentDirectory());

// VRTM_MANAGER_EXE: a manager built elsewhere (-o), e.g. while the usual build output is locked by a running copy.
var managerExe = Environment.GetEnvironmentVariable("VRTM_MANAGER_EXE")
    is { Length: > 0 } builtElsewhere
    ? builtElsewhere
    : Path.Combine(repo!, "VrTableManager", "bin", "Debug", "net10.0", "VrTableManager.exe");
var logBefore = File.Exists(PlaySession.LogPath)
    ? File.ReadAllLines(PlaySession.LogPath).Length
    : 0;
var psi = new System.Diagnostics.ProcessStartInfo(managerExe)
{
    UseShellExecute = false,
    RedirectStandardOutput = true,
    RedirectStandardError = true,
};
foreach (
    var a in PlaySession.BuildArgs(
        fx.MedievalMadness,
        PlayMode.Vr,
        fx.Settings,
        stand,
        ["/Q", "where.exe"]
    )
)
{
    psi.ArgumentList.Add(a);
}

using (var play = System.Diagnostics.Process.Start(psi)!)
{
    await play.WaitForExitAsync();
    Check(play.ExitCode == 0, "VrTableManager.exe --play exits cleanly");
}
var newLog = File.ReadAllLines(PlaySession.LogPath).Skip(logBefore).ToList();
newLog.ForEach(l => Console.WriteLine("   log: " + l));
Check(
    newLog.Any(l => l.Contains("start Visual Pinball X") && l.Contains("mode=Vr"))
        && newLog.Any(l => l.Contains("table exited"))
        && newLog.Any(l => l.Contains("returned to")),
    "launches through the VPX engine, waits for exit, then starts the lobby again"
);
Check(
    File.ReadAllText(VpxSetup.VrIniPath(lobbySettings)).Contains("AskToTurnOn = 0"),
    "VR ini written for the lobby launch"
);
{
    // VR: VPX's ScoreView plugin stays off (VPX 10.9 closed while loading it in VR).
    var vrIni = IniFile.Read(VpxSetup.VrIniPath(lobbySettings));
    VpxSetup.EnsureDesktopIni(lobbySettings);
    var deskIni = IniFile.Read(VpxSetup.DesktopIniPath(lobbySettings));
    Check(
        vrIni.GetValueOrDefault(("Plugin.ScoreView", "Enable")) == "0"
            && string.IsNullOrEmpty(deskIni.GetValueOrDefault(("Plugin.ScoreView", "Enable"))),
        "VR ini keeps VPX's ScoreView plugin off (it closed VPX 10.9 in VR); the desktop ini leaves it alone"
    );
}

// 9b. The lobby's loading screen: the launch reports through a status file, and a lobby that's still open
//     (still on its loading screen when the table exits) isn't started a second time. This test process
//     stands in for the open lobby.
{
    var statusFile = PlayStatus.PathBeside(fx.Settings);
    var withStatus = PlaySession.Parse([
        .. PlaySession.BuildArgs(
            fx.MedievalMadness,
            PlayMode.Vr,
            fx.Settings,
            stand,
            [],
            statusFile,
            4242
        ),
    ]);
    Check(
        withStatus.StatusPath == statusFile
            && withStatus.LobbyPid == 4242
            && withStatus.ReturnExe == stand,
        "status and lobby pid args round-trip"
    );
    Check(
        PlaySession.Parse([
            .. PlaySession.BuildArgs(fx.MedievalMadness, PlayMode.Vr, null, null, []),
        ])
            is { StatusPath: null, LobbyPid: 0 },
        "no status or lobby pid unless asked for"
    );
    PlayStatus.Write(statusFile, PlayStatus.Failed, "boom");
    Check(
        PlayStatus.Read(statusFile) is { State: PlayStatus.Failed, Message: "boom" },
        "status file round-trip"
    );
    PlayStatus.Clear(statusFile);
    Check(PlayStatus.Read(statusFile) == null, "status file cleared before a launch");

    var mark = File.ReadAllLines(PlaySession.LogPath).Length;
    var waitPsi = new System.Diagnostics.ProcessStartInfo(managerExe)
    {
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    foreach (
        var a in PlaySession.BuildArgs(
            fx.MedievalMadness,
            PlayMode.Vr,
            fx.Settings,
            stand,
            ["/Q", "where.exe"],
            statusFile,
            Environment.ProcessId
        )
    )
    {
        waitPsi.ArgumentList.Add(a);
    }

    using (var play = System.Diagnostics.Process.Start(waitPsi)!)
    {
        await play.WaitForExitAsync();
    }

    var waitLog = File.ReadAllLines(PlaySession.LogPath).Skip(mark).ToList();
    Check(PlayStatus.Read(statusFile)?.State == PlayStatus.Exited, "status says the table exited");
    Check(
        waitLog.Any(l => l.Contains("lobby still open"))
            && !waitLog.Any(l => l.Contains("returned to")),
        "an open lobby isn't started again"
    );

    mark = File.ReadAllLines(PlaySession.LogPath).Length;
    var badPsi = new System.Diagnostics.ProcessStartInfo(managerExe)
    {
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    foreach (
        var a in PlaySession.BuildArgs(
            Path.Combine(root, "no such table.vpx"),
            PlayMode.Vr,
            fx.Settings,
            null,
            [],
            statusFile,
            Environment.ProcessId
        )
    )
    {
        badPsi.ArgumentList.Add(a);
    }

    using (var play = System.Diagnostics.Process.Start(badPsi)!)
    {
        await play.WaitForExitAsync();
    }

    Check(
        PlayStatus.Read(statusFile) is { State: PlayStatus.Failed } bad
            && bad.Message.Contains("Table not found"),
        "status says why a launch failed"
    );
}

// Updates: detect a newer table version, update in place, keep NVRAM, drop the old .vpx.
{
    // Loaded from a file of its own, so the play stats and collections beside it are this test's, not yours.
    Directory.CreateDirectory(Path.Combine(root, "upd-settings"));
    var us = AppSettings.LoadFrom(Path.Combine(root, "upd-settings", "settings.json"));
    us.TablesDir = Path.Combine(root, "upd-tables");
    us.VpxDir = Path.Combine(root, "vpx");
    var ug = new VpsGame
    {
        Id = "g2",
        Name = "Upd Table",
        Manufacturer = "Bally",
        Year = 1980,
    };
    var v10 = new VpsTableFile
    {
        Id = "t2",
        TableFormat = "VPX",
        Version = "1.0",
        Urls = [new VpsUrl { Url = "https://example.com/t2" }],
    };
    var p10 = Path.Combine(root, "upd10.zip");
    using (var z = ZipFile.Open(p10, ZipArchiveMode.Create))
    {
        z.CreateEntry("Upd Table v1.0.vpx");
    }

    var old = await TableInstaller.InstallAsync(p10, ug, v10, us, _ => { }, CancellationToken.None);
    Check(old.Manifest.TrackUpdates, "table update tracking defaults on");
    Check(
        System
            .Text.Json.JsonSerializer.Deserialize<TableManifest>("{\"GameId\":\"legacy\"}")!
            .TrackUpdates,
        "older manifests without an update tracking preference default on"
    );
    var nvram = Path.Combine(old.Folder, "pinmame", "nvram", "upd.nv");
    Directory.CreateDirectory(Path.GetDirectoryName(nvram)!);
    File.WriteAllText(nvram, "high scores");

    // A backglass installed from the catalog, under the old file name.
    var updB2sSrc = Path.Combine(root, "upd-b2s", "mine.directb2s");
    Directory.CreateDirectory(Path.GetDirectoryName(updB2sSrc)!);
    File.WriteAllText(updB2sSrc, "mine");
    old.Manifest.Backglass = Backglasses
        .Install(updB2sSrc, old, new VpsFile { Id = "b2s1", Version = "2.0" })
        .Record;
    TableInstaller.SaveManifest(old);

    ug.TableFiles =
    [
        new VpsTableFile
        {
            Id = "t2",
            TableFormat = "VPX",
            Version = "v1.0",
            Urls = v10.Urls,
        },
    ];
    Check(
        TableUpdates.Find(TableInstaller.Scan(us), [ug]).Count == 0,
        "same version (v-prefix ignored) is not an update"
    );

    var v11 = new VpsTableFile
    {
        Id = "t2",
        TableFormat = "VPX",
        Version = "1.1",
        Urls = v10.Urls,
    };
    ug.TableFiles = [v11];
    var found = TableUpdates.Find(TableInstaller.Scan(us).Where(t => t.IsVpx), [ug]);
    Check(
        found.Count == 1 && found[0].Label == "v1.0 → v1.1",
        "newer VPS version is flagged as an update"
    );
    found[0].Table.Manifest.TrackUpdates = false;
    TableInstaller.SaveManifest(found[0].Table);
    var notTracking = TableInstaller.Fresh(found[0].Table);
    Check(
        !notTracking.Manifest.TrackUpdates && TableUpdates.Find([notTracking], [ug]).Count == 0,
        "turning off update tracking persists and hides table updates"
    );
    notTracking.Manifest.TrackUpdates = true;
    TableInstaller.SaveManifest(notTracking);
    found = TableUpdates.Find(TableInstaller.Scan(us).Where(t => t.IsVpx), [ug]);
    Check(found.Count == 1, "turning update tracking back on finds table updates again");

    // Starred, played and in a collection before the update (which brings a new file name).
    var updStats = PlayStats.PathBeside(us.SourcePath);
    var updCollections = TableCollections.PathBeside(us.SourcePath);
    PlayStats.Mutate(
        st =>
        {
            st.SetFavourite(old.TablePath, true);
            st.RecordPlay(old.TablePath, DateTime.Now, TimeSpan.FromMinutes(5));
        },
        updStats
    );
    TableCollections.Mutate(
        c =>
        {
            c.Create("Practice");
            c.Set("Practice", old.TablePath, true);
        },
        updCollections
    );

    // Its own VPX settings (VR height, render scale) and "don't ask again" for the PuP DMD fix, both by file name.
    VrFit.WriteTableHeight(old.TablePath, 12);
    VpxGraphics.WriteTableScale(old.TablePath, 0.8);
    us.DmdFixDeclined.Add(old.TablePath);
    us.Save();

    var p11 = Path.Combine(root, "upd11.zip");
    using (var z = ZipFile.Open(p11, ZipArchiveMode.Create))
    {
        z.CreateEntry("Upd Table v1.1.vpx");
    }

    found[0].Table.Manifest.TrackUpdates = false;
    TableInstaller.SaveManifest(found[0].Table);
    var upd = await TableInstaller.InstallAsync(
        p11,
        ug,
        v11,
        us,
        _ => { },
        CancellationToken.None,
        found[0].Table
    );
    Check(
        File.Exists(upd.TablePath) && !File.Exists(old.TablePath),
        "update replaces the old .vpx"
    );
    Check(!upd.Manifest.TrackUpdates, "table update keeps update tracking turned off");
    Check(File.Exists(nvram), "update keeps NVRAM (high scores)");
    var afterStats = PlayStats.Load(updStats);
    Check(
        afterStats.IsFavourite(upd.TablePath)
            && afterStats.PlaysOf(upd.TablePath) == 1
            && !afterStats.Tables.ContainsKey(PlayStats.Key(old.TablePath)),
        "update keeps the table's favourite and plays under its new file name"
    );
    var afterCollections = TableCollections.Load(updCollections);
    Check(
        afterCollections.Contains("Practice", upd.TablePath)
            && !afterCollections.Contains("Practice", old.TablePath),
        "update keeps the table in its collections under its new file name"
    );
    Check(
        VrFit.ReadTableHeight(upd.TablePath) == 12
            && VpxGraphics.ReadTableScale(upd.TablePath) == 0.8
            && !File.Exists(VpxGraphics.TableIniPath(old.TablePath)),
        "update keeps the table's own VPX settings (VR height, render scale) under its new file name"
    );
    Check(
        us.DmdFixDeclined.SequenceEqual([upd.TablePath])
            && AppSettings.LoadFrom(us.SourcePath!).DmdFixDeclined.SequenceEqual([upd.TablePath]),
        "update keeps \"don't ask again\" for the PuP DMD fix, and saves it"
    );
    var updB2s = Backglasses.PathFor(upd);
    Check(
        File.Exists(updB2s)
            && File.ReadAllText(updB2s) == "mine"
            && !File.Exists(Backglasses.PathFor(old))
            && upd.InstallNote == null
            && Backglasses.StateOf(upd).Tracked
                is { FileId: "b2s1", Folder: "Upd Table v1.1.directb2s" }
            && TableInstaller
                .Scan(us)
                .FirstOrDefault(t => t.TablePath == upd.TablePath)
                ?.Manifest.Backglass?.Folder == "Upd Table v1.1.directb2s",
        "update renames your backglass to the new file name and keeps tracking it"
    );

    // Reinstalling the same file, whose download brings a backglass of its own: the one you chose stays.
    var p11b = Path.Combine(root, "upd11b.zip");
    using (var z = ZipFile.Open(p11b, ZipArchiveMode.Create))
    {
        z.CreateEntry("Upd Table v1.1.vpx");
        using var w = new StreamWriter(z.CreateEntry("Upd Table v1.1.directb2s").Open());
        w.Write("pack");
    }
    var reinst = await TableInstaller.InstallAsync(
        p11b,
        ug,
        v11,
        us,
        _ => { },
        CancellationToken.None,
        upd
    );
    Check(
        File.ReadAllText(Backglasses.PathFor(reinst)) == "mine"
            && Backglasses.StateOf(reinst).Tracked is { FileId: "b2s1" },
        "reinstall keeps the backglass you chose over the one the download brings"
    );

    // The new download brought an .ini of its own: the author's settings stay, except your render scale and where
    // you put the table in VR; your other settings fill in what it doesn't set; nothing outside a [section] is copied.
    var iniDir = Path.Combine(root, "ini-merge");
    Directory.CreateDirectory(iniDir);
    var iniOld = Path.Combine(iniDir, "T v1.vpx");
    var iniNew = Path.Combine(iniDir, "T v2.vpx");
    File.WriteAllText(VpxGraphics.TableIniPath(iniOld), "Stray = 1\n");
    VrFit.WriteTableHeight(iniOld, 5);
    VpxGraphics.WriteTableScale(iniOld, 1.0);
    IniFile.Set(VpxGraphics.TableIniPath(iniOld), "TableOverride", "Difficulty", "70");
    IniFile.Set(VpxGraphics.TableIniPath(iniOld), "TableOverride", "MusicVolume", "40");
    VpxGraphics.WriteTableScale(iniNew, 0.5);
    VrFit.WriteTableHeight(iniNew, 20);
    IniFile.Set(VpxGraphics.TableIniPath(iniNew), "TableOverride", "Difficulty", "30");
    TableInstaller.KeepTableSettings(iniOld, iniNew, us);
    var merged = IniFile.Read(VpxGraphics.TableIniPath(iniNew));
    Check(
        VpxGraphics.ReadTableScale(iniNew) == 1.0
            && VrFit.ReadTableHeight(iniNew) == 5
            && !File.Exists(VpxGraphics.TableIniPath(iniOld)),
        "update with the table's own .ini: your render scale and VR height win"
    );
    Check(
        merged.GetValueOrDefault(("TableOverride", "Difficulty")) == "30"
            && merged.GetValueOrDefault(("TableOverride", "MusicVolume")) == "40",
        "update with the table's own .ini: the author's settings stay, yours fill in the rest"
    );
    Check(
        !File.ReadAllText(VpxGraphics.TableIniPath(iniNew)).Contains("[]")
            && !merged.ContainsKey(("", "Stray")),
        "update with the table's own .ini: nothing outside a [section] is copied"
    );
    Check(
        TableUpdates.Find(TableInstaller.Scan(us).Where(t => t.IsVpx), [ug]).Count == 0,
        "no update left after updating"
    );
}

Check(
    BamCheck.ParseLatest("<p>BAM version: v.1.5-412</p>") == "1.5-412",
    "reads BAM version from ravarcade.pl format"
);
var bamLive = await BamCheck.LatestAsync(CancellationToken.None);
Console.WriteLine($"latest BAM (ravarcade.pl): {bamLive}");
Check(bamLive != null, "reads the live BAM version");

// UEVR's releases, in the shape GitHub's API returns them (newest first; nightlies are pre-releases).
{
    const string uevrJson = """
        [
          {"tag_name":"nightly-01090","draft":false,"prerelease":true,
           "assets":[{"name":"UEVR.zip","browser_download_url":"https://github.com/praydog/UEVR-nightly/releases/download/nightly-01090/UEVR.zip","size":9100000}]},
          {"tag_name":"1.06","draft":true,"prerelease":false,
           "assets":[{"name":"UEVR.zip","browser_download_url":"https://github.com/praydog/UEVR/releases/download/1.06/UEVR.zip","size":9000000}]},
          {"tag_name":"1.05","draft":false,"prerelease":false,
           "assets":[{"name":"UEVR-src.zip","browser_download_url":"https://github.com/praydog/UEVR/releases/download/1.05/UEVR-src.zip","size":1},
                     {"name":"UEVR.zip","browser_download_url":"https://github.com/praydog/UEVR/releases/download/1.05/UEVR.zip","size":8800000}]}
        ]
        """;
    var uevrParsed = UevrSetup.ParseLatest(uevrJson);
    Check(
        uevrParsed is { Tag: "1.05", Size: 8800000 }
            && uevrParsed.Url.EndsWith("/1.05/UEVR.zip")
            && UevrSetup.ParseLatest("[]") == null,
        "UEVR: the newest stable release's UEVR.zip; pre-releases and drafts skipped"
    );
}

await Live(
    "finds the latest UEVR release",
    async () =>
    {
        var uevrRel = await UevrSetup.FindLatestAsync(CancellationToken.None);
        Console.WriteLine($"latest UEVR: {uevrRel?.Tag} {uevrRel?.Size / 1_048_576} MB");
        Check(uevrRel?.Url.EndsWith("/UEVR.zip") == true, "finds the latest UEVR release");
    }
);

// ---- ROMs ----
{
    // cGameName found even when it straddles the 4 MB read-chunk boundary.
    var vpxPath = Path.Combine(root, "rom-detect.vpx");
    var script = "Const cGameName = \"mm_109c\"";
    using (var f = File.Create(vpxPath))
    {
        f.Write(new byte[(4 << 20) - 10]);
        f.Write(System.Text.Encoding.ASCII.GetBytes(script));
        f.Write(new byte[1000]);
    }
    Check(
        RomDetector.FromVpx(vpxPath) == "mm_109c",
        "reads cGameName from the table script (across a chunk boundary)"
    );
    Check(RomDetector.FromScript("x = 1") == null, "no cGameName → no ROM");
    Check(
        RomDetector.FromScript(
            "dim x\r\n'Const cGameName = \"mm_10\" 'official\r\n'Const cGameName=\"mm_109b\"\r\nConst cGameName=\"mm_109c\" 'profanity\r\n"
        ) == "mm_109c"
            && RomDetector.FromScript(
                "'Const cGameName = \"mtl_180hc\"\t' LE\r\n\tConst cGameName = \"mtl_180h\"\t' LE\r"
            ) == "mtl_180h",
        "commented-out cGameName lines are skipped (Medieval Madness, Metallica)"
    );
    Check(
        RomDetector
            .AliasTargetsIn(
                "Const cGameName = \"afm_113b_me\"\r\nEnsureVPMAlias cGameName, \"afm_113b\"\r\n' alias \"not_this\"\r\n"
            )
            .SequenceEqual(["afm_113b"]),
        "alias target read from the script (Mass Effect), not from comments"
    );

    // Alias file, Serum folder and parent sets
    var rq = Path.Combine(root, "romreq", "Mass Effect (Original 2026)");
    Directory.CreateDirectory(Path.Combine(rq, "altcolor", "afm_113b_me"));
    File.WriteAllText(Path.Combine(rq, "altcolor", "afm_113b_me", "afm_113b_me.cROMc"), "x");
    AltPacks.FixLayout(rq);
    Check(
        File.Exists(Path.Combine(rq, "serum", "afm_113b_me", "afm_113b_me.cROMc"))
            && !Directory.Exists(Path.Combine(rq, "altcolor")),
        "Serum colorization moved from altcolor\\ to serum\\ (where VPX 10.8.1 looks)"
    );
    RomRequirements.WriteAlias(Path.Combine(rq, "pinmame"), "afm_113b_me", "afm_113b");
    RomRequirements.WriteAlias(Path.Combine(rq, "pinmame"), "afm_113b_me", "afm_113b");
    Check(
        File.ReadAllLines(Path.Combine(rq, "pinmame", "alias.txt"))
            .SequenceEqual(["afm_113b_me,afm_113b"]),
        "alias.txt gets the line once"
    );
    var rqTable = new InstalledTable(
        new TableManifest { RomNames = ["afm_113b"], RomParents = ["afm_113"] },
        Path.Combine(rq, "x.vpx"),
        rq
    );
    Directory.CreateDirectory(Path.Combine(rq, "pinmame", "roms"));
    Check(rqTable.MissingRoms.SequenceEqual(["afm_113b"]), "missing ROM first");
    File.WriteAllText(Path.Combine(rq, "pinmame", "roms", "afm_113b.zip"), "x");
    Check(rqTable.MissingRoms.SequenceEqual(["afm_113"]), "then the parent set a clone needs");
    File.WriteAllText(Path.Combine(rq, "pinmame", "roms", "afm_113.zip"), "x");
    Check(rqTable.MissingRoms.Count == 0, "complete once both are there");

    // Stern's game code site: results from the page's JSON, matched to PinMAME's description.
    var sternPage =
        """<script>var x={"posts":[{"title":"Avatar LE 1.20 Game Code","download_type":"link","download_file":"","download_link":"https:\/\/f002.backblazeb2.com\/file\/gamecode\/AV_PRE_english.zip"},{"title":"Avatar Pro 2.00 Game Code Read Me","download_type":"file","download_file":"https:\/\/wp.sternpinball.com\/r.txt","download_link":""},{"title":"Avatar Pro 2.00 Game Code","download_type":"link","download_file":"","download_link":"https:\/\/f002.backblazeb2.com\/file\/gamecode\/AVenglish02.zip"},{"title":"Avatar Pro 1.10 Game Code","download_type":"link","download_file":"","download_link":"https:\/\/f002.backblazeb2.com\/file\/gamecode\/AVenglish.zip"}]}</script>""";
    var sternCodes = SternGameCode.ParseResults(sternPage);
    Check(
        sternCodes.Count == 3 && !sternCodes.Any(c => c.Title.Contains("Read Me")),
        "Stern: reads the game code list, skips read-me files"
    );
    Check(
        SternGameCode
            .Rank(sternCodes, "Avatar (V2.0)")
            .Select(c => c.Url)
            .SequenceEqual(["https://f002.backblazeb2.com/file/gamecode/AVenglish02.zip"]),
        "Stern: Avatar (V2.0) → the Pro 2.00 file"
    );
    Check(
        SternGameCode.Rank(sternCodes, "Avatar Limited Edition (V1.2)").First().Title
            == "Avatar LE 1.20 Game Code",
        "Stern: LE ROM (…h) → the LE file"
    );
    Check(
        SternGameCode.Rank(sternCodes, "Avatar (V3.1)").Count == 0,
        "Stern: no file of that version → nothing tried"
    );
    Check(
        SternGameCode
            .Rank(
                [new SternCode("The Lord of the Rings 10.0 Game Code", "https://x/lotr.zip")],
                "Lord of the Rings, The (10.00)"
            )
            .Count == 1,
        "Stern: 10.0 matches PinMAME's 10.00"
    );

    // VPX's own PinMAME, when installed on this PC: clone/parent facts straight from it.
    var realSettings = AppSettings.Load();
    if (File.Exists(RomAudio.PinmameDll(realSettings)))
    {
        var fam = PinmameInfo.Family(realSettings, Path.Combine(rq, "pinmame"), "afm_113b");
        Check(
            fam.Select(g => g.Name).SequenceEqual(["afm_113b", "afm_113"]),
            "PinMAME: afm_113b is a clone of afm_113"
        );
        Check(
            PinmameInfo.Get(realSettings, Path.Combine(rq, "pinmame"), "afm_113b_me")
                is { Name: "afm_113b" },
            "PinMAME follows the table's alias.txt"
        );
        Check(
            PinmameInfo.Get(realSettings, Path.Combine(root, "nowhere"), "not_a_rom_xyz") == null,
            "unknown names aren't games"
        );
    }
    else
    {
        Console.WriteLine("SKIP  PinMAME checks (VPX isn't installed here)");
    }

    var rt = new InstalledTable(
        new TableManifest { Engine = TableManifest.Vpx, RomNames = ["mm_109", "mm_109c"] },
        Path.Combine(root, "romtable", "t.vpx"),
        Path.Combine(root, "romtable")
    );
    Directory.CreateDirectory(rt.Folder);
    Check(rt.MissingRoms.Count == 2, "no ROM yet: any of VPS's candidates will do");

    // The download is the ROM itself, under a different name.
    var plain = Path.Combine(root, "Medieval Madness 1.09c.zip");
    using (var z = ZipFile.Open(plain, ZipArchiveMode.Create))
    {
        z.CreateEntry("mm_109c.u6");
    }

    var placed = RomInstaller.Install(plain, rt, "mm_109c");
    Check(
        placed.Count == 1
            && Path.GetFileName(placed[0]) == "mm_109c.zip"
            && rt.MissingRoms.Count == 0,
        "ROM download saved as pinmame/roms/<rom>.zip; table no longer needs one"
    );

    // A pack with several ROM zips inside: only the one asked for is installed.
    var rt2 = rt with
    {
        Folder = Path.Combine(root, "romtable2"),
    };
    var pack2 = Path.Combine(root, "rom-pack.zip");
    using (var z = ZipFile.Open(pack2, ZipArchiveMode.Create))
    {
        foreach (var n in new[] { "mm_109.zip", "mm_109c.zip" })
        {
            using (var e = z.CreateEntry(n).Open())
            {
                e.Write([1, 2, 3]);
            }
        }
    }
    var placed2 = RomInstaller.Install(pack2, rt2, "mm_109c");
    Check(
        placed2.Select(Path.GetFileName).SequenceEqual(["mm_109c.zip"]),
        "ROM pack: installs only the requested ROM"
    );

    // Table install narrows VPS's ROM list to the one the script names.
    var rs = new AppSettings
    {
        TablesDir = Path.Combine(root, "rom-tables"),
        VpxDir = Path.Combine(root, "vpx"),
    };
    var rg = new VpsGame
    {
        Id = "g3",
        Name = "Rom Table",
        Manufacturer = "Williams",
        Year = 1997,
        RomFiles =
        [
            new VpsFile { Version = "mm_109" },
            new VpsFile { Version = "mm_109c" },
            new VpsFile { Version = "mm_10" },
        ],
    };
    var rpack = Path.Combine(root, "romtable-pack.zip");
    using (var z = ZipFile.Open(rpack, ZipArchiveMode.Create))
    using (var e = new StreamWriter(z.CreateEntry("Rom Table.vpx").Open()))
    {
        e.Write(
            "...binary...Const cGameName = \"mm_109c\"...LoadVPM \"01560000\", \"WPC.VBS\", 3.26..."
        );
    }

    var rinst = await TableInstaller.InstallAsync(
        rpack,
        rg,
        new VpsTableFile { Id = "t3", TableFormat = "VPX" },
        rs,
        _ => { },
        CancellationToken.None
    );
    Check(
        rinst.Manifest.RomNames.SequenceEqual(["mm_109c"]),
        "install records the exact ROM from the script"
    );
}

// ---- Headset check (against this PC's real OpenXR runtime) ----
{
    var real = AppSettings.Load();
    var hsNow = await HeadsetCheck.CheckAsync(real, TimeSpan.FromSeconds(20));
    Console.WriteLine(
        $"   this PC: loader {HeadsetCheck.FindLoader(real) ?? "none"}; headset check → {hsNow.State} ({hsNow.Detail})"
    );
    Check(
        HeadsetCheck.FindLoader(real) == null || hsNow.State != HeadsetState.Unknown,
        "headset check gets a real answer from the VR runtime"
    );
    var none = await HeadsetCheck.CheckAsync(
        new AppSettings { VpxDir = Path.Combine(root, "nothing"), UevrDir = "" },
        TimeSpan.FromSeconds(5)
    );
    Check(none.State == HeadsetState.Unknown, "no OpenXR loader → don't block the launch");
}

// ---- Pinball M ----
Check(
    Engines.For(TableManifest.PinballM) is PinballMUevrEngine pm
        && !pm.ManagesFiles
        && pm.Game.SteamAppId == "2337640",
    "Pinball M engine registered (Steam 2337640, store-owned)"
);
Check(
    PfxSetup.ParseEpicManifest(
        """{"DisplayName":"Pinball FX Midnight","InstallLocation":"E:\\M","CatalogNamespace":"a","CatalogItemId":"b","AppName":"c"}""",
        ZenGames.PinballM
    ) != null
        && PfxSetup.ParseEpicManifest(
            """{"DisplayName":"Pinball FX Midnight","InstallLocation":"E:\\M"}"""
        ) == null,
    "Epic 'Pinball FX Midnight' is Pinball M, not Pinball FX"
);
{
    var zenDir = Path.Combine(root, "zen", "Pinball M");
    Directory.CreateDirectory(Path.Combine(zenDir, "PinballM", "Binaries", "Win64"));
    File.WriteAllText(
        Path.Combine(zenDir, "PinballM", "Binaries", "Win64", "PinballM-Win64-Shipping.exe"),
        ""
    );
    Check(
        PfxSetup.FindShippingExe(zenDir) == "PinballM-Win64-Shipping",
        "reads the game's process name from Binaries\\Win64"
    );
}
var pmDetected = PfxSetup.Detect(ZenGames.PinballM);
Console.WriteLine(
    $"   this PC: Pinball M {(pmDetected == null ? "not installed" : $"found ({pmDetected.Store}) at {pmDetected.InstallDir}, process {PfxSetup.ResolveProcessName(ZenGames.PinballM)}")}"
);

// ---- Favourites and play stats (shared by the manager and the lobby) ----
{
    var sp = Path.Combine(root, "stats", "play-stats.json");
    var tA = Path.Combine(root, "A.vpx");
    var tB = Path.Combine(root, "B.vpx");
    var tC = Path.Combine(root, "C.vpx");
    PlayStats.Mutate(
        s =>
        {
            s.RecordPlay(tA, DateTime.Now.AddHours(-3));
            s.RecordPlay(tA, DateTime.Now.AddHours(-2));
            s.RecordPlay(tB, DateTime.Now.AddHours(-1));
            s.SetFavourite(tC, true);
        },
        sp
    );
    var st = PlayStats.Load(sp);
    Check(
        st.MostPlayed().SequenceEqual([tA, tB])
            && st.Recent().SequenceEqual([tB, tA])
            && st.Favourites().SequenceEqual([tC]),
        "most played / recently played / favourites"
    );
    Check(st.IsFavourite(tC.ToUpperInvariant()), "table paths compare case-insensitively");

    // Several processes counting at once (manager + lobby launcher) mustn't lose plays.
    await Task.WhenAll(
        Enumerable
            .Range(0, 20)
            .Select(_ => Task.Run(() => PlayStats.Mutate(s => s.RecordPlay(tB, DateTime.Now), sp)))
    );
    Check(
        PlayStats.Load(sp).PlaysOf(tB) == 21,
        "concurrent play counting loses nothing (21 plays)"
    );
    PlayStats.Mutate(s => s.AddTime(tB, TimeSpan.FromMinutes(90)), sp);
    Check(Math.Abs(PlayStats.Load(sp).MinutesOf(tB) - 90) < 0.01, "time played adds up");

    // An old lobby-state.json with favourites/recent moves them into the shared stats.
    var legacyDir = Path.Combine(root, "legacy");
    Directory.CreateDirectory(legacyDir);
    var legacy = Path.Combine(legacyDir, "lobby-state.json");
    File.WriteAllText(
        legacy,
        $$"""{"Favourites":[{{JsonEsc(tA)}}],"Recent":[{{JsonEsc(tB)}},{{JsonEsc(tA)}}],"Filter":"Favourites","View":"wall","HeightOffset":0.05}"""
    );
    var migrated = LobbyState.Load(legacy);
    Check(
        migrated.IsFavourite(tA)
            && migrated.Recent.SequenceEqual([tB, tA])
            && migrated.View == "wall",
        "old lobby favourites and recents carried over"
    );
    Check(
        !File.ReadAllText(legacy).Contains("\"Favourites\":")
            && !File.ReadAllText(legacy).Contains("\"Recent\":")
            && PlayStats.Load(Path.Combine(legacyDir, "play-stats.json")).IsFavourite(tA),
        "lobby-state.json no longer keeps its own favourites"
    );
    Check(
        LobbyNav.Filters.Contains("Most played") && LobbyNav.Filters.Contains("Pinball M"),
        "lobby has Most played and Pinball M filters"
    );
}

// ---- Pinball settings for UEVR (run on a copy of this PC's real Pinball M profile when there is one) ----
{
    var dir = Path.Combine(root, "uevr");
    Directory.CreateDirectory(dir);
    var cfg = Path.Combine(dir, "config.txt");
    var bak = Path.Combine(dir, "config.vrtm-original.txt");
    var real = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "UnrealVRMod",
        "PinballM-Win64-Shipping",
        "config.txt"
    );
    if (File.Exists(real))
    {
        File.Copy(real, cfg);
    }
    else
    {
        File.WriteAllLines(
            cfg,
            [
                "Frontend_RequestedRuntime=openvr_api.dll",
                "VR_DecoupledPitch=false",
                "VR_ControllersAllowed=true",
                "UI_Distance=2.000000",
                "VR_SnapTurn=false",
            ]
        );
    }

    Console.WriteLine(
        $"   UEVR profile test using {(File.Exists(real) ? "a copy of this PC's Pinball M profile" : "a sample profile")}"
    );

    var before = File.ReadAllLines(cfg)
        .Where(l => l.Contains('='))
        .ToDictionary(l => l[..l.IndexOf('=')], l => l[(l.IndexOf('=') + 1)..]);
    var r1 = UevrPinballProfile.ApplyTo(cfg, bak);
    var after = File.ReadAllLines(cfg)
        .Where(l => l.Contains('='))
        .ToDictionary(l => l[..l.IndexOf('=')], l => l[(l.IndexOf('=') + 1)..]);
    var ours = UevrPinballProfile.Settings.Select(s => s.Key).ToHashSet();
    Check(
        r1.BackedUp && File.ReadAllLines(bak).Where(l => l.Contains('=')).Count() == before.Count,
        "first apply backs up the original profile"
    );
    Check(
        UevrPinballProfile.Settings.All(s => after[s.Key] == s.Value),
        "all pinball settings written"
    );
    Check(
        before
            .Where(kv => !ours.Contains(kv.Key))
            .All(kv => after.TryGetValue(kv.Key, out var v) && v == kv.Value)
            && after.Count == before.Keys.Union(ours).Count(),
        "every other UEVR setting left exactly as it was"
    );
    var r2 = UevrPinballProfile.ApplyTo(cfg, bak);
    Check(
        !r2.BackedUp && r2.Changed.Count == 0,
        "second apply changes nothing and keeps the first backup"
    );
    Check(
        UevrPinballProfile.RuntimeFrom(cfg)
            == (
                before.GetValueOrDefault("Frontend_RequestedRuntime", "").Contains("openxr")
                    ? "OpenXR"
                    : "OpenVR"
            ),
        "reads which runtime UEVR's injector last used"
    );
    Check(
        SteamVrSession.Needed("OpenVR", false)
            && SteamVrSession.Needed("OpenXR", true)
            && !SteamVrSession.Needed("OpenXR", false)
            && !SteamVrSession.Needed(null, true),
        "SteamVR is started only for OpenVR, or OpenXR with SteamVR as the active runtime"
    );
    {
        var uc = Path.Combine(Path.GetDirectoryName(cfg)!, "user.config");
        File.WriteAllText(
            uc,
            "<configuration><userSettings><UEVR.MainWindowSettings>"
                + "<setting name=\"OpenXRRadio\" serializeAs=\"String\"><value>False</value></setting>"
                + "<setting name=\"OpenVRRadio\" serializeAs=\"String\"><value>True</value></setting>"
                + "<setting name=\"NullifyVRPluginsCheckbox\" serializeAs=\"String\"><value>True</value></setting>"
                + "</UEVR.MainWindowSettings></userSettings></configuration>"
        );
        UevrPinballProfile.SetInjectorRuntime(uc, "OpenXR");
        UevrPinballProfile.SetConfigRuntime(cfg, "OpenXR");
        var xml = File.ReadAllText(uc);
        Check(
            xml.Contains("name=\"OpenXRRadio\"")
                && System.Text.RegularExpressions.Regex.IsMatch(
                    xml,
                    "OpenXRRadio[^<]*<value>True</value>"
                )
                && System.Text.RegularExpressions.Regex.IsMatch(
                    xml,
                    "OpenVRRadio[^<]*<value>False</value>"
                )
                && xml.Contains("NullifyVRPluginsCheckbox")
                && UevrPinballProfile.RuntimeFrom(cfg) == "OpenXR",
            "choosing OpenXR in Setup sets the injector's radio buttons and the game's runtime, leaving its other settings alone"
        );
    }
    {
        static LoadSample At(int readMb, int memoryMb) =>
            new(readMb * 1024L * 1024, memoryMb * 1024L * 1024);
        Check(
            !GameReadiness.IsSettled([At(0, 500), At(300, 900), At(600, 1400), At(900, 1900)])
                && !GameReadiness.IsSettled([At(900, 1900), At(900, 1900), At(900, 1900)])
                && !GameReadiness.IsSettled([
                    At(900, 1900),
                    At(900, 2100),
                    At(901, 2101),
                    At(901, 2101),
                ])
                && GameReadiness.IsSettled([
                    At(900, 1900),
                    At(901, 1905),
                    At(901, 1902),
                    At(902, 1903),
                ]),
            "a game counts as loaded only after three quiet seconds of disk and memory"
        );
    }
    {
        var profileDir = Path.Combine(Path.GetDirectoryName(cfg)!, "profile");
        var script = Path.Combine(profileDir, "scripts", ZenScripts.CameraScript);
        ZenScripts.Apply(profileDir, true);
        var plain = ZenScripts.CameraScriptText(new ZenCamera(), false);
        var installed = File.ReadAllText(script) == plain;
        Check(
            !System.Text.RegularExpressions.Regex.IsMatch(
                ZenScripts.CameraScriptText(),
                @"\b(json|fs|io)\."
            ),
            "the camera script uses only what UEVR 1.05 gives a script (no json or files)"
        );
        File.WriteAllText(script, "-- edited");
        File.WriteAllText(Path.Combine(profileDir, "scripts", "mine.lua"), "-- mine");
        ZenScripts.Apply(profileDir, true);
        var replaced =
            File.ReadAllText(script) == plain && File.ReadAllText(script + ".bak") == "-- edited";
        ZenScripts.Apply(profileDir, false);
        Check(
            installed
                && replaced
                && !File.Exists(script)
                && File.Exists(Path.Combine(profileDir, "scripts", "mine.lua")),
            "the camera script is installed, keeps a changed copy, can be removed, and leaves other scripts alone"
        );
    }
    {
        var placed = new ZenCamera
        {
            Mode = "locked",
            Height = -20,
            Turn = 30,
            Forward = 40,
            Side = -10,
        };
        var text = ZenScripts.CameraScriptText(placed, true);
        Check(
            ZenScripts.CameraScriptText(new ZenCamera(), false) == ZenScripts.CameraScriptText()
                && text.Contains("START_SIDE = \"locked\", -20, 30, 40, -10")
                && text.Contains("local KEYBOARD = true"),
            "the saved placement and the keyboard choice are written into the camera script"
        );

        var cameraDir = Path.Combine(Path.GetDirectoryName(cfg)!, "camera");
        var script = Path.Combine(cameraDir, "scripts", ZenScripts.CameraScript);
        ZenScripts.Apply(cameraDir, true);
        ZenScripts.Apply(cameraDir, true, placed, true);
        Check(
            File.ReadAllText(script) == text && !File.Exists(script + ".bak"),
            "a new placement replaces the camera script without keeping a .bak"
        );

        const string line = "[2026-12-13 10:00:00.000] [UnrealVR] [info] [Plugin] VRTM camera: ";
        Check(
            ZenCamera.FromLog(
                line
                    + "cuts, height 10, turn 0, forward 0\r\n"
                    + line
                    + "locked, height -20, turn 390, forward 40, side -10\r\n"
                    + line
                    + "loaded in cuts mode\r\nsomething else\r\n"
            ) == placed
                && ZenCamera.FromLog(line + "loaded in cuts mode") == null
                && ZenCamera.FromLog(line + "spin, height 1, turn 0, forward 0") == null,
            "the last placement in UEVR's log is read, and a session without a button press gives none"
        );

        var settingsPath = Path.Combine(cameraDir, "settings.json");
        var cameraSettings = AppSettings.LoadFrom(settingsPath);
        File.WriteAllText(
            Path.Combine(cameraDir, "log.txt"),
            line + "locked, height -20, turn 30, forward 40, side -10\n"
        );
        ZenCameraStore.ImportFromLog(cameraSettings, ZenGames.PinballFx, cameraDir);
        var imported = ZenCameraStore.Get(AppSettings.LoadFrom(settingsPath), ZenGames.PinballFx);
        var other = ZenCameraStore.Get(cameraSettings, ZenGames.PinballM);
        ZenCameraStore.Set(
            cameraSettings,
            ZenGames.PinballFx,
            new ZenCamera { Height = 50, SavedUtc = DateTime.UtcNow.AddMinutes(1) }
        );
        ZenCameraStore.ImportFromLog(cameraSettings, ZenGames.PinballFx, cameraDir);
        Check(
            imported with { SavedUtc = default } == placed
                && other == new ZenCamera()
                && ZenCameraStore.Get(cameraSettings, ZenGames.PinballFx).Height == 50,
            "the placement is saved for its game, and an older log doesn't undo a change made in Setup"
        );
    }
    Check(
        UevrPinballProfile
            .Settings
            .Any(s => s.Key == "UI_FollowView" && s.Value == "false"),
        "menus are placed in the room, not pinned to the head"
    );
    {
        // DMD and backglass in VR: the game's own cabinet settings are put back as they were.
        var cabRoot = Path.Combine(Path.GetDirectoryName(cfg)!, "cabinet");
        var cabIni = PinballCabinet.SettingsPath(cabRoot, "PinballFX-Win64-Shipping");
        var profile = Path.Combine(cabRoot, "profile");
        var shipped = Path.Combine(cabRoot, UevrPlugins.Panels);
        Directory.CreateDirectory(Path.GetDirectoryName(cabIni)!);
        File.WriteAllText(shipped, "dll");
        var original = "; a real cabinet\r\n[General]\r\nCabinetEnabled=False\r\n";
        File.WriteAllText(cabIni, original);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(cabIni)!, "PFX.png"), "art");
        PinballCabinet.SetUp(cabIni, profile, shipped);
        PinballCabinet.SetUp(cabIni, profile, shipped);
        var on = IniFile.Read(cabIni);
        var turnedOn =
            on[("General", "CabinetEnabled")] == "True"
            && on[("BackglassWindow", "Width")] == "960"
            && on[("DotMatrixWindow", "ExternalDevice")] == "False"
            && File.Exists(UevrPlugins.Installed(profile, UevrPlugins.Panels));
        PinballCabinet.TearDown(cabIni, profile);
        PinballCabinet.TearDown(cabIni, profile);
        Check(
            cabIni.EndsWith(Path.Combine("PinballFX", "Mods", "Cabinet", "Settings.ini"))
                && turnedOn
                && File.ReadAllText(cabIni) == original
                && !File.Exists(UevrPlugins.Installed(profile, UevrPlugins.Panels)),
            "cabinet mode is on for a VR launch, and the player's settings come back byte for byte"
        );
        File.Delete(Path.Combine(Path.GetDirectoryName(cabIni)!, "PFX.png"));
        PinballCabinet.TurnOn(cabIni);
        var noArt = IniFile.Read(cabIni);
        Check(
            noArt[("BackglassWindow", "Enabled")] == "False" && noArt[("DotMatrixWindow", "Enabled")] == "True",
            "without a backglass picture only the DMD window is turned on"
        );
        PinballCabinet.Restore(cabIni);
        File.Delete(cabIni);
        PinballCabinet.TurnOn(cabIni);
        PinballCabinet.Restore(cabIni);
        Check(!File.Exists(cabIni), "a cabinet settings file that wasn't there is taken away again");
    }
    Console.WriteLine(
        $"   pinball settings changed {r1.Changed.Count} of {ours.Count} keys: {string.Join(", ", r1.Changed)}"
    );
}
Console.WriteLine($"   gamepad connected: {Gamepad.IsConnected()?.ToString() ?? "unknown"}");

// ---- ROM sources and tables that don't use PinMAME ----
{
    Check(
        !RomSources.IsUsable(
            "https://sternpinball.com/?post_type=game_code&s=metallica",
            "MTL180LE.BIN"
        )
            && !RomSources.IsUsable(
                "https://wp.sternpinball.com/?post_type=game_code&s=x-men+LE+1.51",
                "xmn_151h"
            )
            && RomSources.IsUsable(
                "https://vpuniverse.com/files/file/5266-metallica-limited-edition-v17/",
                "mtl_170h"
            ),
        "Stern's firmware links aren't offered as ROM downloads"
    );
    Check(
        RomSources.VpuSearchUrl("mtl_180hc")
            == "https://vpuniverse.com/search/?q=mtl_180hc&type=downloads_file",
        "VPUniverse search link for a missing ROM"
    );

    var odir = Path.Combine(root, "orig");
    Directory.CreateDirectory(odir);
    var origVpx = Path.Combine(odir, "orig.vpx");
    File.WriteAllText(
        origVpx,
        "...Const cGameName = \"JAWS_50Th_Anniversary\" ' for high scores ..."
    );
    var pmVpx = Path.Combine(odir, "pm.vpx");
    File.WriteAllText(
        pmVpx,
        "...Const cGameName = \"mtl_180hc\"...LoadVPM \"03060000\", \"sam.VBS\", 3.10..."
    );
    Check(
        RomDetector.Inspect(origVpx) is { NoRomNeeded: true }
            && RomDetector.Inspect(pmVpx)
                is { GameName: "mtl_180hc", UsesPinMame: true, NoRomNeeded: false },
        "tells PinMAME tables from originals that only set cGameName"
    );
    Check(
        !RomDetector.UsesPinMame(
            "Const cGameName = \"dukes\"\r\n' LoadVPM \"01560000\", \"S11.VBS\", 3.26\r\n"
                + "'Set Controller = CreateObject(\"VPinMAME.Controller\")\r\nSub Table1_Init\r\n"
        )
            && RomDetector.UsesPinMame(
                "x = 1\r\n  LoadVPM \"01560000\", \"S11.VBS\", 3.26 ' load it\r\n"
            ),
        "a commented-out LoadVPM doesn't make an original need a ROM"
    );
    // Harry Potter's VR room: all of controller.vbs pasted in, but it only calls LoadController("EM").
    const string controllerVbs =
        "Sub LoadVPM(VPMver, VBSfile, VBSver)\r\n\tLoadController(\"VPM\")\r\nEnd Sub\r\n"
        + "Sub LoadController(TableType)\r\n\tSelect Case TableType\r\n\t\tCase \"VPM\"\r\n"
        + "\tSet Controller = CreateObject(\"VPinMAME.Controller\")\r\n\tEnd Select\r\nEnd Sub\r\n"
        // Its newer layout creates it in a routine of its own.
        + "Sub LoadVPinMAME\r\n\tSet Controller = CreateObject(\"VPinMAME.Controller\")\r\nEnd Sub\r\n";
    Check(
        !RomDetector.UsesPinMame(
            "Const cGameName = \"hpgof\"\r\n"
                + controllerVbs
                + "Sub Table1_Init\r\n\tLoadController(\"EM\")\r\nEnd Sub\r\n"
        )
            && RomDetector.UsesPinMame(
                "Const cGameName = \"totan_14\"\r\n"
                    + controllerVbs
                    + "LoadVPM \"02700000\",\"WPC.vbs\",3.56\r\n"
            )
            && RomDetector.UsesPinMame(
                "Sub Table1_Init\r\n\tSet Controller = CreateObject(\"VPinMAME.Controller\")\r\n"
                    + "\tWith Controller\r\n\t\t.GameName = cGameName\r\n\t\t.Run GetPlayerHWnd\r\n\tEnd With\r\nEnd Sub\r\n"
            )
            // The table's own code calling the lower loaders directly does start PinMAME.
            && RomDetector.UsesPinMame(
                controllerVbs + "Sub Table1_Init\r\n\tLoadController(\"VPM\")\r\nEnd Sub\r\n"
            )
            && RomDetector.UsesPinMame(
                controllerVbs + "Sub Table1_Init\r\n\tLoadVPinMAME\r\nEnd Sub\r\n"
            ),
        "controller.vbs pasted into an original doesn't make it need a ROM; calling LoadVPM does"
    );
    // Get Smart: creates VPinMAME.Controller as a stand-in for B2S, but never gives it a game or runs it.
    Check(
        !RomDetector.UsesPinMame(
            "Const cGameName = \"getsmart\"\r\n"
                + "If B2Son=1 then Set Controller = CreateObject(\"b2s.server\") end if\r\n"
                + "If B2Son=0 then Set Controller = CreateObject(\"VPinMAME.Controller\") end if\r\n"
                + "Sub Table1_Init\r\n\tController.B2SSetData 1, 1\r\nEnd Sub\r\n"
        )
            && RomDetector.UsesPinMame(
                "Set Controller = CreateObject(\"VPinMAME.Controller\")\r\nController.GameName = \"mm_109c\"\r\n"
            ),
        "a VPinMAME.Controller that's never given a game doesn't need a ROM"
    );
    const string createsVpm = "Set Controller = CreateObject(\"VPinMAME.Controller\")\r\n";
    Check(
        // Started without setting .GameName: Controller.Run, a line-leading .Run, or one after a ":" separator.
        RomDetector.UsesPinMame(createsVpm + "Controller.Run GetPlayerHWnd\r\n")
            && RomDetector.UsesPinMame(
                createsVpm + "With Controller\r\n\t.Run GetPlayerHWnd\r\nEnd With\r\n"
            )
            && RomDetector.UsesPinMame(
                createsVpm
                    + "With Controller\r\n\tOn Error Resume Next : .Run GetPlayerHWnd\r\nEnd With\r\n"
            )
            // A commented-out start, or a .Run on some other object, doesn't start it.
            && !RomDetector.UsesPinMame(createsVpm + "' Controller.Run GetPlayerHWnd\r\n")
            && !RomDetector.UsesPinMame(createsVpm + "Sounds.Run\r\n")
            // controller.vbs's loaders create the controller only when called: a table-level .GameName
            // (for B2S or high scores) with no loader call still needs no ROM.
            && !RomDetector.UsesPinMame(
                controllerVbs
                    + "Sub Table1_Init\r\n\tController.GameName = cGameName\r\nEnd Sub\r\n"
            ),
        "a created controller counts once the script runs it, however .Run is written"
    );
    // Dukes of Hazzard runs High Speed's ROM under its own name.
    Check(
        RomDetector
            .AliasTargetsIn(
                "With Controller\r\n.GameName = cGameName\r\n"
                    + ".Games(\"hs_l4\").Settings.Value(\"sound\") = 0\r\n"
                    + "' .Games(\"hs_l3\").Settings.Value(\"sound\") = 0\r\n"
            )
            .SequenceEqual(["hs_l4"]),
        "a .Games(\"rom\") line names the ROM a made-up cGameName stands for"
    );
    // Fallout Vault Edition only says which ROM "fallout" is in its install notes.
    var notedVpx = Path.Combine(odir, "noted.vpx");
    File.WriteAllText(
        notedVpx,
        "' -- add VPMalias :  fallout,swrds_l2\r\n' see Aliases, other,thing\r\n"
            + "const cGameName = \"fallout\" \t' add to VPMAlias.txt... fallout,swrds_l2\r\n"
            + "LoadVPM\"00990300\",\"S11.VBS\",3.10\r\n"
    );
    Check(
        RomDetector.Inspect(notedVpx).AliasTargets.SequenceEqual(["swrds_l2"]),
        "an alias written in the script's install notes for its own cGameName is a ROM to try"
    );
    var bundled = Path.Combine(root, "bundled-rom");
    Directory.CreateDirectory(Path.Combine(bundled, "ROM"));
    File.WriteAllText(Path.Combine(bundled, "ROM", "swrds_l2.zip"), "rom");
    RomRequirements.MoveBundledRoms(bundled);
    Check(
        File.Exists(Path.Combine(bundled, "pinmame", "roms", "swrds_l2.zip"))
            && !Directory.Exists(Path.Combine(bundled, "ROM")),
        "a ROM\\ folder that came with the table is moved into pinmame\\roms"
    );
    Check(
        RomDetector.ControllerRomFromScript(
            "Const cGameName = \"fallout\"\r\nConst cRomName = \"swrds_l2\"\r\nWith Controller\r\n"
                + "  .GameName = cRomName\r\nEnd With\r\n"
        ) == "swrds_l2"
            && RomDetector.ControllerRomFromScript("Controller.GameName = \"nfl\" ' runs NFL's ROM")
                == "nfl"
            && RomDetector.ControllerRomFromScript(
                "Const cGameName = \"mm_109c\"\r\n.GameName = cGameName\r\n"
            ) == null
            && RomDetector.ControllerRomFromScript(
                "Set FlexDMD = CreateObject(\"FlexDMD.FlexDMD\")\r\nFlexDMD.GameName = \"Diablo2\"\r\n"
            ) == null,
        "the ROM the script hands PinMAME beats cGameName (rethemes run another machine's ROM)"
    );
    var reVpx = Path.Combine(odir, "retheme.vpx");
    File.WriteAllText(
        reVpx,
        "Const cGameName = \"fallout\"\r\nLoadVPM \"01560000\", \"S11.VBS\", 3.26\r\n"
            + "Controller.GameName = \"swrds_l2\"\r\n"
    );
    Check(
        RomDetector.Inspect(reVpx) is { GameName: "fallout", RomName: "swrds_l2" }
            && RomDetector.FromVpx(reVpx) == "swrds_l2",
        "a retheme keeps its cGameName for PuP but loads the controller's ROM"
    );
    Check(
        RomRequirements.TaggedNoRom(new TableManifest { Features = ["VR", "no ROM"] })
            && !RomRequirements.TaggedNoRom(new TableManifest { Features = ["VR", "incl. ROM"] }),
        "VPS's \"no ROM\" tag is read from the table's features"
    );

    var os = new AppSettings
    {
        TablesDir = Path.Combine(root, "orig-tables"),
        VpxDir = Path.Combine(root, "vpx"),
    };
    var opack = Path.Combine(root, "orig-pack.zip");
    using (var z = ZipFile.Open(opack, ZipArchiveMode.Create))
    using (var e = new StreamWriter(z.CreateEntry("Jaws.vpx").Open()))
    {
        e.Write("...Const cGameName = \"JAWS_50Th_Anniversary\"...");
    }

    var oinst = await TableInstaller.InstallAsync(
        opack,
        new VpsGame
        {
            Id = "gJ",
            Name = "Jaws",
            Manufacturer = "Original",
            Year = 2025,
        },
        new VpsTableFile { Id = "tJ", TableFormat = "VPX" },
        os,
        _ => { },
        CancellationToken.None
    );
    Check(
        oinst.Manifest.RomNames.Count == 0 && oinst.MissingRoms.Count == 0,
        "an original table installs without a ROM requirement"
    );

    // Read-only look at this PC's real tables, if they're here.
    var mine = AppSettings.Load();
    foreach (
        var name in new[]
        {
            "Jaws (Original 2025)",
            "Metallica (Premium Monsters) (Stern 2013)",
            "Get Smart (Original 2021)",
            "The Dukes of Hazzard (Original 2022)",
        }
    )
    {
        var tblDir = Path.Combine(mine.TablesDir, name);
        var vpx = Directory.Exists(tblDir)
            ? Directory.EnumerateFiles(tblDir, "*.vpx").FirstOrDefault()
            : null;
        if (vpx != null)
        {
            Console.WriteLine($"   this PC: {name}: {RomDetector.Inspect(vpx)}");
        }
    }
}

// ---- Downloads survive closing the app ----
{
    var qPath = Path.Combine(root, "queue", "download-queue.json");
    var q = new PendingDownloads(qPath);
    q.Add(
        new PendingDownload
        {
            Id = "a",
            Title = "Table A",
            GameId = "g1",
            TableFileId = "t1",
        }
    );
    q.Add(
        new PendingDownload
        {
            Id = "b",
            Kind = PendingDownload.RomKind,
            Title = "ROM for B",
            TablePath = @"C:\T\b.vpx",
        }
    );
    q.Remove("a");
    var reopened = new PendingDownloads(qPath);
    Check(
        reopened.Items.Count == 1
            && reopened.Items[0].Id == "b"
            && reopened.Items[0].Kind == PendingDownload.RomKind,
        "unfinished downloads are still in the queue after a restart"
    );
    reopened.Clear();
    Check(new PendingDownloads(qPath).Items.Count == 0, "queue clears once resumed or discarded");
    File.WriteAllText(qPath, "{ not json");
    Check(
        new PendingDownloads(qPath).Items.Count == 0,
        "a damaged queue file starts empty instead of crashing"
    );

    var dl = Path.Combine(root, "downloads-left");
    Directory.CreateDirectory(Path.Combine(dl, "job1"));
    File.WriteAllText(Path.Combine(dl, "job1", "half.zip"), "partial");
    File.WriteAllText(Path.Combine(dl, "loose.tmp"), "x");
    Check(
        PendingDownloads.CleanDownloadsFolder(dl) == 2
            && !Directory.EnumerateFileSystemEntries(dl).Any(),
        "leftover partial downloads are cleared at startup"
    );

    // Half-installed tables: the marker stays until an install completes.
    var hs = new AppSettings
    {
        TablesDir = Path.Combine(root, "half-tables"),
        VpxDir = Path.Combine(root, "vpx"),
    };
    var cutEarly = Path.Combine(hs.TablesDir, "Cut Early (Bally 1980)");
    Directory.CreateDirectory(cutEarly);
    File.WriteAllText(
        Path.Combine(cutEarly, TableInstaller.InstallingMarker),
        System.Text.Json.JsonSerializer.Serialize(
            new InstallMarker("gE", "tE", "Cut Early", DateTime.Now)
        )
    );
    var cutLate = Path.Combine(hs.TablesDir, "Cut Late (Bally 1981)");
    Directory.CreateDirectory(cutLate);
    File.WriteAllText(Path.Combine(cutLate, "Cut Late.vpx"), "half copied");
    File.WriteAllText(
        Path.Combine(cutLate, TableInstaller.InstallingMarker),
        System.Text.Json.JsonSerializer.Serialize(
            new InstallMarker("gL", "tL", "Cut Late", DateTime.Now)
        )
    );
    var halfScan = TableInstaller.Scan(hs).Where(t => t.IsVpx).ToList();
    var early = halfScan.FirstOrDefault(t => t.Folder == cutEarly);
    var late = halfScan.FirstOrDefault(t => t.Folder == cutLate);
    Check(
        early is { IsIncomplete: true }
            && early.IncompleteInstall?.TableFileId == "tE"
            && late is { IsIncomplete: true },
        "half-installed tables are listed as incomplete, with what to reinstall"
    );
    Check(
        !LobbyLibrary.Load(hs).Any(t => t.Id.Contains("Cut ")),
        "the VR lobby leaves half-installed tables out"
    );
    TableInstaller.Remove(early!);
    Check(!Directory.Exists(cutEarly), "a table cut off before its file arrived can be removed");

    var hg = new VpsGame
    {
        Id = "gL",
        Name = "Cut Late",
        Manufacturer = "Bally",
        Year = 1981,
    };
    var hpack = Path.Combine(root, "cut-late.zip");
    using (var z = ZipFile.Open(hpack, ZipArchiveMode.Create))
    {
        z.CreateEntry("Cut Late.vpx");
    }

    var redone = await TableInstaller.InstallAsync(
        hpack,
        hg,
        new VpsTableFile { Id = "tL", TableFormat = "VPX" },
        hs,
        _ => { },
        CancellationToken.None
    );
    Check(
        !redone.IsIncomplete
            && !File.Exists(Path.Combine(cutLate, TableInstaller.InstallingMarker)),
        "reinstalling completes it and clears the marker"
    );
}

foreach (var (ok, name) in LobbyBackglassChecks.Run(root))
{
    Check(ok, name);
}

// The VR lobby's caches move under vr-lobby: cabinets, attract sound, and only the lobby's own files from img-cache
// (pictures from the web, which the manager shares, stay). In a data folder of its own.
{
    var data = Path.Combine(root, "lobby-files-data");
    var was = Environment.GetEnvironmentVariable("VRTM_DATA_DIR");
    Environment.SetEnvironmentVariable("VRTM_DATA_DIR", data);
    try
    {
        Directory.CreateDirectory(Path.Combine(data, "cabinet-cache"));
        Directory.CreateDirectory(Path.Combine(data, "attract-audio"));
        Directory.CreateDirectory(Path.Combine(data, "img-cache"));
        File.WriteAllText(Path.Combine(data, "cabinet-cache", "ABC.cab"), "cab");
        File.WriteAllText(Path.Combine(data, "attract-audio", "afm_113.wav"), "wav");
        foreach (
            var n in new[]
            {
                "vpx-1.img",
                "bgvpx-2.img",
                "bpvpx-3.none",
                "b2s-4.img",
                "b2s-4.grill",
            }
        )
        {
            File.WriteAllText(Path.Combine(data, "img-cache", n), n);
        }
        File.WriteAllText(Path.Combine(data, "img-cache", "0123ABCD.img"), "web"); // a web picture: the manager's too
        var cabinets = VrTableManager.Lobby.LobbyFiles.Cabinets; // asking for a folder moves the old caches first
        var pictures = VrTableManager.Lobby.LobbyFiles.Pictures;
        var audio = VrTableManager.Lobby.LobbyFiles.AttractAudio;
        Check(
            File.ReadAllText(Path.Combine(cabinets, "ABC.cab")) == "cab"
                && File.Exists(Path.Combine(audio, "afm_113.wav"))
                && new[]
                {
                    "vpx-1.img",
                    "bgvpx-2.img",
                    "bpvpx-3.none",
                    "b2s-4.img",
                    "b2s-4.grill",
                }.All(n =>
                    File.Exists(Path.Combine(pictures, n))
                    && !File.Exists(Path.Combine(data, "img-cache", n))
                )
                && File.Exists(Path.Combine(data, "img-cache", "0123ABCD.img"))
                && !File.Exists(Path.Combine(pictures, "0123ABCD.img"))
                && !Directory.Exists(Path.Combine(data, "cabinet-cache"))
                && cabinets.StartsWith(
                    Path.Combine(data, "vr-lobby"),
                    StringComparison.OrdinalIgnoreCase
                )
                && VrTableManager.Lobby.CabinetFiles.DefaultDir == cabinets,
            "VR lobby caches: moved under vr-lobby once (cabinets, attract sound, the lobby's own pictures), web pictures left in img-cache"
        );
    }
    finally
    {
        Environment.SetEnvironmentVariable("VRTM_DATA_DIR", was);
    }
}

foreach (var (ok, name) in LobbyTableCacheChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in HighScoreChecks.Run())
{
    Check(ok, name);
}

foreach (var (ok, name) in RomAudioBatchChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in RomAudioChecks.Run())
{
    Check(ok, name);
}

foreach (var (ok, name) in MediaPackAudioChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in PupPackChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in AltPackChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in BackglassChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in VpxInputChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in VpxKeyMapChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in VrViewChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in VrFitChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in LobbyVideoChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in LoadingWheelChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in LobbyMediaChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in VrDmdFixChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in PinemhiChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in VrBackglassChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in ZenScriptChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in VrRoomSwitchChecks.Run(root))
{
    Check(ok, name);
}
foreach (var (ok, name) in TableMusicChecks.Run(root))
{
    Check(ok, name);
}
foreach (var (ok, name) in LeftoverChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in VpxIniLayersChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in RenameChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in UserArtworkChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in FolderRuleChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in TableFolderChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in TableListChecks.Run())
{
    Check(ok, name);
}

foreach (var (ok, name) in CabinetLobbyChecks.Run())
{
    Check(ok, name);
}

foreach (var (ok, name) in CabinetButtonsChecks.Run())
{
    Check(ok, name);
}

foreach (var (ok, name) in LobbyDofChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in FocusRetryChecks.Run())
{
    Check(ok, name);
}

foreach (var (ok, name) in TableFileMatchChecks.Run())
{
    Check(ok, name);
}

// The real catalog: 24's Side Blade Mod (made from v2.1, Feb 2025) links the 24 entry that's v2.4.1 now (Oct 2026).
if (
    VpsCatalog.LoadCached() is { } remixCatalog
    && remixCatalog.SelectMany(g => g.TableFiles ?? []).FirstOrDefault(f => f.Id == "xRAhLDsJwy")
        is { } sideBlade
)
{
    var sideBlade24 = VpuRemix.BaseOf(sideBlade, remixCatalog);
    Check(
        sideBlade24 is { } b && VpuRemix.Predates(sideBlade, b.File),
        $"remix: 24's Side Blade Mod is older than the catalog's 24 {(sideBlade24 is { } s ? VpuRemix.Describe(s.File) : "?")}, so it's flagged before downloading"
    );
}
else
{
    Console.WriteLine("SKIP  remix: 24's Side Blade Mod (not in the cached catalog)");
}

foreach (var (ok, name) in await VpuRemixChecks.RunAsync(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in LobbyRuntimeChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in LobbyLayoutChecks.Run())
{
    Check(ok, name);
}

foreach (var (ok, name) in TableSearchChecks.Run(games))
{
    Check(ok, name);
}

foreach (var (ok, name) in CollectionsChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in SmartChecks.Run(root))
{
    Check(ok, name);
}

Check(
    LobbyDotnet.HasLobbyRuntime(LobbyDotnet.DotnetRoots()),
    "lobby runtime: found on this PC (the SDK that builds this test includes it)"
);

foreach (var (ok, name) in CatalogLinkChecks.Run(root, games))
{
    Check(ok, name);
}

foreach (var (ok, name) in await VpxInstallChecks.RunAsync(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in await FpSetupChecks.RunAsync(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in RuleSheetChecks.Run(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in await AssistedDownloadChecks.RunAsync(root))
{
    Check(ok, name);
}

foreach (var (ok, name) in await DownloadGateChecks.RunAsync())
{
    Check(ok, name);
}

// ---- VR graphics, logs, storage, backup ----
{
    var gs = new AppSettings
    {
        TablesDir = Path.Combine(root, "gfx-tables"),
        VpxDir = Path.Combine(root, "gfx-vpx"),
    };
    var vrIni = VpxSetup.VrIniPath(gs);
    Check(VpxGraphics.Read(vrIni) == new VpxGraphics(), "no VR ini yet: VPX's defaults");
    VpxSetup.EnsureVrIni(gs);
    VpxGraphics.Performance.Write(vrIni);
    var back = VpxGraphics.Read(vrIni);
    Check(
        back == VpxGraphics.Performance && back.PresetName == "Performance",
        "graphics preset round-trips through the VR ini"
    );
    var text = File.ReadAllText(vrIni);
    Check(
        text.Contains("AAFactor = 1.0")
            && text.Contains("FXAA = 1")
            && text.Contains("ForceBloomOff = 1")
            && text.Contains("AskToTurnOn = 0"),
        "writes VPX's own [Player] keys and keeps [PlayerVR]"
    );
    (VpxGraphics.Balanced with { FpsOverlay = 2 }).Write(vrIni);
    Check(
        VpxGraphics.Read(vrIni).PresetName == "Balanced",
        "the FPS overlay doesn't break preset matching"
    );
    Check(
        VpxGraphics.Read(vrIni) with { Msaa = 3 } is { PresetName: null },
        "changed settings show as custom"
    );

    var gTable = Path.Combine(root, "gfx-tables", "Heavy (Stern 2020)", "Heavy.vpx");
    Directory.CreateDirectory(Path.GetDirectoryName(gTable)!);
    File.WriteAllText(gTable, "x");
    VpxGraphics.WriteTableScale(gTable, 0.8);
    Check(
        VpxGraphics.ReadTableScale(gTable) == 0.8
            && File.ReadAllText(Path.ChangeExtension(gTable, ".ini")).Contains("AAFactor = 0.8"),
        "per-table render scale goes in the table's own .ini"
    );
    VpxGraphics.WriteTableScale(gTable, null);
    Check(VpxGraphics.ReadTableScale(gTable) == null, "clearing it falls back to the global scale");
    Check(
        OpenXrRuntimes.NameFor(
            @"C:\Program Files\Oculus\Support\oculus-runtime\oculus_openxr_64.json"
        ) == "Meta Quest Link"
            && OpenXrRuntimes.NameFor(@"C:\Steam\steamapps\common\SteamVR\steamxr_win64.json")
                == "SteamVR",
        "names OpenXR runtimes"
    );
    Check(OpenXrRuntimes.List().Count(r => r.IsActive) <= 1, "at most one active OpenXR runtime");

    var log = Path.Combine(root, "vpinball.log");
    File.WriteAllLines(
        log,
        [
            "2026-10-18 11:00:00.000 INFO  [Main] [VPApp::InitInstance@332] Starting VPX - old run",
            "2026-10-18 11:00:05.000 ERROR [Main] [Old::Thing@1] old error",
            "2026-10-18 11:00:09.000 INFO  [Main] [WinMain@227] Closing VPX...",
            "2026-10-18 12:00:00.000 INFO  [Main] [VPApp::InitInstance@332] Starting VPX - v10.8.1",
            @"2026-10-18 12:00:00.100 INFO  [Main] [PinTable::LoadGameFromFilename@1419] LoadGameFromFilename C:\T\AFM\afm.vpx",
            "2026-10-18 12:00:01.000 ERROR [1] [Texture::GetRawBitmap@1130] Corrupted file: image 'a' width (2048) does not match the width (1024) of the image datablock.",
            "2026-10-18 12:00:01.000 ERROR [2] [Texture::GetRawBitmap@1130] Corrupted file: image 'b' width (100) does not match the width (50) of the image datablock.",
            "2026-10-18 12:00:02.000 WARN  [RenderThread] [VRDevice::Init@1] xrGetSystem failed: XR_ERROR_FORM_FACTOR_UNAVAILABLE",
        ]
    );
    var session = VpxLog.LastSession(log);
    Check(
        session is { ClosedCleanly: false, Table: @"C:\T\AFM\afm.vpx" }
            && session.Started == new DateTime(2026, 10, 18, 12, 0, 0),
        "log: last run only, its table, and that it didn't close normally"
    );
    Check(
        session!.Problems.Count == 2 && !session.Problems.Any(p => p.Contains("old error")),
        "log: repeated errors collapse; earlier runs ignored"
    );
    Check(
        session.Hints.Any(h => h.Contains("headset wasn't connected")),
        "log: explains a missing headset"
    );

    // Big Trouble in Little China, played with no headset and left after a few seconds (lines from a real log).
    var btilc = Path.Combine(root, "btilc", "BTILC.vpx");
    Directory.CreateDirectory(Path.GetDirectoryName(btilc)!);
    File.WriteAllLines(
        log,
        [
            "2026-11-04 17:31:09.000 INFO  [Main] [VPApp::InitInstance@332] Starting VPX - v10.8.1",
            $"2026-11-04 17:31:09.100 INFO  [Main] [PinTable::LoadGameFromFilename@1419] LoadGameFromFilename {btilc}",
            "2026-11-04 17:31:10.621 ERROR [Main] [VRDevice::SetupHMD@451] ERROR: OPENXR: -35 (XR_ERROR_FORM_FACTOR_UNAVAILABLE) Failed to get SystemID.",
            "2026-11-04 17:31:11.635 ERROR [Main] [VRDevice::~VRDevice@321] ERROR: OPENXR: -12 (XR_ERROR_HANDLE_INVALID) Failed to destroy Space.",
            "2026-11-04 17:31:12.956 ERROR [Main] [PinMAME:PinMAMEPluginLoad::<lambda_3>::operator ()@475] PinMAME path is not defined.",
            "2026-11-04 17:31:13.010 ERROR [Main] [PUP:PUP::PUPManager::LoadPlaylists@313] Duplicate playlist: playlist=folder=PuPOverlays, description=",
            "2026-11-04 17:31:13.011 ERROR [Main] [PUP:PUP::PUPPlaylist::CreateFromCSV@88] Playlist folder not found: Tilt",
            @"2026-11-04 17:31:13.016 ERROR [Main] [PUP:PUP::PUPLabel::SetCaption@233] Image not found, hiding label: screen=5, label=BGlass, path=PuPOverlays\\Card0.png",
            "2026-11-04 17:31:17.957 INFO  [Main] [WinMain@227] Closing VPX...",
        ]
    );
    var quickExit = VpxLog.LastSession(log)!;
    Check(
        quickExit.ClosedCleanly
            && quickExit.Problems.Count == 0
            && quickExit.Harmless.Count == 6
            && quickExit.Hints.Count == 1
            && quickExit.Hints[0].Contains("headset wasn't connected"),
        $"log: a PuP pack's missing files, OpenXR clean-up with no headset and an original's missing pinmame folder are harmless; only the headset hint is left ({string.Join(" | ", quickExit.Problems)})"
    );
    Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(btilc)!, "pinmame"));
    Check(
        VpxLog.LastSession(log)!.Problems.Any(p => p.StartsWith("PinMAME path is not defined")),
        "log: the PinMAME path error still counts for a table that has a pinmame folder"
    );

    var cacheDir = Path.Combine(Path.GetDirectoryName(gTable)!, "cache", "Heavy");
    Directory.CreateDirectory(cacheDir);
    File.WriteAllBytes(Path.Combine(cacheDir, "tex.bin"), new byte[5000]);
    var cacheEntry = AppFolders.Survey(gs).Single(e => e.Name == "VPX texture caches");
    Check(
        cacheEntry.Paths.Contains(Path.Combine(Path.GetDirectoryName(gTable)!, "cache"))
            && cacheEntry.Bytes >= 5000,
        "storage finds per-table texture caches"
    );
    Check(
        !AppFolders
            .Survey(gs)
            .Any(e => e.Name.Equals("Sign-in browser", StringComparison.OrdinalIgnoreCase)),
        "storage does not show the sign-in browser profile"
    );
    var freed = AppFolders.Clear(
        cacheEntry with
        {
            Paths = [Path.Combine(Path.GetDirectoryName(gTable)!, "cache")],
        }
    );
    Check(
        freed >= 5000 && !File.Exists(Path.Combine(cacheDir, "tex.bin")) && File.Exists(gTable),
        "clearing a cache keeps the table"
    );
    Check(
        DiskUsage.Format(1536L * 1024 * 1024) == "1.5 GB"
            && DiskUsage.Format(5 * 1048576) == "5 MB",
        "sizes read nicely"
    );

    // Backup: table settings and high scores in, nothing else from the table folder.
    var nv = Path.Combine(Path.GetDirectoryName(gTable)!, "pinmame", "nvram", "heavy.nv");
    Directory.CreateDirectory(Path.GetDirectoryName(nv)!);
    File.WriteAllBytes(nv, [1, 2, 3]);
    VpxGraphics.WriteTableScale(gTable, 0.7);
    var zipPath = Path.Combine(root, "backup.zip");
    var made = Backup.Create(zipPath, gs);
    using (var z = ZipFile.OpenRead(zipPath))
    {
        var names = z.Entries.Select(e => e.FullName).ToList();
        Check(
            names.Contains("tables/Heavy (Stern 2020)/pinmame/nvram/heavy.nv")
                && names.Contains("tables/Heavy (Stern 2020)/Heavy.ini")
                && names.Contains("vpx/VrTableManager-VR.ini")
                && !names.Any(n => n.EndsWith(".vpx")),
            $"backup has scores and settings, not tables ({made.Files} files)"
        );
    }
    File.Delete(nv);
    // Restore only the table part into this test's folder (the app/ part would write to the real data folder).
    var tablesOnly = Path.Combine(root, "tables-only.zip");
    using (var src2 = ZipFile.OpenRead(zipPath))
    using (var dst = ZipFile.Open(tablesOnly, ZipArchiveMode.Create))
    {
        foreach (var e in src2.Entries.Where(e => e.FullName.StartsWith("tables/")))
        {
            using var from = e.Open();
            using var to = dst.CreateEntry(e.FullName).Open();
            from.CopyTo(to);
        }
        dst.CreateEntry("tables/Not Installed (Bally 1990)/x.ini");
        dst.CreateEntry("tables/../../escaped.ini");
    }
    var restored = Backup.Restore(tablesOnly, gs);
    Check(
        File.ReadAllBytes(nv).SequenceEqual(new byte[] { 1, 2, 3 }),
        "restore puts high scores back"
    );
    Check(
        restored.Skipped.Contains("Not Installed (Bally 1990)")
            && !File.Exists(Path.Combine(root, "..", "escaped.ini")),
        "restore skips tables that aren't installed and paths outside the folder"
    );
}

static string JsonEsc(string s) => System.Text.Json.JsonSerializer.Serialize(s);

Directory.Delete(root, true);
Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures;
