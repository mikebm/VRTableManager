using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class UevrTests : SmokeBase
{
    [Fact]
    public async Task ReadsBamVersion()
    {
        var live = Smoke.Live;

        Check(
            BamCheck.ParseLatest("<p>BAM version: v.1.5-412</p>") == "1.5-412",
            "reads BAM version from ravarcade.pl format"
        );
        var bamLive = await BamCheck.LatestAsync(CancellationToken.None);
        Console.WriteLine($"latest BAM (ravarcade.pl): {bamLive}");
        Check(bamLive != null, "reads the live BAM version");
    }

    [Fact]
    public void ParsesUevrReleases()
    {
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
    }

    [Fact]
    public async Task FindsLatestUevr_Live()
    {
        await Live(
            "finds the latest UEVR release",
            async () =>
            {
                var uevrRel = await UevrSetup.FindLatestAsync(CancellationToken.None);
                Console.WriteLine($"latest UEVR: {uevrRel?.Tag} {uevrRel?.Size / 1_048_576} MB");
                Check(uevrRel?.Url.EndsWith("/UEVR.zip") == true, "finds the latest UEVR release");
            }
        );
    }
}
