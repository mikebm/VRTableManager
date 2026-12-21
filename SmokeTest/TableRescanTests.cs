using VrTableManager.Services;

/// <summary>
/// One table read again (TableInstaller.Rescan), as My Tables does after changing a table instead of reading every
/// table: it finds what Scan finds there, follows a table file renamed in its folder, finds nothing once the table is
/// gone, and an update's table before and after counts once. The sizes saved between starts (TableSizes) read back.
/// </summary>
public class TableRescanTests
{
    [Fact]
    public void AllChecks() => Ensure.All(Run(Smoke.NewRoot()));

    public static IEnumerable<(bool ok, string name)> Run(string root)
    {
        var tables = Path.Combine(root, "rescan", "Tables");
        var folder = Path.Combine(tables, "Gamma (Stern 2005)");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Gamma.vpx"), "");
        File.WriteAllText(Path.Combine(tables, "Loose.vpx"), "");
        var s = new AppSettings { TablesDir = tables, OtherTablesDirs = [] };

        var scanned = TableInstaller.Scan(s).Where(t => t.IsVpx).ToList();
        var gamma = scanned.Single(t => t.Folder == folder);
        var loose = scanned.Single(t => t.SharedFolder);

        var again = TableInstaller.Rescan(gamma);
        var looseAgain = TableInstaller.Rescan(loose);
        yield return (
            again is { } a
                && a.TablePath == gamma.TablePath
                && a.Manifest.GameName == gamma.Manifest.GameName
                && looseAgain is { SharedFolder: true } l
                && l.TablePath == loose.TablePath,
            "Rescan: a table with a folder to itself and a loose one read again as Scan reads them"
        );

        // An update can leave the table under another file name in the same folder.
        File.Move(Path.Combine(folder, "Gamma.vpx"), Path.Combine(folder, "Gamma v2.vpx"));
        var updated = TableInstaller.Rescan(gamma);
        yield return (
            updated?.TablePath == Path.Combine(folder, "Gamma v2.vpx"),
            "Rescan: a table file renamed in its folder is found"
        );

        // My Tables is passed the table before and after an update: one table, so one card.
        yield return (
            updated != null
                && TableInstaller.SameTable(gamma, updated)
                && !TableInstaller.SameTable(gamma, loose)
                && TableInstaller.DistinctTables([gamma, updated, loose, again!]).Count == 2,
            "Rescan: an update's table before and after is one table, a loose table another"
        );

        Directory.Delete(folder, recursive: true);
        File.Delete(loose.TablePath);
        yield return (
            TableInstaller.Rescan(gamma) == null && TableInstaller.Rescan(loose) == null,
            "Rescan: nothing once the table is removed"
        );

        var was = Environment.GetEnvironmentVariable("VRTM_DATA_DIR");
        Environment.SetEnvironmentVariable("VRTM_DATA_DIR", Path.Combine(root, "data"));
        long readBack;
        try
        {
            TableSizes.Save(new Dictionary<string, long> { [gamma.TablePath] = 1234 });
            readBack = TableSizes.Load().GetValueOrDefault(gamma.TablePath.ToUpperInvariant());
        }
        finally
        {
            Environment.SetEnvironmentVariable("VRTM_DATA_DIR", was);
        }
        yield return (
            readBack == 1234,
            "Table sizes: saved and read back, whatever the path's case"
        );
    }
}
