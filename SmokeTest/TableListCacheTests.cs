using VrTableManager.Models;
using VrTableManager.Services;

/// <summary>
/// The cards saved for the next start (TableListCache): everything on them reads back, a saved table answers without
/// looking in its folder, and a list from other table folders or a damaged file isn't shown.
/// </summary>
public class TableListCacheTests
{
    [Fact]
    public void AllChecks() => Ensure.All(Run(Smoke.NewRoot()));

    public static IEnumerable<(bool ok, string name)> Run(string root)
    {
        var tables = Path.Combine(root, "list", "Tables");
        var folder = Path.Combine(tables, "Gamma (Stern 2005)");
        var s = new AppSettings { TablesDir = tables, OtherTablesDirs = [] };
        var manifest = new TableManifest
        {
            GameName = "Gamma",
            VpxFile = "Gamma.vpx",
            RomNames = ["gamma_100"],
        };
        var facts = new TableOnDisk(true, ["gamma_100"], "gamma_100");
        var table = new InstalledTable(manifest, Path.Combine(folder, "Gamma.vpx"), folder);
        var files = new CardFiles(
            table,
            facts,
            Enum.GetValues<AddonKind>()
                .ToDictionary(
                    k => k,
                    k => new AddonState(new InstalledAddon { Folder = "pack" }, ["pack"])
                ),
            new CardArtwork("card", "playfield", "backglass", "wheel"),
            0.8,
            -3,
            true,
            true,
            true,
            true,
            true
        );

        var was = Environment.GetEnvironmentVariable("VRTM_DATA_DIR");
        var data = Path.Combine(root, "list-data");
        Environment.SetEnvironmentVariable("VRTM_DATA_DIR", data);
        try
        {
            TableListCache.Write(
                TableListCache.Serialize(s, [new SavedCard(files, "picture", "top", "more")])
            );
            var back = TableListCache.Load(s);
            var card = back.Count == 1 ? back[0] : null;
            var f = card?.Files;
            yield return (
                f != null
                    && card is { Picture: "picture", TopScore: "top", MoreScores: "more" }
                    && f.Table.Manifest.GameName == "Gamma"
                    && f.Table.TablePath == table.TablePath
                    && f.Table.Folder == folder
                    && f.Artwork == files.Artwork
                    && f is { Scale: 0.8, VrHeight: -3, AttractAudio: true, DmdFix: true }
                    && f is { LobbyVideoFile: true, LoadingVideoFile: true, WheelArtFile: true }
                    && f.Addons.Count == files.Addons.Count
                    && f.Addons.Values.All(a => a.IsInstalled && a.Tracked?.Folder == "pack"),
                "Table list: a saved card reads back with everything on it"
            );

            // The folder doesn't exist: these come from what was saved.
            yield return (
                f?.Table is { IsIncomplete: true, LoadedRom: "gamma_100" } t
                    && t.MissingRoms.SequenceEqual(["gamma_100"]),
                "Table list: a saved table answers without its folder"
            );

            var other = new AppSettings
            {
                TablesDir = Path.Combine(root, "elsewhere"),
                OtherTablesDirs = [],
            };
            yield return (
                TableListCache.Load(other).Count == 0,
                "Table list: not shown for other table folders"
            );

            File.WriteAllText(Path.Combine(data, "table-list.json"), """{"Version":1""");
            yield return (
                TableListCache.Load(s).Count == 0,
                "Table list: a damaged file is ignored"
            );
        }
        finally
        {
            Environment.SetEnvironmentVariable("VRTM_DATA_DIR", was);
        }
    }
}
