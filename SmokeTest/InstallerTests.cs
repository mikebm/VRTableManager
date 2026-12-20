using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class InstallerTests : SmokeBase
{
    [Fact]
    public async Task InstallsCabinetPackAndKeepsFolders()
    {
        var root = Smoke.NewRoot();

        // 2. Installer with a cabinet-style pack: Tables/x.vpx, VPinMAME/roms/rom.zip, Music/a.mp3, plus a VR variant.
        var src = Path.Combine(root, "src");
        Directory.CreateDirectory(Path.Combine(src, "Tables"));
        Directory.CreateDirectory(Path.Combine(src, "VPinMAME", "roms"));
        Directory.CreateDirectory(Path.Combine(src, "Music", "TestTable"));
        File.WriteAllText(Path.Combine(src, "Tables", "Test Table 1.0.vpx"), "desktop");
        File.WriteAllText(Path.Combine(src, "Tables", "Test Table VR 1.0.vpx"), "vr");
        File.WriteAllText(Path.Combine(src, "Tables", "Test Table.directb2s"), "b2s");
        File.WriteAllText(Path.Combine(src, "Music", "TestTable", "theme.mp3"), "mp3");
        using (
            var rom = ZipFile.Open(
                Path.Combine(src, "VPinMAME", "roms", "tt_l1.zip"),
                ZipArchiveMode.Create
            )
        )
        {
            rom.CreateEntry("rom.bin");
        }

        var pack = Path.Combine(root, "pack.zip");
        ZipFile.CreateFromDirectory(src, pack);

        var settings = new AppSettings
        {
            TablesDir = Path.Combine(root, "tables"),
            VpxDir = Path.Combine(root, "vpx"),
        };
        var game = new VpsGame
        {
            Id = "g1",
            Name = "Test Table",
            Manufacturer = "Williams",
            Year = 1992,
            RomFiles = [new VpsFile { Version = "tt_l1" }],
        };
        var tf = new VpsTableFile
        {
            Id = "t1",
            TableFormat = "VPX",
            Version = "1.0",
            Features = ["VR"],
            Authors = ["Someone"],
        };
        var inst = await TableInstaller.InstallAsync(
            pack,
            game,
            tf,
            settings,
            s => Console.WriteLine("   " + s),
            CancellationToken.None
        );
        var folder = Path.Combine(settings.TablesDir, "Test Table (Williams 1992)");
        Check(inst.Folder == folder, "table gets its own folder named Name (Manufacturer Year)");
        Check(
            Path.GetFileName(inst.TablePath) == "Test Table VR 1.0.vpx",
            "VR build chosen as the main table"
        );
        Check(
            File.Exists(Path.Combine(folder, "pinmame", "roms", "tt_l1.zip")),
            "ROM moved to pinmame/roms"
        );
        Check(
            File.Exists(Path.Combine(folder, "music", "TestTable", "theme.mp3")),
            "music folder merged"
        );
        Check(File.Exists(Path.Combine(folder, "Test Table.directb2s")), "backglass kept");
        Check(inst.MissingRoms.Count == 0, "no missing ROMs");

        // Store engines (Pinball FX) may add their own entries on this PC; only look at file tables.
        var scanned = TableInstaller.Scan(settings).Where(t => t.IsVpx).ToList();
        Check(
            scanned.Count == 1 && scanned[0].Manifest.GameId == "g1",
            "scan finds the table via its manifest"
        );
        TableInstaller.Remove(scanned[0]);
        Check(!Directory.Exists(folder), "remove deletes the table folder");

        // 2a. Another table file of an installed game gets a folder of its own; reinstalling the same one reuses its folder.
        var first = await TableInstaller.InstallAsync(
            pack,
            game,
            tf,
            settings,
            _ => { },
            CancellationToken.None
        );
        var tf2 = new VpsTableFile
        {
            Id = "t2",
            TableFormat = "VPX",
            Version = "2.0",
            Authors = ["Other"],
        };
        var second = await TableInstaller.InstallAsync(
            pack,
            game,
            tf2,
            settings,
            _ => { },
            CancellationToken.None
        );
        Check(
            second.Folder == folder + " (2)" && first.Folder == folder,
            "a second table file of the game installs beside the first, not over it"
        );
        var both = TableInstaller.Scan(settings).Where(t => t.IsVpx).ToList();
        Check(
            both.Count == 2
                && both.Any(t => t.Manifest.TableFileId == "t1")
                && both.Any(t => t.Manifest.TableFileId == "t2"),
            "both builds stay listed with their own manifest"
        );
        var again = await TableInstaller.InstallAsync(
            pack,
            game,
            tf,
            settings,
            _ => { },
            CancellationToken.None
        );
        Check(again.Folder == folder, "reinstalling the same table file goes back into its folder");
        foreach (var t in TableInstaller.Scan(settings).Where(t => t.IsVpx))
        {
            TableInstaller.Remove(t);
        }

        // 2b. roms\ and VPinMAME\nvram\ beside a .vpx at the archive's root end up where PinMAME looks.
        var flat = Path.Combine(root, "flat");
        Directory.CreateDirectory(Path.Combine(flat, "roms"));
        Directory.CreateDirectory(Path.Combine(flat, "VPinMAME", "nvram"));
        File.WriteAllText(Path.Combine(flat, "Test Table 1.0.vpx"), "desktop");
        File.WriteAllText(Path.Combine(flat, "VPinMAME", "nvram", "tt_l1.nv"), "nv");
        using (
            var rom = ZipFile.Open(Path.Combine(flat, "roms", "tt_l1.zip"), ZipArchiveMode.Create)
        )
        {
            rom.CreateEntry("rom.bin");
        }

        var flatPack = Path.Combine(root, "flat.zip");
        ZipFile.CreateFromDirectory(flat, flatPack);
        var flatInst = await TableInstaller.InstallAsync(
            flatPack,
            game,
            new VpsTableFile { Id = "t1", TableFormat = "VPX" },
            settings,
            _ => { },
            CancellationToken.None
        );
        Check(
            File.Exists(Path.Combine(flatInst.Folder, "pinmame", "roms", "tt_l1.zip"))
                && !Directory.Exists(Path.Combine(flatInst.Folder, "roms")),
            "roms\\ beside the .vpx moves to pinmame\\roms"
        );
        Check(
            File.Exists(Path.Combine(flatInst.Folder, "pinmame", "nvram", "tt_l1.nv"))
                && !Directory.Exists(Path.Combine(flatInst.Folder, "VPinMAME")),
            "VPinMAME\\nvram beside the .vpx moves to pinmame\\nvram"
        );
        TableInstaller.Remove(flatInst);

        // 3. Path-traversal entries are ignored
        var evil = Path.Combine(root, "evil.zip");
        using (var z = ZipFile.Open(evil, ZipArchiveMode.Create))
        {
            z.CreateEntry("../../escaped.txt");
            z.CreateEntry("ok.vpx");
        }
        TableInstaller.Extract(evil, Path.Combine(root, "x"));
        Check(
            !File.Exists(Path.Combine(root, "..", "escaped.txt"))
                && File.Exists(Path.Combine(root, "x", "ok.vpx")),
            "zip-slip entries skipped"
        );

        // 4. VR ini
        VpxSetup.EnsureVrIni(settings);
        var ini = File.ReadAllText(VpxSetup.VrIniPath(settings));
        Check(ini.Contains("[PlayerVR]") && ini.Contains("AskToTurnOn = 0"), "VR ini enables VR");

        // VPX 10.8.1 rejects -Minimized/-ExtMinimized with -Play ("must be used in conjunction with a
        // command that uses the Win32 editor"), so the launch line must be just [-Ini x] -Play table.
        var vrArgs = Launcher.VpxArgs(@"C:\vpx\VrTableManager-VR.ini", @"C:\t\x.vpx");
        Check(
            vrArgs.SequenceEqual(["-Ini", @"C:\vpx\VrTableManager-VR.ini", "-Play", @"C:\t\x.vpx"]),
            "VR launch args: -Ini <vr ini> -Play <table>"
        );
        Check(
            Launcher.VpxArgs(null, @"C:\t\x.vpx").SequenceEqual(["-Play", @"C:\t\x.vpx"]),
            "desktop launch args: -Play <table>"
        );
        Check(
            !vrArgs.Any(a => a.Contains("Minimized", StringComparison.OrdinalIgnoreCase)),
            "no editor-only -Minimized/-ExtMinimized flags"
        );
    }
}
