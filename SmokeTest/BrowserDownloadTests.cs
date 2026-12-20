using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class BrowserDownloadTests : SmokeBase
{
    [Fact]
    public async Task BrowserDownloaderAgainstMockSite()
    {
        var root = Smoke.NewRoot();

        // Browser downloader against a local mock table site (login must not be interrupted; one click per step).
        Check(
            BrowserDownloader.IsAuthUrl("https://vpuniverse.com/login/")
                && BrowserDownloader.IsAuthUrl(
                    "https://www.vpforums.org/index.php?app=core&section=login"
                )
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
                loginAt >= 0
                    && postAt > loginAt
                    && !log.Skip(loginAt + 1).Take(postAt - loginAt - 1).Any(),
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
            Check(
                site.Count("rom-page-signed-out") == 0,
                "sign-in remembered by the browser profile"
            );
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
                "   VPForums-style requests: "
                    + string.Join(", ", site.Log.Where(l => l.StartsWith("vpf")))
            );
            Check(
                site.Count("vpf-login-post") == 1
                    && vpfFile != null
                    && Path.GetFileName(vpfFile) == "afm_113b.zip",
                "VPForums: the download carries on after signing in"
            );
        }
    }
}
