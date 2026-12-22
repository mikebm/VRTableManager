using System.Text;
using VrTableManager.Models;
using VrTableManager.Services;

/// <summary>Which installed tables the VR patch list offers, and what it says about them.</summary>
public class VrPatchTests
{
    [Fact]
    public void AllChecks() => Ensure.All(Run(Smoke.NewRoot()));

    static byte[] Rec(string tag, byte[] data) =>
        [.. BitConverter.GetBytes(data.Length + 4), .. Encoding.ASCII.GetBytes(tag), .. data];

    static byte[] I32(int v) => BitConverter.GetBytes(v);

    static byte[] PupDmd() =>
        [
            .. I32(20),
            .. Rec(
                "NAME",
                [.. I32("VR_PUPDMD".Length), .. Encoding.Unicode.GetBytes("VR_PUPDMD")]
            ),
            .. Rec("IDMD", I32(1)),
            .. Rec("ENDB", []),
        ];

    public static List<(bool, string)> Run(string root)
    {
        var folder = Path.Combine(root, "vr patch", "Table");
        var vpx = Path.Combine(folder, "table.vpx");
        Directory.CreateDirectory(folder);
        using (var cfb = OpenMcdf.RootStorage.Create(vpx))
        {
            var gs = cfb.CreateStorage("GameStg");
            void Put(string name, byte[] bytes)
            {
                using var s = gs.CreateStream(name);
                s.Write(bytes, 0, bytes.Length);
            }
            Put("GameData", Rec("ENDB", []));
            Put("GameItem0", PupDmd());
        }
        var table = new InstalledTable(
            new TableManifest
            {
                GameId = "t",
                GameName = "Table",
                VpxFile = "table.vpx",
            },
            vpx,
            folder
        );
        var settings = new AppSettings
        {
            VpxDir = Path.Combine(root, "vr patch", "vpx"),
            UsePupPlugin = true,
        };
        var results = new List<(bool, string)>();

        var noVpx = VrPatch.Needed(settings, table).Count;
        Directory.CreateDirectory(settings.VpxDir);
        File.WriteAllText(
            Path.Combine(
                settings.VpxDir,
                OperatingSystem.IsWindows() ? "VPinballX_BGFX64.exe" : "VPinballX_BGFX"
            ),
            ""
        );
        File.WriteAllText(Path.Combine(settings.VpxDir, "vrtm-version.txt"), "10.9.0-1");
        var noPack = VrPatch.Needed(settings, table).Count;
        var pack = Path.Combine(folder, "pupvideos", "pack");
        Directory.CreateDirectory(pack);
        File.WriteAllText(Path.Combine(pack, "screens.pup"), "");
        File.WriteAllText(Path.Combine(pack, "playlists.pup"), "");
        var needed = VrPatch.Needed(settings, table);
        results.Add(
            (
                noVpx == 0 && noPack == 0 && needed is [{ Name: "VR_PUPDMD" }],
                "VR patch: a table is listed only with VPX 10.9 and something to draw on the cabinet"
            )
        );

        // A pack with a VR layout: checking the table leaves it as it is.
        var screens = Path.Combine(pack, "screens.pup");
        var layout = Path.Combine(pack, "PuP-Pack_Options", "VR");
        Directory.CreateDirectory(layout);
        File.WriteAllText(Path.Combine(layout, "screens.pup"), "the VR layout");
        VrPatch.Needed(settings, table);
        results.Add(
            (
                File.ReadAllText(screens).Length == 0
                    && !File.Exists(Path.Combine(pack, PupPackOptions.Marker))
                    && !Directory.Exists(Path.Combine(pack, PupPackOptions.DefaultBackup)),
                "VR patch: checking a table doesn't change its PuP pack"
            )
        );

        var applied = VrPatch.Apply(settings, table);
        results.Add(
            (
                File.ReadAllText(screens) == "the VR layout",
                "VR patch: patching puts the pack on its VR layout"
            )
        );
        results.Add(
            (
                applied.Count == 1
                    && VrDmdFix.HasBackup(vpx)
                    && VrPatch.Needed(settings, table).Count == 0,
                "VR patch: patching keeps the original, and the table isn't listed again"
            )
        );

        results.Add(
            (
                VrPatch.Describe(needed) == "Shows the DMD"
                    && VrPatch.Describe([new(1, "s", true, true)])
                        == "Fills the whole front of the backbox with the backglass",
                "VR patch: each row says what the patch does"
            )
        );
        // TMNT's option: the PuP backglass is off unless the player turns it on.
        const string option =
            "x = TMNT.Option(\"VR PUP Backglass\", 1, 2, 1, 1, 0, Array(\"Pup Off\", \"Pup On\"))\r\n";
        var ini = Path.ChangeExtension(vpx, ".ini");
        var first = VrRoomOption.PupOnForVr(vpx, option);
        var set = File.ReadAllText(ini);
        File.WriteAllText(ini, "[TableOption]\r\nVR PUP Backglass = 1.000000\r\n");
        var chosen = VrRoomOption.PupOnForVr(vpx, option);
        results.Add(
            (
                first != null
                    && set.Contains("VR_PUP_Backglass = 2")
                    && chosen == null
                    && File.ReadAllText(ini).Contains("1.000000"),
                "VR patch: a table's PuP option is turned on for a PuP pack, unless the player chose"
            )
        );
        return results;
    }
}
