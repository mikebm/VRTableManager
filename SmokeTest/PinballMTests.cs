using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class PinballMTests : SmokeBase
{
    [Fact]
    public void PinballMSetup()
    {
        var root = Smoke.NewRoot();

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
                Path.Combine(
                    zenDir,
                    "PinballM",
                    "Binaries",
                    "Win64",
                    "PinballM-Win64-Shipping.exe"
                ),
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
    }
}
