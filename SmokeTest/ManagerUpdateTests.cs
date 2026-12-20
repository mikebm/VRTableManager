using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class ManagerUpdateTests : SmokeBase
{
    [Fact]
    public void ManagerOwnUpdates()
    {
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
                appRel
                    is {
                        Version: "1.3.0",
                        Url: "https://x/z.zip",
                        Sha256Url: "https://x/z.sha256"
                    },
                "app update: reads the release zip and its checksum"
            );
            Check(
                AppUpdater.IsDevBuild,
                "app update: a build from the repo is recognised (never self-updates)"
            );
        }
    }
}
