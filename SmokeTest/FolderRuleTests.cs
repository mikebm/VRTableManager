using VrTableManager.Services;

/// <summary>
/// Which folders are accepted: not a VPX install folder older than 10.9, not a table folder with loose tables.
/// Copying puts each loose table in a folder, from a listed folder too, and checks the space first.
/// </summary>
public class FolderRuleTests
{
    [Fact]
    public void AllChecks() => Ensure.All(Run(Smoke.NewRoot()));

    public static IEnumerable<(bool ok, string name)> Run(string root)
    {
        var vpx = Path.Combine(root, "rules-vpx");
        Directory.CreateDirectory(vpx);
        yield return (
            VpxSetup.OldVersion(vpx, _ => null) == null,
            "Folder rules: an empty VPX folder is fine"
        );
        File.WriteAllText(Path.Combine(vpx, "VPinballX64.exe"), "");
        File.WriteAllText(Path.Combine(vpx, "VPinballX_GL64.exe"), "");
        yield return (
            VpxSetup.OldVersion(vpx, _ => "10.8.0.2051.28dd6c3") == "10.8.0"
                && VpxSetup.OldVersion(vpx, _ => "10, 7, 0, 0") == "10.7.0",
            "Folder rules: a folder with only an older VPX is refused"
        );
        yield return (
            VpxSetup.OldVersion(vpx, _ => null) == null
                && VpxSetup.OldVersion(
                    vpx,
                    f => f.Contains("GL") ? "10.9.0.7328.abc" : "10.8.0.1.abc"
                ) == null,
            "Folder rules: a 10.9 VPX, or an unknown version, is accepted"
        );
        File.WriteAllText(Path.Combine(vpx, "vrtm-version.txt"), "v10.8.1-5436-af26b2d93");
        yield return (
            VpxSetup.OldVersion(vpx, _ => "10.8.0.1.abc") == null,
            "Folder rules: a VPX the app installed can be updated, whatever its version"
        );

        var flat = Path.Combine(root, "rules-flat", "Tables");
        var install = Path.Combine(root, "rules-install");
        Directory.CreateDirectory(Path.Combine(flat, "Foldered"));
        Directory.CreateDirectory(Path.Combine(flat, "pinmame", "roms"));
        File.WriteAllText(Path.Combine(flat, "Foldered", "Foldered.vpx"), "");
        File.WriteAllText(Path.Combine(flat, "Flat One.vpx"), "table");
        File.WriteAllText(Path.Combine(flat, "Flat Two.vpx"), "table");
        yield return (
            TableImport.LooseTables(flat).SequenceEqual(["Flat One.vpx", "Flat Two.vpx"])
                && TableImport.LooseTables(Path.Combine(flat, "Foldered", "none")).Count == 0,
            "Folder rules: loose tables are found, folders of tables aren't counted"
        );

        var s = new AppSettings
        {
            TablesDir = install,
            OtherTablesDirs = [flat],
            VpxDir = Path.Combine(root, "no-vpx"),
        };

        var full = "";
        try
        {
            TableImport.Import(flat, s, _ => { }, CancellationToken.None, freeSpace: _ => 1);
        }
        catch (InvalidOperationException e)
        {
            full = e.Message;
        }
        yield return (
            full.StartsWith("Not enough space") && !Directory.EnumerateDirectories(install).Any(),
            "Folder rules: nothing is copied when it won't fit"
        );

        var r = TableImport.Import(flat, s, _ => { }, CancellationToken.None);
        yield return (
            r.Copied.Count == 3
                && r.Failed.Count == 0
                && File.Exists(Path.Combine(install, "Flat One", "Flat One.vpx"))
                && File.Exists(Path.Combine(install, "Foldered", "Foldered.vpx"))
                && File.Exists(Path.Combine(flat, "Flat One.vpx")),
            "Folder rules: a listed folder's tables are each copied into a folder, the originals kept"
        );

        // A different table under a name that's taken, and a copy that was cut off.
        var clash = Path.Combine(root, "rules-clash");
        Directory.CreateDirectory(Path.Combine(clash, "Tables", "In Tables"));
        File.WriteAllText(Path.Combine(clash, "Flat One.vpx"), "another version");
        File.WriteAllText(Path.Combine(clash, "Cut Off.vpx"), "table");
        File.WriteAllText(Path.Combine(clash, "Tables", "In Tables", "In Tables.vpx"), "table");
        var cut = Path.Combine(install, "Cut Off" + TableImport.PartialSuffix);
        Directory.CreateDirectory(cut);
        File.WriteAllText(Path.Combine(cut, "Cut Off.vpx"), "ta");
        yield return (
            TableInstaller.Scan(s).All(t => !TableImport.IsPartial(t.Folder)),
            "Folder rules: a half-copied table isn't listed"
        );

        s.OtherTablesDirs.Add(clash);
        var moves = new List<string>();
        var again = TableImport.Import(
            clash,
            s,
            _ => { },
            CancellationToken.None,
            exact: true,
            moved: (_, to) => moves.Add(to)
        );
        yield return (
            again.NotCopied.SequenceEqual(["Flat One.vpx"])
                && again.Copied.SequenceEqual(["Cut Off"])
                && File.ReadAllText(Path.Combine(install, "Cut Off", "Cut Off.vpx")) == "table"
                && !Directory.Exists(cut)
                && moves.SequenceEqual([Path.Combine(install, "Cut Off", "Cut Off.vpx")]),
            "Folder rules: a different table with a taken name is reported, a cut-off copy is redone"
        );

        var refused = false;
        try
        {
            TableImport.Import(install, s, _ => { }, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }
        yield return (refused, "Folder rules: the install folder can't be copied into itself");
    }
}
