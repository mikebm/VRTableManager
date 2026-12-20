using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class VpxImageTests : SmokeBase
{
    [Fact]
    public void FullResolutionPlayfield()
    {
        var root = Smoke.NewRoot();
        var fx = LobbyFixture.Create(Path.Combine(root, "lobby"));
        var lobbySettings = AppSettings.LoadFrom(fx.Settings);
        var lib = LobbyLibrary
            .Load(lobbySettings)
            .Where(t => ZenGames.For(t.Engine) == null)
            .ToList();
        var mmT = lib.Single(t => t.Id == fx.MedievalMadness);
        var lobbyState = LobbyState.Load(Path.Combine(root, "lobby-state.json"));

        // Full-resolution playfield straight out of a .vpx (a synthetic one, so this doesn't depend on installed tables)
        byte[] fakePng =
        [
            0x89,
            0x50,
            0x4E,
            0x47,
            0x0D,
            0x0A,
            0x1A,
            0x0A,
            1,
            2,
            3,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
        ];
        var fakeVpx = Path.Combine(root, "fake table.vpx");
        using (var cfb = OpenMcdf.RootStorage.Create(fakeVpx))
        {
            var gs = cfb.CreateStorage("GameStg");
            void Put(string name, byte[] bytes)
            {
                using var s = gs.CreateStream(name);
                s.Write(bytes, 0, bytes.Length);
            }
            Put(
                "GameData",
                [.. Rec("LEFT", I32(0)), .. Rec("IMAG", Str("ball")), .. Rec("TOPX", I32(0))]
            ); // names a ball texture, like some tables
            Put("Image0", ImageStream("ball", 128, 128, [9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9]));
            Put("Image1", ImageStream("Playfield_4K", 2048, 4096, fakePng));
            Put(
                "Image2",
                ImageStream("LightOverlay", 3000, 6000, [7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7])
            );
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
    }
}
