using VrTableManager.Lobby;

/// <summary>The lobby on a pinball cabinet: its command line and which screens it uses (CabinetLobby).</summary>
public class CabinetLobbyTests
{
    [Fact]
    public void AllChecks() => Ensure.All(Run());

    public static IEnumerable<(bool, string)> Run()
    {
        yield return (
            string.Join(" ", CabinetLobby.Args(null, cabinet: true, "--select=a"))
                == "--xr-mode off -- --cabinet --select=a",
            "cabinet lobby: OpenXR is switched off ahead of the lobby's own arguments"
        );
        yield return (
            CabinetLobby.Args(null, cabinet: false).Count == 0
                && string.Join(" ", CabinetLobby.Args("dir", cabinet: false, "--select=a"))
                    == "--path dir -- --select=a",
            "cabinet lobby: the VR lobby's command line is unchanged"
        );

        // A DMD screen left of the main (playfield) screen, the backbox right of it.
        CabinetScreen[] screens =
        [
            new(-1280, 0, 1280, 390, false),
            new(0, 0, 3840, 2160, true),
            new(3840, 0, 1920, 1080, false),
        ];
        var turns = new VrTableManager.Services.AppSettings();
        var automatic =
            CabinetLobby.Turn(turns, 1920, 1080) == 270
            && CabinetLobby.Turn(turns, 1080, 1920) == 0;
        turns.LobbyCabinetRotation = 90;
        var older = CabinetLobby.Turn(turns, 1920, 1080) == 90;
        turns.LobbyCabinetTurn = 0;
        yield return (
            automatic && older && CabinetLobby.Turn(turns, 1920, 1080) == 0,
            "cabinet lobby: the picture turns by the screen's shape unless a turn was picked"
        );
        var playfield = CabinetLobby.Playfield(screens, "");
        yield return (
            playfield == 1 && CabinetLobby.Backbox(screens, "", playfield) == 2,
            "cabinet lobby: the main screen is the playfield, the largest other the backbox"
        );
        yield return (
            CabinetLobby.Key(screens, 2) == "3840,0"
                && CabinetLobby.Playfield(screens, "3840,0") == 2
                && CabinetLobby.Backbox(screens, "-1280,0", playfield) == 0,
            "cabinet lobby: a saved screen is found by where it stands from the main one"
        );
        yield return (
            CabinetLobby.Playfield(screens, "9,9") == 1
                && CabinetLobby.Backbox(screens, "9,9", playfield) == 2
                && CabinetLobby.Backbox(screens, "0,0", playfield) == 2,
            "cabinet lobby: a screen that's gone, or is the playfield, falls back to the automatic choice"
        );
        yield return (
            CabinetLobby.Backbox(screens, CabinetLobby.Off, playfield) == -1
                && CabinetLobby.Backbox([screens[1]], "", 0) == -1,
            "cabinet lobby: no backbox when switched off or with one screen"
        );
    }
}
