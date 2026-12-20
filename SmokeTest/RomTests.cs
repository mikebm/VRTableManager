using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class RomTests : SmokeBase
{
    [Fact]
    public async Task RomHandling()
    {
        var root = Smoke.NewRoot();
        var games = Smoke.Games;

        // ---- ROMs ----
        {
            // cGameName found even when it straddles the 4 MB read-chunk boundary.
            var vpxPath = Path.Combine(root, "rom-detect.vpx");
            var script = "Const cGameName = \"mm_109c\"";
            using (var f = File.Create(vpxPath))
            {
                f.Write(new byte[(4 << 20) - 10]);
                f.Write(System.Text.Encoding.ASCII.GetBytes(script));
                f.Write(new byte[1000]);
            }
            Check(
                RomDetector.FromVpx(vpxPath) == "mm_109c",
                "reads cGameName from the table script (across a chunk boundary)"
            );
            Check(RomDetector.FromScript("x = 1") == null, "no cGameName → no ROM");
            Check(
                RomDetector.FromScript(
                    "dim x\r\n'Const cGameName = \"mm_10\" 'official\r\n'Const cGameName=\"mm_109b\"\r\nConst cGameName=\"mm_109c\" 'profanity\r\n"
                ) == "mm_109c"
                    && RomDetector.FromScript(
                        "'Const cGameName = \"mtl_180hc\"\t' LE\r\n\tConst cGameName = \"mtl_180h\"\t' LE\r"
                    ) == "mtl_180h",
                "commented-out cGameName lines are skipped (Medieval Madness, Metallica)"
            );
            Check(
                RomDetector
                    .AliasTargetsIn(
                        "Const cGameName = \"afm_113b_me\"\r\nEnsureVPMAlias cGameName, \"afm_113b\"\r\n' alias \"not_this\"\r\n"
                    )
                    .SequenceEqual(["afm_113b"]),
                "alias target read from the script (Mass Effect), not from comments"
            );

            // Alias file, Serum folder and parent sets
            var rq = Path.Combine(root, "romreq", "Mass Effect (Original 2026)");
            Directory.CreateDirectory(Path.Combine(rq, "altcolor", "afm_113b_me"));
            File.WriteAllText(
                Path.Combine(rq, "altcolor", "afm_113b_me", "afm_113b_me.cROMc"),
                "x"
            );
            AltPacks.FixLayout(rq);
            Check(
                File.Exists(Path.Combine(rq, "serum", "afm_113b_me", "afm_113b_me.cROMc"))
                    && !Directory.Exists(Path.Combine(rq, "altcolor")),
                "Serum colorization moved from altcolor\\ to serum\\ (where VPX 10.8.1 looks)"
            );
            RomRequirements.WriteAlias(Path.Combine(rq, "pinmame"), "afm_113b_me", "afm_113b");
            RomRequirements.WriteAlias(Path.Combine(rq, "pinmame"), "afm_113b_me", "afm_113b");
            Check(
                File.ReadAllLines(Path.Combine(rq, "pinmame", "alias.txt"))
                    .SequenceEqual(["afm_113b_me,afm_113b"]),
                "alias.txt gets the line once"
            );
            var rqTable = new InstalledTable(
                new TableManifest { RomNames = ["afm_113b"], RomParents = ["afm_113"] },
                Path.Combine(rq, "x.vpx"),
                rq
            );
            Directory.CreateDirectory(Path.Combine(rq, "pinmame", "roms"));
            Check(rqTable.MissingRoms.SequenceEqual(["afm_113b"]), "missing ROM first");
            File.WriteAllText(Path.Combine(rq, "pinmame", "roms", "afm_113b.zip"), "x");
            Check(
                rqTable.MissingRoms.SequenceEqual(["afm_113"]),
                "then the parent set a clone needs"
            );
            File.WriteAllText(Path.Combine(rq, "pinmame", "roms", "afm_113.zip"), "x");
            Check(rqTable.MissingRoms.Count == 0, "complete once both are there");

            // Stern's game code site: results from the page's JSON, matched to PinMAME's description.
            var sternPage =
                """<script>var x={"posts":[{"title":"Avatar LE 1.20 Game Code","download_type":"link","download_file":"","download_link":"https:\/\/f002.backblazeb2.com\/file\/gamecode\/AV_PRE_english.zip"},{"title":"Avatar Pro 2.00 Game Code Read Me","download_type":"file","download_file":"https:\/\/wp.sternpinball.com\/r.txt","download_link":""},{"title":"Avatar Pro 2.00 Game Code","download_type":"link","download_file":"","download_link":"https:\/\/f002.backblazeb2.com\/file\/gamecode\/AVenglish02.zip"},{"title":"Avatar Pro 1.10 Game Code","download_type":"link","download_file":"","download_link":"https:\/\/f002.backblazeb2.com\/file\/gamecode\/AVenglish.zip"}]}</script>""";
            var sternCodes = SternGameCode.ParseResults(sternPage);
            Check(
                sternCodes.Count == 3 && !sternCodes.Any(c => c.Title.Contains("Read Me")),
                "Stern: reads the game code list, skips read-me files"
            );
            Check(
                SternGameCode
                    .Rank(sternCodes, "Avatar (V2.0)")
                    .Select(c => c.Url)
                    .SequenceEqual(["https://f002.backblazeb2.com/file/gamecode/AVenglish02.zip"]),
                "Stern: Avatar (V2.0) → the Pro 2.00 file"
            );
            Check(
                SternGameCode.Rank(sternCodes, "Avatar Limited Edition (V1.2)").First().Title
                    == "Avatar LE 1.20 Game Code",
                "Stern: LE ROM (…h) → the LE file"
            );
            Check(
                SternGameCode.Rank(sternCodes, "Avatar (V3.1)").Count == 0,
                "Stern: no file of that version → nothing tried"
            );
            Check(
                SternGameCode
                    .Rank(
                        [
                            new SternCode(
                                "The Lord of the Rings 10.0 Game Code",
                                "https://x/lotr.zip"
                            ),
                        ],
                        "Lord of the Rings, The (10.00)"
                    )
                    .Count == 1,
                "Stern: 10.0 matches PinMAME's 10.00"
            );

            // VPX's own PinMAME, when installed on this PC: clone/parent facts straight from it.
            var realSettings = AppSettings.Load();
            if (File.Exists(RomAudio.PinmameDll(realSettings)))
            {
                var fam = PinmameInfo.Family(realSettings, Path.Combine(rq, "pinmame"), "afm_113b");
                Check(
                    fam.Select(g => g.Name).SequenceEqual(["afm_113b", "afm_113"]),
                    "PinMAME: afm_113b is a clone of afm_113"
                );
                Check(
                    PinmameInfo.Get(realSettings, Path.Combine(rq, "pinmame"), "afm_113b_me")
                        is { Name: "afm_113b" },
                    "PinMAME follows the table's alias.txt"
                );
                Check(
                    PinmameInfo.Get(realSettings, Path.Combine(root, "nowhere"), "not_a_rom_xyz")
                        == null,
                    "unknown names aren't games"
                );
            }
            else
            {
                Console.WriteLine("SKIP  PinMAME checks (VPX isn't installed here)");
            }

            var rt = new InstalledTable(
                new TableManifest { Engine = TableManifest.Vpx, RomNames = ["mm_109", "mm_109c"] },
                Path.Combine(root, "romtable", "t.vpx"),
                Path.Combine(root, "romtable")
            );
            Directory.CreateDirectory(rt.Folder);
            Check(rt.MissingRoms.Count == 2, "no ROM yet: any of VPS's candidates will do");

            // The download is the ROM itself, under a different name.
            var plain = Path.Combine(root, "Medieval Madness 1.09c.zip");
            using (var z = ZipFile.Open(plain, ZipArchiveMode.Create))
            {
                z.CreateEntry("mm_109c.u6");
            }

            var placed = RomInstaller.Install(plain, rt, "mm_109c");
            Check(
                placed.Count == 1
                    && Path.GetFileName(placed[0]) == "mm_109c.zip"
                    && rt.MissingRoms.Count == 0,
                "ROM download saved as pinmame/roms/<rom>.zip; table no longer needs one"
            );

            // A pack with several ROM zips inside: only the one asked for is installed.
            var rt2 = rt with
            {
                Folder = Path.Combine(root, "romtable2"),
            };
            var pack2 = Path.Combine(root, "rom-pack.zip");
            using (var z = ZipFile.Open(pack2, ZipArchiveMode.Create))
            {
                foreach (var n in new[] { "mm_109.zip", "mm_109c.zip" })
                {
                    using (var e = z.CreateEntry(n).Open())
                    {
                        e.Write([1, 2, 3]);
                    }
                }
            }
            var placed2 = RomInstaller.Install(pack2, rt2, "mm_109c");
            Check(
                placed2.Select(Path.GetFileName).SequenceEqual(["mm_109c.zip"]),
                "ROM pack: installs only the requested ROM"
            );

            // Table install narrows VPS's ROM list to the one the script names.
            var rs = new AppSettings
            {
                TablesDir = Path.Combine(root, "rom-tables"),
                VpxDir = Path.Combine(root, "vpx"),
            };
            var rg = new VpsGame
            {
                Id = "g3",
                Name = "Rom Table",
                Manufacturer = "Williams",
                Year = 1997,
                RomFiles =
                [
                    new VpsFile { Version = "mm_109" },
                    new VpsFile { Version = "mm_109c" },
                    new VpsFile { Version = "mm_10" },
                ],
            };
            var rpack = Path.Combine(root, "romtable-pack.zip");
            using (var z = ZipFile.Open(rpack, ZipArchiveMode.Create))
            using (var e = new StreamWriter(z.CreateEntry("Rom Table.vpx").Open()))
            {
                e.Write(
                    "...binary...Const cGameName = \"mm_109c\"...LoadVPM \"01560000\", \"WPC.VBS\", 3.26..."
                );
            }

            var rinst = await TableInstaller.InstallAsync(
                rpack,
                rg,
                new VpsTableFile { Id = "t3", TableFormat = "VPX" },
                rs,
                _ => { },
                CancellationToken.None
            );
            Check(
                rinst.Manifest.RomNames.SequenceEqual(["mm_109c"]),
                "install records the exact ROM from the script"
            );
        }
    }
}
