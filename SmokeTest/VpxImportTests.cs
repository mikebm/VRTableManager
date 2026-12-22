using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class VpxImportTests : SmokeBase
{
    [Fact]
    public void CopiesTablesFromAnotherInstall()
    {
        var root = Smoke.NewRoot();

        // 6b. Copy tables from another VPX install
        {
            var other = Path.Combine(root, "other-vpx");
            Directory.CreateDirectory(Path.Combine(other, "Tables", "Folder Table"));
            File.WriteAllText(
                Path.Combine(other, "Tables", "Folder Table", "Folder Table.vpx"),
                ""
            );
            File.WriteAllText(Path.Combine(other, "Tables", "Loose Table.vpx"), "");
            File.WriteAllText(Path.Combine(other, "Tables", "Loose Table.directb2s"), "b2s");
            File.WriteAllText(Path.Combine(other, "Tables", "Unrelated.vpx"), "");
            var into = new AppSettings
            {
                TablesDir = Path.Combine(root, "import-into"),
                VpxDir = Path.Combine(root, "no-vpx"),
            };
            Directory.CreateDirectory(Path.Combine(into.TablesDir, "Unrelated"));
            Check(
                TableImport.FindTablesDir(other) == Path.Combine(other, "Tables"),
                "import: finds the Tables folder of a VPX install"
            );
            var imported = TableImport.Import(other, into, _ => { }, CancellationToken.None);
            Check(
                imported.Copied.Count == 2
                    && imported.Skipped.SequenceEqual(["Unrelated"])
                    && imported.Failed.Count == 0,
                $"import: copies new tables, skips ones already there ({imported.Copied.Count} copied, {imported.Skipped.Count} skipped)"
            );
            Check(
                File.Exists(Path.Combine(into.TablesDir, "Loose Table", "Loose Table.directb2s"))
                    && File.Exists(Path.Combine(into.TablesDir, "Folder Table", "vrtm.json")),
                "import: loose table gets its own folder with its backglass"
            );
            Check(
                TableInstaller
                    .Scan(into)
                    .Count(t => t.Manifest.GameName is "Loose Table" or "Folder Table") == 2,
                "import: copied tables are listed"
            );
        }
    }

    [Fact]
    public void ImportsOneFolderSetupWithPupPacks()
    {
        var root = Smoke.NewRoot();

        // 6b1. A VPX 10.8 setup with every table in one folder and PuP packs in PinUPSystem\PUPVideos beside it
        {
            var old = Path.Combine(root, "flat-108", "Visual Pinball");
            var oldTables = Path.Combine(old, "Tables");
            var pupVideos = Path.Combine(root, "flat-108", "PinUPSystem", "PUPVideos");
            Directory.CreateDirectory(oldTables);
            Directory.CreateDirectory(Path.Combine(pupVideos, "afm_113b"));
            File.WriteAllText(Path.Combine(pupVideos, "afm_113b", "screens.pup"), "x");
            Directory.CreateDirectory(Path.Combine(pupVideos, "jaws50"));
            File.WriteAllText(Path.Combine(pupVideos, "jaws50", "screens.pup"), "x");
            // A ROM table with no PuP in its script: its pack follows the DMD, named after the ROM.
            File.WriteAllText(
                Path.Combine(oldTables, "AttackFromMars VPW 2.0.vpx"),
                "Const cGameName = \"afm_113b\"\r\nLoadVPM \"01560000\", \"WPC.VBS\", 3.26\r\n"
            );
            File.WriteAllText(
                Path.Combine(oldTables, "Attack from Mars (Bally 1995).directb2s"),
                "afm b2s"
            );
            File.WriteAllText(Path.Combine(oldTables, "Star Wars Episode I.vpx"), "");
            File.WriteAllText(Path.Combine(oldTables, "Star Wars.directb2s"), "sw b2s");
            Directory.CreateDirectory(Path.Combine(old, "VPinMAME", "roms"));
            Directory.CreateDirectory(Path.Combine(old, "VPinMAME", "nvram"));
            File.WriteAllText(Path.Combine(old, "VPinMAME", "roms", "afm_113.zip"), "parent");
            File.WriteAllText(Path.Combine(old, "VPinMAME", "nvram", "afm_113b.nv"), "install's");
            var into = new AppSettings
            {
                TablesDir = Path.Combine(root, "flat-108-into"),
                VpxDir = Path.Combine(root, "no-vpx"),
            };
            var firstImport = TableImport.Import(old, into, _ => { }, CancellationToken.None);
            var afmDir = Path.Combine(into.TablesDir, "AttackFromMars VPW 2.0");
            Check(
                firstImport.Copied.Count == 2
                    && File.Exists(
                        Path.Combine(afmDir, PupPacks.FolderName, "afm_113b", "screens.pup")
                    )
                    && !Directory.Exists(Path.Combine(afmDir, PupPacks.FolderName, "jaws50")),
                "import 10.8: a ROM table's PuP pack named after its ROM comes from the shared PUPVideos"
            );
            Check(
                File.ReadAllText(Path.Combine(afmDir, "AttackFromMars VPW 2.0.directb2s"))
                    == "afm b2s"
                    && !File.Exists(
                        Path.Combine(
                            into.TablesDir,
                            "Star Wars Episode I",
                            "Star Wars Episode I.directb2s"
                        )
                    ),
                "import 10.8: a backglass named differently is matched by name, under the table's name; a near miss isn't"
            );

            // Imported before this: the folder lacks the pack and backglass. Importing again fills them in only.
            Directory.Delete(Path.Combine(afmDir, PupPacks.FolderName), recursive: true);
            File.Delete(Path.Combine(afmDir, "AttackFromMars VPW 2.0.directb2s"));
            File.WriteAllText(Path.Combine(afmDir, "notes.txt"), "mine");
            var nvram = Path.Combine(afmDir, "pinmame", "nvram", "afm_113b.nv");
            var nvramCopied = File.Exists(nvram);
            File.WriteAllText(nvram, "played");
            // PinMAME (not here) would have said the clone needs its parent set.
            var afmManifestPath = Path.Combine(afmDir, "vrtm.json");
            var afmManifest = System.Text.Json.JsonSerializer.Deserialize<TableManifest>(
                File.ReadAllText(afmManifestPath)
            )!;
            afmManifest.RomParents = ["afm_113"];
            File.WriteAllText(
                afmManifestPath,
                System.Text.Json.JsonSerializer.Serialize(afmManifest)
            );
            var secondImport = TableImport.Import(old, into, _ => { }, CancellationToken.None);
            Check(
                secondImport.Copied.Count == 0
                    && secondImport.Filled.SequenceEqual(["AttackFromMars VPW 2.0"])
                    && secondImport.Changed.Count == 1
                    && File.Exists(
                        Path.Combine(afmDir, PupPacks.FolderName, "afm_113b", "screens.pup")
                    )
                    && File.Exists(Path.Combine(afmDir, "AttackFromMars VPW 2.0.directb2s"))
                    && File.ReadAllText(Path.Combine(afmDir, "pinmame", "roms", "afm_113.zip"))
                        == "parent"
                    && nvramCopied
                    && File.ReadAllText(nvram) == "played"
                    && File.Exists(Path.Combine(afmDir, "notes.txt"))
                    && !Directory
                        .EnumerateDirectories(
                            afmDir,
                            "*" + TableImport.PartialSuffix,
                            SearchOption.AllDirectories
                        )
                        .Any(),
                "import 10.8: importing again gives tables copied earlier what they lack, and keeps the rest"
            );
            var third = TableImport.Import(old, into, _ => { }, CancellationToken.None);
            Check(third.Filled.Count == 0, "import 10.8: nothing to add the next time");

            string[] b2s =
            [
                "Attack from Mars (Bally 1995).directb2s",
                "Medieval Madness (Williams 1997).directb2s",
                "Medieval Madness Remake.directb2s",
                "Star Wars.directb2s",
                "afm_113b.directb2s",
                "The Addams Family (Bally 1992).directb2s",
            ];
            Check(
                TableImport.OtherNamedBackglass("Some Table.vpx", b2s, "afm_113b")
                    == "afm_113b.directb2s"
                    && TableImport.OtherNamedBackglass("Addams_Family_VPW_v2.1.vpx", b2s, null)
                        == "The Addams Family (Bally 1992).directb2s"
                    && TableImport.OtherNamedBackglass("Medieval Madness DarthVito.vpx", b2s, null)
                        == null
                    && TableImport.OtherNamedBackglass(
                        "Attack From Mars Chrome Edition.vpx",
                        b2s,
                        null
                    ) == "Attack from Mars (Bally 1995).directb2s"
                    && TableImport.OtherNamedBackglass("Star Wars Trilogy.vpx", b2s, null) == null,
                "import backglass match: by ROM, by the same words, by all of a longer name; not by two words"
            );
            Check(
                TableImport.OtherNamedBackglass(
                    "Terminator 3 (Stern 2003).vpx",
                    ["Terminator 2 (Williams 1991).directb2s"],
                    null
                ) == null
                    && TableImport.OtherNamedBackglass(
                        "Terminator 2 VPW 1.1.vpx",
                        ["Terminator 2 (Williams 1991).directb2s"],
                        null
                    ) == "Terminator 2 (Williams 1991).directb2s"
                    && TableImport.OtherNamedBackglass(
                        "Medieval Madness.vpx",
                        [
                            "Medieval Madness (Williams 1997).directb2s",
                            "Medieval Madness VR.directb2s",
                        ],
                        null
                    ) == null,
                "import backglass match: a sequel's number counts, a version doesn't; two that fit equally, no guess"
            );
        }
    }

    [Fact]
    public void PicksSharedMusicByScriptStrings()
    {
        var root = Smoke.NewRoot();

        // 6b2. Shared Music folder of another install: what a table plays is picked out by the script's string literals
        {
            var shared = Path.Combine(root, "shared-music");
            Directory.CreateDirectory(Path.Combine(shared, "Other"));
            foreach (var f in new[] { "tna1.mp3", "tna10.mp3", "unrelated.mp3", "Other\\song.ogg" })
            {
                File.WriteAllText(Path.Combine(shared, f), "x");
            }
            var tableDir = Path.Combine(root, "music-table");
            Directory.CreateDirectory(tableDir);
            var (n, uses) = SharedMusic.Copy(
                "dim MusicSubDirectory : MusicSubDirectory = \"TNA\\\"\r\nm_main = MusicSubDirectory & \"TNA\" & songnro & \".mp3\"\r\n'x = \"unrelated.mp3\"\r\n",
                [shared],
                tableDir
            );
            Check(
                n == 2
                    && uses
                    && File.Exists(Path.Combine(tableDir, "music", "tna1.mp3"))
                    && File.Exists(Path.Combine(tableDir, "music", "tna10.mp3"))
                    && !File.Exists(Path.Combine(tableDir, "music", "unrelated.mp3")),
                "import music: run-time built names are matched by their literal prefix, other tracks left"
            );
            var (n2, _) = SharedMusic.Copy("PlayMusic \"Other\\song.ogg\"", [shared], tableDir);
            Check(
                n2 == 1 && File.Exists(Path.Combine(tableDir, "music", "Other", "song.ogg")),
                "import music: a subfolder the script names is copied"
            );
        }
    }
}
