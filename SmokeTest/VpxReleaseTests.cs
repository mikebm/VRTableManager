using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class VpxReleaseTests : SmokeBase
{
    [Fact]
    public async Task FindsLatestVpxRelease_Live()
    {
        var live = Smoke.Live;

        // 6. Latest VPX release (live: GitHub's releases API; the parsing is checked offline below)
        await Live(
            "finds the newest BGFX Windows build",
            async () =>
            {
                var vpxReleases = await VpxSetup.FindReleasesAsync(CancellationToken.None);
                var rel = vpxReleases.Latest;
                Console.WriteLine(
                    $"latest VPX: {rel?.Tag} {rel?.AssetName} {rel?.Size / 1_048_576} MB"
                );
                Check(rel?.Tag.StartsWith("v10.9") == true, "finds the newest BGFX Windows build");
            }
        );
    }

    [Fact]
    public void ParsesVpxReleases()
    {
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
    }

    [Fact]
    public async Task FindsLatestNightly_Live()
    {
        // 6b. Live nightly lookup (GitHub's API; ParseNightlyRuns/ParseNightlyArtifacts are checked offline)
        await Live(
            "finds the newest nightly BGFX build",
            async () =>
            {
                var nightly = await VpxSetup.FindNightlyAsync(CancellationToken.None);
                Console.WriteLine(
                    $"newest VPX nightly: {nightly?.Tag} {nightly?.Url} {nightly?.Size / 1_048_576} MB"
                );
                Check(
                    nightly?.Tag.StartsWith("v10.9") == true,
                    "finds the newest nightly BGFX build"
                );
            }
        );
    }
}
