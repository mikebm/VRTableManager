using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class LobbyDotnetTests : SmokeBase
{
    [Fact]
    public void LobbyRuntimeIsFound()
    {
        Check(
            LobbyDotnet.HasLobbyRuntime(LobbyDotnet.DotnetRoots()),
            "lobby runtime: found on this PC (the SDK that builds this test includes it)"
        );
    }
}
