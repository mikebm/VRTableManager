using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class PinballFxTests : SmokeBase
{
    [Fact]
    public void PinballFxAndUevrEngine()
    {
        var root = Smoke.NewRoot();
        var games = Smoke.Games;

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
            epic?.LaunchUri
                == "com.epicgames.launcher://apps/ns%3Aitem%3Aapp?action=launch&silent=true"
                && epic.InstallDir == @"E:\Epic\PinballFX",
            "parses Epic manifest"
        );
        Check(
            PfxSetup.ParseEpicManifest("""{"DisplayName":"Pinball FX3","InstallLocation":"x"}""")
                == null,
            "ignores Pinball FX3 (not Unreal)"
        );
        var pfx = Engines.For(TableManifest.PinballFx);
        Check(
            pfx is PinballFxUevrEngine && !pfx.ManagesFiles,
            "PFX engine registered and store-owned"
        );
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
    }
}
