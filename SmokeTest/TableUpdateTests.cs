using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class TableUpdateTests : SmokeBase
{
    [Fact]
    public async Task UpdatesTablesInPlace()
    {
        var root = Smoke.NewRoot();

        // Updates: detect a newer table version, update in place, keep NVRAM, drop the old .vpx.
        {
            // Loaded from a file of its own, so the play stats and collections beside it are this test's, not yours.
            Directory.CreateDirectory(Path.Combine(root, "upd-settings"));
            var us = AppSettings.LoadFrom(Path.Combine(root, "upd-settings", "settings.json"));
            us.TablesDir = Path.Combine(root, "upd-tables");
            us.VpxDir = Path.Combine(root, "vpx");
            var ug = new VpsGame
            {
                Id = "g2",
                Name = "Upd Table",
                Manufacturer = "Bally",
                Year = 1980,
            };
            var v10 = new VpsTableFile
            {
                Id = "t2",
                TableFormat = "VPX",
                Version = "1.0",
                Urls = [new VpsUrl { Url = "https://example.com/t2" }],
            };
            var p10 = Path.Combine(root, "upd10.zip");
            using (var z = ZipFile.Open(p10, ZipArchiveMode.Create))
            {
                z.CreateEntry("Upd Table v1.0.vpx");
            }

            var old = await TableInstaller.InstallAsync(
                p10,
                ug,
                v10,
                us,
                _ => { },
                CancellationToken.None
            );
            Check(old.Manifest.TrackUpdates, "table update tracking defaults on");
            Check(
                System
                    .Text.Json.JsonSerializer.Deserialize<TableManifest>("{\"GameId\":\"legacy\"}")!
                    .TrackUpdates,
                "older manifests without an update tracking preference default on"
            );
            var nvram = Path.Combine(old.Folder, "pinmame", "nvram", "upd.nv");
            Directory.CreateDirectory(Path.GetDirectoryName(nvram)!);
            File.WriteAllText(nvram, "high scores");

            // A backglass installed from the catalog, under the old file name.
            var updB2sSrc = Path.Combine(root, "upd-b2s", "mine.directb2s");
            Directory.CreateDirectory(Path.GetDirectoryName(updB2sSrc)!);
            File.WriteAllText(updB2sSrc, "mine");
            old.Manifest.Backglass = Backglasses
                .Install(updB2sSrc, old, new VpsFile { Id = "b2s1", Version = "2.0" })
                .Record;
            TableInstaller.SaveManifest(old);

            ug.TableFiles =
            [
                new VpsTableFile
                {
                    Id = "t2",
                    TableFormat = "VPX",
                    Version = "v1.0",
                    Urls = v10.Urls,
                },
            ];
            Check(
                TableUpdates.Find(TableInstaller.Scan(us), [ug]).Count == 0,
                "same version (v-prefix ignored) is not an update"
            );

            var v11 = new VpsTableFile
            {
                Id = "t2",
                TableFormat = "VPX",
                Version = "1.1",
                Urls = v10.Urls,
            };
            ug.TableFiles = [v11];
            var found = TableUpdates.Find(TableInstaller.Scan(us).Where(t => t.IsVpx), [ug]);
            Check(
                found.Count == 1 && found[0].Label == "v1.0 → v1.1",
                "newer VPS version is flagged as an update"
            );
            found[0].Table.Manifest.TrackUpdates = false;
            TableInstaller.SaveManifest(found[0].Table);
            var notTracking = TableInstaller.Fresh(found[0].Table);
            Check(
                !notTracking.Manifest.TrackUpdates
                    && TableUpdates.Find([notTracking], [ug]).Count == 0,
                "turning off update tracking persists and hides table updates"
            );
            notTracking.Manifest.TrackUpdates = true;
            TableInstaller.SaveManifest(notTracking);
            found = TableUpdates.Find(TableInstaller.Scan(us).Where(t => t.IsVpx), [ug]);
            Check(found.Count == 1, "turning update tracking back on finds table updates again");

            // Starred, played and in a collection before the update (which brings a new file name).
            var updStats = PlayStats.PathBeside(us.SourcePath);
            var updCollections = TableCollections.PathBeside(us.SourcePath);
            PlayStats.Mutate(
                st =>
                {
                    st.SetFavourite(old.TablePath, true);
                    st.RecordPlay(old.TablePath, DateTime.Now, TimeSpan.FromMinutes(5));
                },
                updStats
            );
            TableCollections.Mutate(
                c =>
                {
                    c.Create("Practice");
                    c.Set("Practice", old.TablePath, true);
                },
                updCollections
            );

            // Its own VPX settings (VR height, render scale) and "don't ask again" for the PuP DMD fix, both by file name.
            VrFit.WriteTableHeight(old.TablePath, 12);
            VpxGraphics.WriteTableScale(old.TablePath, 0.8);
            us.DmdFixDeclined.Add(old.TablePath);
            us.Save();

            var p11 = Path.Combine(root, "upd11.zip");
            using (var z = ZipFile.Open(p11, ZipArchiveMode.Create))
            {
                z.CreateEntry("Upd Table v1.1.vpx");
            }

            found[0].Table.Manifest.TrackUpdates = false;
            TableInstaller.SaveManifest(found[0].Table);
            var upd = await TableInstaller.InstallAsync(
                p11,
                ug,
                v11,
                us,
                _ => { },
                CancellationToken.None,
                found[0].Table
            );
            Check(
                File.Exists(upd.TablePath) && !File.Exists(old.TablePath),
                "update replaces the old .vpx"
            );
            Check(!upd.Manifest.TrackUpdates, "table update keeps update tracking turned off");
            Check(File.Exists(nvram), "update keeps NVRAM (high scores)");
            var afterStats = PlayStats.Load(updStats);
            Check(
                afterStats.IsFavourite(upd.TablePath)
                    && afterStats.PlaysOf(upd.TablePath) == 1
                    && !afterStats.Tables.ContainsKey(PlayStats.Key(old.TablePath)),
                "update keeps the table's favourite and plays under its new file name"
            );
            var afterCollections = TableCollections.Load(updCollections);
            Check(
                afterCollections.Contains("Practice", upd.TablePath)
                    && !afterCollections.Contains("Practice", old.TablePath),
                "update keeps the table in its collections under its new file name"
            );
            Check(
                VrFit.ReadTableHeight(upd.TablePath) == 12
                    && VpxGraphics.ReadTableScale(upd.TablePath) == 0.8
                    && !File.Exists(VpxGraphics.TableIniPath(old.TablePath)),
                "update keeps the table's own VPX settings (VR height, render scale) under its new file name"
            );
            Check(
                us.DmdFixDeclined.SequenceEqual([upd.TablePath])
                    && AppSettings
                        .LoadFrom(us.SourcePath!)
                        .DmdFixDeclined.SequenceEqual([upd.TablePath]),
                "update keeps \"don't ask again\" for the PuP DMD fix, and saves it"
            );
            var updB2s = Backglasses.PathFor(upd);
            Check(
                File.Exists(updB2s)
                    && File.ReadAllText(updB2s) == "mine"
                    && !File.Exists(Backglasses.PathFor(old))
                    && upd.InstallNote == null
                    && Backglasses.StateOf(upd).Tracked
                        is { FileId: "b2s1", Folder: "Upd Table v1.1.directb2s" }
                    && TableInstaller
                        .Scan(us)
                        .FirstOrDefault(t => t.TablePath == upd.TablePath)
                        ?.Manifest.Backglass?.Folder == "Upd Table v1.1.directb2s",
                "update renames your backglass to the new file name and keeps tracking it"
            );

            // Reinstalling the same file, whose download brings a backglass of its own: the one you chose stays.
            var p11b = Path.Combine(root, "upd11b.zip");
            using (var z = ZipFile.Open(p11b, ZipArchiveMode.Create))
            {
                z.CreateEntry("Upd Table v1.1.vpx");
                using var w = new StreamWriter(z.CreateEntry("Upd Table v1.1.directb2s").Open());
                w.Write("pack");
            }
            var reinst = await TableInstaller.InstallAsync(
                p11b,
                ug,
                v11,
                us,
                _ => { },
                CancellationToken.None,
                upd
            );
            Check(
                File.ReadAllText(Backglasses.PathFor(reinst)) == "mine"
                    && Backglasses.StateOf(reinst).Tracked is { FileId: "b2s1" },
                "reinstall keeps the backglass you chose over the one the download brings"
            );

            // The new download brought an .ini of its own: the author's settings stay, except your render scale and where
            // you put the table in VR; your other settings fill in what it doesn't set; nothing outside a [section] is copied.
            var iniDir = Path.Combine(root, "ini-merge");
            Directory.CreateDirectory(iniDir);
            var iniOld = Path.Combine(iniDir, "T v1.vpx");
            var iniNew = Path.Combine(iniDir, "T v2.vpx");
            File.WriteAllText(VpxGraphics.TableIniPath(iniOld), "Stray = 1\n");
            VrFit.WriteTableHeight(iniOld, 5);
            VpxGraphics.WriteTableScale(iniOld, 1.0);
            IniFile.Set(VpxGraphics.TableIniPath(iniOld), "TableOverride", "Difficulty", "70");
            IniFile.Set(VpxGraphics.TableIniPath(iniOld), "TableOverride", "MusicVolume", "40");
            VpxGraphics.WriteTableScale(iniNew, 0.5);
            VrFit.WriteTableHeight(iniNew, 20);
            IniFile.Set(VpxGraphics.TableIniPath(iniNew), "TableOverride", "Difficulty", "30");
            TableInstaller.KeepTableSettings(iniOld, iniNew, us);
            var merged = IniFile.Read(VpxGraphics.TableIniPath(iniNew));
            Check(
                VpxGraphics.ReadTableScale(iniNew) == 1.0
                    && VrFit.ReadTableHeight(iniNew) == 5
                    && !File.Exists(VpxGraphics.TableIniPath(iniOld)),
                "update with the table's own .ini: your render scale and VR height win"
            );
            Check(
                merged.GetValueOrDefault(("TableOverride", "Difficulty")) == "30"
                    && merged.GetValueOrDefault(("TableOverride", "MusicVolume")) == "40",
                "update with the table's own .ini: the author's settings stay, yours fill in the rest"
            );
            Check(
                !File.ReadAllText(VpxGraphics.TableIniPath(iniNew)).Contains("[]")
                    && !merged.ContainsKey(("", "Stray")),
                "update with the table's own .ini: nothing outside a [section] is copied"
            );
            Check(
                TableUpdates.Find(TableInstaller.Scan(us).Where(t => t.IsVpx), [ug]).Count == 0,
                "no update left after updating"
            );
        }
    }
}
