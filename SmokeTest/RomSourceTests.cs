using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class RomSourceTests : SmokeBase
{
    [Fact]
    public async Task RomSourcesAndNonPinmameTables()
    {
        var root = Smoke.NewRoot();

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
                        controllerVbs
                            + "Sub Table1_Init\r\n\tLoadController(\"VPM\")\r\nEnd Sub\r\n"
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
                    && RomDetector.ControllerRomFromScript(
                        "Controller.GameName = \"nfl\" ' runs NFL's ROM"
                    ) == "nfl"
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
                    && !RomRequirements.TaggedNoRom(
                        new TableManifest { Features = ["VR", "incl. ROM"] }
                    ),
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
    }
}
