using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

/// <summary>The lobby's table list (TableList): what its rows say and which tables they show.</summary>
public class TableListTests
{
    [Fact]
    public void AllChecks() => Ensure.All(Run());

    static LobbyTable Table(string file, string title, string? version) =>
        LobbyLibrary.From(
            new InstalledTable(
                new TableManifest
                {
                    GameName = title,
                    Manufacturer = "Bally",
                    Year = 1992,
                    Version = version,
                },
                Path.Combine("Tables", file + ".vpx"),
                "Tables"
            )
        );

    public static IEnumerable<(bool, string)> Run()
    {
        var labels = TableList.Labels(
            [
                Table("a", "The Addams Family", "1.0"),
                Table("b", "The Addams Family", "2.3"),
                Table("c", "Fish Tales", "1.0"),
            ],
            60
        );
        yield return (
            labels[0] == "The Addams Family (Bally 1992)  ·  v1.0"
                && labels[1] == "The Addams Family (Bally 1992)  ·  v2.3"
                && labels[2] == "Fish Tales (Bally 1992)",
            "table list: versions of one table are told apart, others just named"
        );
        var files = TableList.Labels(
            [
                Table("TAF VPW", "The Addams Family", null),
                Table("TAF night", "The Addams Family", "2"),
            ],
            40
        );
        yield return (
            files[0].EndsWith("TAF VPW")
                && files[1].EndsWith("TAF night")
                && files.All(l => l.Length <= 40),
            "table list: without telling versions, the file names, within the row's length"
        );
        var long1 = TableList.Labels(
            [
                Table("JP The Addams Family (Bally 1992)", "The Addams Family", null),
                Table("VPW The Addams Family (Bally 1992)", "The Addams Family", null),
            ],
            44
        );
        yield return (
            long1[0].EndsWith("·  JP") && long1[1].EndsWith("·  VPW"),
            "table list: a version's row shows what's its own in the file name"
        );
        var twins = TableList.Labels(
            [Table("same", "Fish Tales", null), Table("same", "Fish Tales", null)],
            44
        );
        yield return (
            twins[0] != twins[1] && twins.All(l => l.Length <= 44),
            "table list: rows that would still read the same are numbered"
        );
        yield return (
            TableList.Window(0, 10, 5).SequenceEqual([8, 9, 0, 1, 2])
                && TableList.Window(0, 3, 5).SequenceEqual([-1, -1, 0, 1, 2]),
            "table list: a long list goes round, a short one shows each table once"
        );
    }
}
