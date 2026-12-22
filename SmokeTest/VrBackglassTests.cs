using System.Text;
using VrTableManager.Services;

/// <summary>
/// VPX's VR backglass moved onto a VR cabinet's backglass panel: which tables get it (an upright panel and a PuP
/// pack that shows a backglass), where it goes, and the block the script copy carries in VR only.
/// </summary>
public class VrBackglassTests
{
    [Fact]
    public void AllChecks() => Ensure.All(Run(Smoke.NewRoot()));

    static byte[] Rec(string tag, byte[] data) =>
        [.. BitConverter.GetBytes(data.Length + 4), .. Encoding.ASCII.GetBytes(tag), .. data];

    static byte[] I32(int v) => BitConverter.GetBytes(v);

    static byte[] F32(params float[] v) => [.. v.SelectMany(BitConverter.GetBytes)];

    static byte[] WideName(string s) => [.. I32(s.Length * 2), .. Encoding.Unicode.GetBytes(s)];

    // An upright quad 1000 wide and 600 tall at y = -200, its bottom at z = 1000; no scale or rotation.
    static byte[] Panel(string name, string image, params byte[][] extra) =>
        PanelDownTo(1000, name, image, extra);

    static byte[] PanelDownTo(float bottom, string name, string image, params byte[][] extra) =>
        [
            .. I32(19),
            .. Rec("VPOS", F32(0, 0, 0, 0)),
            .. Rec("VSIZ", F32(1, 1, 1, 0)),
            .. Enumerable.Range(0, 9).SelectMany(i => Rec("RTV" + i, F32(0))),
            .. Rec("IMAG", [.. I32(image.Length), .. Encoding.Latin1.GetBytes(image)]),
            .. Rec("NAME", WideName(name)),
            .. Rec("M3VN", I32(4)),
            .. Rec(
                "M3DX",
                F32(
                    0,
                    -200,
                    1600,
                    0,
                    1,
                    0,
                    0,
                    0,
                    1000,
                    -200,
                    1600,
                    0,
                    1,
                    0,
                    1,
                    0,
                    1000,
                    -200,
                    bottom,
                    0,
                    1,
                    0,
                    1,
                    1,
                    0,
                    -200,
                    bottom,
                    0,
                    1,
                    0,
                    0,
                    1
                )
            ),
            .. extra.SelectMany(e => e),
            .. Rec("ENDB", []),
        ];

    // Turns a test panel about the table's Y axis (RTV1).
    static byte[] Turned(byte[] item, float degrees)
    {
        BitConverter.GetBytes(degrees).CopyTo(item, item.AsSpan().IndexOf("RTV1"u8) + 4);
        return item;
    }

    // Terminator 2's BGDark: 1242 × 900, centred at (474, -968). Its saved FLAX and FLAY are stale.
    static byte[] DarkArt(string name) =>
        [
            .. I32(20),
            .. Rec("FHEI", F32(1240)),
            .. Rec("FLAX", F32(100)),
            .. Rec("FLAY", F32(-100)),
            .. Rec("FROX", F32(-90)),
            .. Rec("NAME", WideName(name)),
            .. new[]
            {
                (-147f, -1418f),
                (-147f, -518f),
                (1095f, -518f),
                (1095f, -1418f),
            }.SelectMany(c =>
                (byte[])
                    [.. Rec("DPNT", []), .. Rec("VCEN", F32(c.Item1, c.Item2)), .. Rec("ENDB", [])]
            ),
            .. Rec("ENDB", []),
        ];

    // Puts the table's width (RGHT) before the script in GameData.
    static void SetWidth(string vpx, float width)
    {
        using var cfb = OpenMcdf.RootStorage.Open(vpx, FileMode.Open, FileAccess.ReadWrite);
        using var s = cfb.OpenStorage("GameStg").OpenStream("GameData");
        var old = new byte[s.Length];
        s.ReadExactly(old);
        s.Position = 0;
        s.Write([.. Rec("RGHT", F32(width)), .. old]);
        s.Flush();
    }

    static void AddCollection(string vpx, string name, string item)
    {
        using var cfb = OpenMcdf.RootStorage.Open(vpx, FileMode.Open, FileAccess.ReadWrite);
        using var s = cfb.OpenStorage("GameStg").CreateStream("Collection0");
        s.Write([
            .. Rec("NAME", WideName(name)),
            .. Rec("ITEM", WideName(item)),
            .. Rec("ENDB", []),
        ]);
        s.Flush();
    }

    static byte[] Str(string s) => [.. I32(s.Length), .. Encoding.Latin1.GetBytes(s)];

    // A flasher as VPX 10.8 saves one (IDMD, two drag points), or 10.8.1 (RDMD/RSTL): a PuP DMD when named so.
    static byte[] Flasher(string name, int idmd = 0, bool modern = false) =>
        [
            .. I32(20),
            .. Rec("FHEI", F32(50)),
            .. Rec("FROX", F32(0)),
            .. Rec("COLR", I32(0)),
            .. Rec("NAME", WideName(name)),
            .. Rec("IMAG", Str("bulb")),
            .. Rec("FALP", I32(0)),
            .. Rec("FVIS", I32(1)),
            .. (modern ? [.. Rec("RDMD", I32(4)), .. Rec("RSTL", I32(2))] : Rec("IDMD", I32(idmd))),
            .. Rec("FLDB", F32(0)),
            .. Rec("LMAP", Str("light")),
            .. Rec("LOCK", I32(1)),
            .. Rec("LAYR", I32(0)),
            .. Rec("LVIS", I32(1)),
            .. Rec("DPNT", []),
            .. Rec("VCEN", F32(1, 2)),
            .. Rec("POSZ", F32(0)),
            .. Rec("ENDB", []),
            .. Rec("DPNT", []),
            .. Rec("VCEN", F32(3, 4)),
            .. Rec("POSZ", F32(0)),
            .. Rec("ENDB", []),
            .. Rec("ENDB", []),
        ];

    /// <summary>A GameItem's type, its own records (to the first drag point) and its drag points' centres.</summary>
    static (int Type, Dictionary<string, byte[]> Fields, List<(float X, float Y)> Points) ReadItem(
        string vpx,
        int item
    )
    {
        using var cfb = OpenMcdf.RootStorage.OpenRead(vpx);
        using var s = cfb.OpenStorage("GameStg").OpenStream("GameItem" + item);
        var d = new byte[s.Length];
        s.ReadExactly(d);
        var fields = new Dictionary<string, byte[]>();
        var points = new List<(float, float)>();
        var inPoints = false;
        for (var p = 4; p + 8 <= d.Length; )
        {
            var len = BitConverter.ToInt32(d, p);
            var tag = Encoding.ASCII.GetString(d, p + 4, 4);
            var data = d[(p + 8)..(p + 4 + len)];
            inPoints |= tag == "DPNT";
            if (inPoints && tag == "VCEN")
            {
                points.Add((BitConverter.ToSingle(data, 0), BitConverter.ToSingle(data, 4)));
            }
            else if (!inPoints)
            {
                fields.TryAdd(tag, data);
            }
            p += 4 + len;
        }
        return (BitConverter.ToInt32(d, 0), fields, points);
    }

    // A 1000×600 picture: a 20 KB flat colour, or 2 MB of artwork.
    static byte[] Image(string name, int bytes) =>
        [
            .. Rec("NAME", [.. I32(name.Length), .. Encoding.Latin1.GetBytes(name)]),
            .. Rec("WDTH", I32(1000)),
            .. Rec("HGHT", I32(600)),
            .. Rec("JPEG", new byte[bytes]),
            .. Rec("ENDB", []),
        ];

    static string Table(
        string root,
        string name,
        byte[][] items,
        byte[][] images,
        bool? pupBackglass,
        string script = "Option Explicit\r\n"
    )
    {
        var dir = Path.Combine(root, "vr backglass", name);
        var pack = Path.Combine(dir, "pupvideos", "pack");
        Directory.CreateDirectory(pack);
        if (pupBackglass is { } shows)
        {
            File.WriteAllText(
                Path.Combine(pack, "screens.pup"),
                "ScreenNum,ScreenDes,PlayList,PlayFile,Loopit,Active,Priority,CustomPos\r\n2,Backglass,,,0,off,1,\r\n"
                    + (shows ? "12,BackglassVideos,,,0,ForceBack,0,\"2,14,15,72,63\"\r\n" : "")
            );
        }
        else
        {
            // A media-only pack (Stranger Things): playlists, no screens.pup.
            Directory.CreateDirectory(Path.Combine(pack, "videoattract"));
            File.WriteAllBytes(Path.Combine(pack, "videoattract", "attract.mp4"), [0]);
        }
        var path = Path.Combine(dir, name + ".vpx");
        using var cfb = OpenMcdf.RootStorage.Create(path);
        var gs = cfb.CreateStorage("GameStg");
        void Put(string n, byte[] bytes)
        {
            using var s = gs.CreateStream(n);
            s.Write(bytes, 0, bytes.Length);
        }
        var code = Encoding.Latin1.GetBytes(script);
        Put("GameData", [.. I32(4), .. "CODE"u8, .. I32(code.Length), .. code, .. Rec("ENDB", [])]);
        for (var i = 0; i < items.Length; i++)
        {
            Put("GameItem" + i, items[i]);
        }
        for (var i = 0; i < images.Length; i++)
        {
            Put("Image" + i, images[i]);
        }
        return path;
    }

    public static List<(bool, string)> Run(string root)
    {
        var results = new List<(bool, string)>();
        var blank = Table(
            root,
            "blank",
            [Panel("PinCab_Backglass", "backglassimage")],
            [Image("backglassimage", 20_000)],
            pupBackglass: true
        );
        var p = VrBackglass.Find(blank);
        results.Add(
            (
                p is { Panel: "PinCab_Backglass" }
                    && Math.Abs(p.X - 500) < 0.01
                    && Math.Abs(p.Y - (-185)) < 0.01
                    && Math.Abs(p.Height - 1300) < 0.01
                    && Math.Abs(p.RotX + 90) < 0.01,
                "VR backglass: a blank upright cabinet panel gets VPX's backglass centred on it, 15 in front, upright"
            )
        );

        var art = Table(
            root,
            "art",
            [Panel("PinCab_Backglass", "backglassimage")],
            [Image("backglassimage", 2_000_000)],
            pupBackglass: true
        );
        var noPup = Table(root, "no pup", [Panel("PinCab_Backglass", "")], [], pupBackglass: false);
        // Rocky Legends: art on a panel named Primary_backglass01, and a pack with a video backglass.
        var numbered = Table(
            root,
            "numbered",
            [Panel("Primary_backglass01", "backglass")],
            [Image("backglass", 2_000_000)],
            pupBackglass: true
        );
        results.Add(
            (
                VrBackglass.Find(art) is { Panel: "PinCab_Backglass" }
                    && VrBackglass.Find(numbered) is { Panel: "Primary_backglass01" }
                    && VrBackglass.Find(noPup) == null,
                "VR backglass: also over a panel with art (Rocky Legends' Primary_backglass01); not without a PuP pack that shows a backglass"
            )
        );

        // Austin Powers: one squarish panel (1000 × 1000) covers the speaker panel too, with the DMD at the bottom.
        byte[] dmd =
        [
            .. I32(20),
            .. Rec("FHEI", F32(700)),
            .. Rec("NAME", WideName("DMD")),
            .. Rec("ENDB", []),
        ];
        var whole = PanelDownTo(600, "PinCab_Backglass", "art");
        var withDmd = VrBackglass.Find(
            Table(root, "whole front", [whole, dmd], [], pupBackglass: true)
        );
        var noDmd = VrBackglass.Find(Table(root, "square", [whole], [], pupBackglass: true));
        results.Add(
            (
                withDmd != null
                    && Math.Abs(withDmd.Height - (1600 - 1000 / 1.36 / 2)) < 0.01
                    && noDmd != null
                    && Math.Abs(noDmd.Height - 1100) < 0.01,
                "VR backglass: a squarish panel with a DMD at the bottom gets VPX's backglass on its top part; without one, its centre"
            )
        );
        var mesh = PanelDownTo(600, "PinCab_Backglass", "art", Rec("U3DM", I32(1)));
        var fill = Table(
            root,
            "fill",
            [mesh, dmd, Flasher("Lamp", modern: true)],
            [],
            pupBackglass: true
        );
        var offered = VrDmdFix.Find(fill);
        VrDmdFix.Apply(fill);
        results.Add(
            (
                offered is [{ Item: 0, WholeFront: true }]
                    && VrBackglass.HasOwnDisplay(fill)
                    && BitConverter.ToSingle(ReadItem(fill, 0).Fields["FLDB"]) is > 400 and < 402
                    && VrDmdFix.BackupIsOriginal(fill),
                "VR backglass: a panel covering the whole front is offered as a display, and can be put back"
            )
        );

        VrDmdFix.Undo(fill);
        // A DMD the fix put in front (bias -10000) doesn't push the display to the end of the draw order.
        byte[] frontDmd =
        [
            .. I32(20),
            .. Rec("FHEI", F32(700)),
            .. Rec("FLDB", F32(-10000)),
            .. Rec("NAME", WideName("DMD")),
            .. Rec("ENDB", []),
        ];
        var front = Table(
            root,
            "front dmd",
            [mesh, frontDmd, Flasher("Lamp", modern: true)],
            [],
            pupBackglass: true
        );
        VrDmdFix.Apply(front);
        results.Add(
            (
                VrDmdFix.Find(fill).Count == 1
                    && BitConverter.ToSingle(ReadItem(front, 0).Fields["FLDB"]) is > 400 and < 402,
                "VR backglass: the whole-front fix undoes, and keeps its place in the draw order beside a DMD drawn in front"
            )
        );

        static byte[] Flat(int visible) =>
            [
                .. I32(20),
                .. Rec("FHEI", F32(900)),
                .. Rec("NAME", WideName("VRBG")),
                .. Rec("IMAG", Str("backglassimage")),
                .. Rec("FVIS", I32(visible)),
                .. Rec("DPNT", []),
                .. Rec("VCEN", F32(1, 2)),
                .. Rec("ENDB", []),
                .. Rec("ENDB", []),
            ];
        var flat = Table(root, "flat", [Flat(1)], [], pupBackglass: true);
        var overlay = Table(root, "overlay", [Flat(0)], [], pupBackglass: true);
        var flatOffer = VrDmdFix.Find(flat);
        VrDmdFix.Apply(flat);
        var flatApplied = VrBackglass.HasOwnDisplay(flat) && VrDmdFix.BackupIsOriginal(flat);
        VrDmdFix.Undo(flat);
        results.Add(
            (
                flatOffer is [{ Item: 0, Backglass: true }]
                    && flatApplied
                    && !VrBackglass.HasOwnDisplay(flat)
                    && VrDmdFix.Find(overlay).Count == 0,
                "VR backglass: a flat backglass screen is fixed and put back; a hidden one is left alone"
            )
        );

        var topper = Table(
            root,
            "topper",
            [
                Panel("Primary_Backglass_no_grill", "art"),
                Panel("Primary_Topper_screen", "backglassimage"),
            ],
            [],
            pupBackglass: true
        );
        var artwork = Table(
            root,
            "artwork",
            [Flasher("Lamp", modern: true), Panel("Screen", "backglassimage", Rec("U3DM", I32(1)))],
            [Image("backglassimage", 2_000_000)],
            pupBackglass: false
        );
        File.WriteAllText(Backglasses.PathFor(artwork), "");
        results.Add(
            (
                VrBackglass.Find(topper) is { Panel: "Primary_Backglass_no_grill" }
                    && VrBackglass.FindScreen(artwork) != null,
                "VR backglass: a topper isn't the screen; a .directb2s is offered over real artwork too"
            )
        );

        // The block has to compile: a syntax error stops the whole table script (Austin Powers).
        var vbs = Path.Combine(root, "vr backglass", "block.vbs");
        File.WriteAllText(
            vbs,
            VrBackglass
                .WithScript("Option Explicit\r\n", p, @"C:\t\r.txt")
                .Replace("Option Explicit\r\n", "Option Explicit\r\nWScript.Quit 0\r\n")
        );
        using var cscript = System.Diagnostics.Process.Start("cscript", ["//nologo", vbs]);
        results.Add(
            (
                cscript.WaitForExit(30_000) && cscript.ExitCode == 0,
                "VR backglass: the script block compiles as VBScript"
            )
        );

        // Rocky Legends: its VPX 10.8 backglass screen shows "backglassimage" (a mesh, which VPX 10.9 doesn't convert)
        // in front of art on Primary_backglass01. The screen wins; two such screens leave it alone.
        var captured = Table(
            root,
            "captured",
            [Panel("Primary_backglass01", "backglass"), Panel("PinCab_DMDglass", "BackglassImage")],
            [Image("backglass", 2_000_000), Image("BackglassImage", 20_000)],
            pupBackglass: true
        );
        var twoScreens = Table(
            root,
            "two screens",
            [Panel("Screen1", "backglassimage"), Panel("Screen2", "backglassimage")],
            [Image("backglassimage", 20_000)],
            pupBackglass: true
        );
        results.Add(
            (
                VrBackglass.Find(captured) is { Panel: "PinCab_DMDglass" }
                    && VrBackglass.Find(twoScreens) == null,
                "VR backglass: the cabinet's backglassimage screen wins over a panel named as one (Rocky Legends' PinCab_DMDglass)"
            )
        );

        // The table fix for such a screen (a mesh, so VPX 10.9 leaves it dark): replaced with a backglass display of its
        // size, copied from one of the table's flashers, with the screen's name, visibility and layer, drawn first.
        byte[] Screen(string image = "backglassimage", int mesh = 1) =>
            Panel(
                "PinCab_DMDglass",
                image,
                Rec("TVIS", I32(0)),
                Rec("U3DM", I32(mesh)),
                Rec("PIDB", F32(2)),
                Rec("LAYR", I32(7))
            );
        var screenVpx = Table(
            root,
            "screen",
            [Flasher("Bulb"), Screen()],
            [Image("backglassimage", 20_000)],
            pupBackglass: true
        );
        var noTemplate = Table(root, "screen no flasher", [Screen()], [], pupBackglass: true);
        var notMesh = Table(
            root,
            "screen not mesh",
            [Flasher("Bulb"), Screen(mesh: 0)],
            [],
            pupBackglass: true
        );
        var screenNoPup = Table(
            root,
            "screen no pup",
            [Flasher("Bulb"), Screen()],
            [],
            pupBackglass: false
        );
        results.Add(
            (
                VrBackglass.FindScreen(screenVpx) is { Item: 1, Name: "PinCab_DMDglass" }
                    && VrDmdFix.Find(screenVpx) is [{ Item: 1, Backglass: true }]
                    && VrBackglass.FindScreen(noTemplate) == null
                    && VrBackglass.FindScreen(notMesh) == null
                    && VrBackglass.FindScreen(screenNoPup) == null
                    && !VrBackglass.HasOwnDisplay(screenVpx),
                "VR backglass fix: found for a mesh backglassimage screen with a PuP backglass; not without a flasher to copy, for a non-mesh one (VPX converts it), or without a backglass to show"
            )
        );
        // A .directb2s alone is something to show there too (Hearts Gain): the screen is fixed, a DMD isn't.
        var b2sOnly = Table(
            root,
            "screen b2s only",
            [Flasher("PUPDMD", idmd: 1), Screen()],
            [],
            pupBackglass: false
        );
        Directory.Delete(
            Path.Combine(Path.GetDirectoryName(b2sOnly)!, "pupvideos"),
            recursive: true
        );
        File.WriteAllBytes(Backglasses.PathFor(b2sOnly), [0]);
        var b2sBefore = File.ReadAllBytes(b2sOnly);
        var b2sFound = VrDmdFix.Find(b2sOnly, dmds: false);
        var b2sApplied = VrDmdFix.Apply(b2sOnly, dmds: false);
        results.Add(
            (
                b2sFound is [{ Item: 1, Backglass: true }]
                    && b2sApplied.Count == 1
                    && VrBackglass.HasOwnDisplay(b2sOnly)
                    && VrDmdFix.Find(b2sOnly) is [{ Item: 0, Backglass: false }],
                "VR backglass fix: also for a table with only a .directb2s, leaving its DMD flasher alone when asked to"
            )
        );

        // The .directb2s removed afterwards: the DMD left alone doesn't make the backup an older version.
        File.Delete(Backglasses.PathFor(b2sOnly));
        var stillOriginal = VrDmdFix.BackupIsOriginal(b2sOnly);
        // A PuP pack added later: its DMD fix keeps the backup from before the first fix, and Undo puts that back.
        VrDmdFix.Apply(b2sOnly);
        var keptOriginal = File.ReadAllBytes(VrDmdFix.BackupPath(b2sOnly)).SequenceEqual(b2sBefore);
        VrDmdFix.Undo(b2sOnly);
        results.Add(
            (
                stillOriginal
                    && keptOriginal
                    && File.ReadAllBytes(b2sOnly).SequenceEqual(b2sBefore),
                "VR backglass fix: a later DMD fix keeps the backup from before the first one, and Undo restores it"
            )
        );

        // With VPX's B2S plugin off, a .directb2s shows nothing on the screen.
        var b2sOff = Table(
            root,
            "screen b2s off",
            [Flasher("Bulb"), Screen()],
            [],
            pupBackglass: false
        );
        File.WriteAllBytes(Backglasses.PathFor(b2sOff), [0]);
        results.Add(
            (
                VrBackglass.FindScreen(b2sOff) != null
                    && VrBackglass.FindScreen(b2sOff, backglassFile: false) == null,
                "VR backglass fix: a .directb2s doesn't count while the B2S plugin is off"
            )
        );

        var screenBefore = File.ReadAllBytes(screenVpx);
        var applied = VrDmdFix.Apply(screenVpx);
        var (type, f, points) = ReadItem(screenVpx, 1);
        float F(string tag) => BitConverter.ToSingle(f[tag], 0);
        int I(string tag) => BitConverter.ToInt32(f[tag], 0);
        results.Add(
            (
                applied is [{ Backglass: true }]
                    && type == 20
                    && Encoding.Unicode.GetString(f["NAME"], 4, BitConverter.ToInt32(f["NAME"], 0))
                        == "PinCab_DMDglass"
                    && I("RDMD") == 4
                    && I("RSTL") == 1
                    && !f.ContainsKey("IDMD")
                    && I("FVIS") == 0
                    && I("COLR") == 0xFFFFFF
                    && I("FALP") == 100
                    && I("IMAG") == 0
                    && I("LMAP") == 0
                    && Math.Abs(F("FLDB") - 10000) < 0.001
                    && I("LAYR") == 7
                    && Math.Abs(F("FHEI") - 1300) < 0.01
                    && Math.Abs(F("FROX") + 90) < 0.01
                    && points.Count == 4
                    && Math.Abs(points[0].X) < 0.01
                    && Math.Abs(points[2].X - 1000) < 0.01
                    && Math.Abs(points[0].Y - (-500)) < 0.01
                    && Math.Abs(points[2].Y - 100) < 0.01
                    && VrBackglass.HasOwnDisplay(screenVpx)
                    && VrDmdFix.Find(screenVpx).Count == 0
                    && VrBackglass.Find(screenVpx) == null
                    && File.ReadAllBytes(VrDmdFix.BackupPath(screenVpx))
                        .SequenceEqual(screenBefore),
                "VR backglass fix: the screen becomes a 1000×600 display on its face (no closer) showing VPX's Backglass window, hidden like the screen, drawn first (depth bias 10000), with its layer; the original is backed up"
            )
        );
        VrDmdFix.Undo(screenVpx);
        results.Add(
            (
                File.ReadAllBytes(screenVpx).SequenceEqual(screenBefore)
                    && !VrDmdFix.HasBackup(screenVpx),
                "VR backglass fix: undo puts the original back"
            )
        );

        // A table whose PuP DMD was fixed before this app fixed backglass screens: the backup is still its original.
        var dmdOriginal = Table(
            root,
            "dmd fixed before",
            [Flasher("PUPDMD", idmd: 1), Screen()],
            [],
            pupBackglass: true
        );
        var dmdFixed = Table(
            root,
            "dmd fixed before now",
            [Flasher("PUPDMD", modern: true), Screen()],
            [],
            pupBackglass: true
        );
        var originalBytes = File.ReadAllBytes(dmdOriginal);
        File.Copy(dmdOriginal, VrDmdFix.BackupPath(dmdOriginal));
        File.Copy(dmdFixed, dmdOriginal, overwrite: true);
        var needed = VrDmdFix.Find(dmdOriginal);
        var keeps = VrDmdFix.BackupIsOriginal(dmdOriginal);
        VrDmdFix.Apply(dmdOriginal);
        results.Add(
            (
                needed is [{ Backglass: true }]
                    && keeps
                    && File.ReadAllBytes(VrDmdFix.BackupPath(dmdOriginal))
                        .SequenceEqual(originalBytes)
                    && VrBackglass.HasOwnDisplay(dmdOriginal)
                    && !VrDmdFix.BackupIsOriginal(screenVpx),
                "VR backglass fix: on a table whose DMD was fixed earlier, the backup (its original) is kept"
            )
        );

        // ...but not when the table was updated since (another script): the backup is an older version.
        var updated = Table(
            root,
            "dmd fixed before, updated",
            [Flasher("PUPDMD", idmd: 1), Screen()],
            [],
            pupBackglass: true
        );
        File.Copy(updated, VrDmdFix.BackupPath(updated));
        File.Copy(
            Table(
                root,
                "dmd fixed before, updated now",
                [Flasher("PUPDMD", modern: true), Screen()],
                [],
                pupBackglass: true,
                script: "Option Explicit\r\n' v2\r\n"
            ),
            updated,
            overwrite: true
        );
        var updatedNow = File.ReadAllBytes(updated);
        var stale = !VrDmdFix.BackupIsOriginal(updated);
        VrDmdFix.Apply(updated);
        results.Add(
            (
                stale && File.ReadAllBytes(VrDmdFix.BackupPath(updated)).SequenceEqual(updatedNow),
                "VR backglass fix: a table updated since its DMD fix gets its new version backed up, not the old one kept"
            )
        );

        // A script that uses the screen as a primitive would stop with an error once it's a flasher: no fix offered.
        var primitiveUse = Table(
            root,
            "screen used as primitive",
            [Flasher("Bulb"), Screen()],
            [],
            pupBackglass: true,
            script: "Sub Init\r\n\tPinCab_DMDglass.BlendDisableLighting = 1\r\nEnd Sub\r\n"
        );
        var flasherUse = Table(
            root,
            "screen used as flasher",
            [Flasher("Bulb"), Screen()],
            [],
            pupBackglass: true,
            script: "Sub Init\r\n\tPinCab_DMDglass.Visible = 1 ' PinCab_DMDglass.Image = \"x\"\r\nRem PinCab_DMDglass.Z = 1\r\nEnd Sub\r\n"
        );
        results.Add(
            (
                VrBackglass.FindScreen(primitiveUse) == null
                    && VrBackglass.FindScreen(flasherUse) != null
                    && !VrBackglass.ScriptKeepsWorking(
                        "For Each obj In VRCabinet\r\n\tobj.Image = \"dark\"\r\nNext\r\n",
                        "PinCab_DMDglass",
                        ["VRCabinet"]
                    )
                    && VrBackglass.ScriptKeepsWorking(
                        "For Each obj In VRCabinet : obj.Visible = 0 : Next\r\nOther.Image = \"x\"\r\n",
                        "PinCab_DMDglass",
                        ["VRCabinet"]
                    )
                    && !VrBackglass.ScriptKeepsWorking(
                        "VRCabinet(3).Size_X = 2\r\n",
                        "PinCab_DMDglass",
                        ["VRCabinet"]
                    )
                    && !VrBackglass.ScriptKeepsWorking(
                        "With PinCab_DMDglass\r\n\t.Image = \"x\"\r\nEnd With\r\n",
                        "PinCab_DMDglass",
                        []
                    ),
                "VR backglass fix: not offered when the script uses the screen (by name, or through a collection) in a way a display doesn't support; comments don't count"
            )
        );

        // A template flasher saved without some of the settings the display needs still gets them.
        var bareTemplate = Table(
            root,
            "screen bare template",
            [
                [
                    .. I32(20),
                    .. Rec("NAME", WideName("Old")),
                    .. Rec("DPNT", []),
                    .. Rec("VCEN", F32(1, 2)),
                    .. Rec("ENDB", []),
                    .. Rec("ENDB", []),
                ],
                Screen(),
            ],
            [],
            pupBackglass: true
        );
        VrDmdFix.Apply(bareTemplate);
        var (_, bf, _) = ReadItem(bareTemplate, 1);
        results.Add(
            (
                bf.ContainsKey("FHEI")
                    && BitConverter.ToInt32(bf["COLR"], 0) == 0xFFFFFF
                    && BitConverter.ToInt32(bf["FALP"], 0) == 100
                    && Math.Abs(BitConverter.ToSingle(bf["FLDB"], 0) - 10000) < 0.001
                    && BitConverter.ToInt32(bf["RDMD"], 0) == 4
                    && BitConverter.ToInt32(bf["LAYR"], 0) == 7
                    && VrBackglass.HasOwnDisplay(bareTemplate),
                "VR backglass fix: settings the copied flasher lacks (an older VPX's) are added"
            )
        );

        // Rocky Legends on its "PuP on FullDMD" layout: screen 2 on, but only playing one video once; the show is
        // on screen 5. The table's own backglass art stays. A trigger on screen 2, or a looping start video, counts.
        var fullDmd = Table(
            root,
            "pup on fulldmd",
            [Panel("Primary_backglass01", "backglass")],
            [Image("backglass", 2_000_000)],
            pupBackglass: true
        );
        var fullDmdPack = Path.Combine(Path.GetDirectoryName(fullDmd)!, "pupvideos", "pack");
        string Screens(string loop) =>
            "ScreenNum,ScreenDes,PlayList,PlayFile,Loopit,Active,Priority,CustomPos\r\n"
            + $"2,Backglass,Topper,Backglass.mp4,{loop},show,,\r\n"
            + "12,BackglassVideos,,,0,ForceBack,0,\"5,14,15,72,63\"\r\n";
        File.WriteAllText(Path.Combine(fullDmdPack, "screens.pup"), Screens("0"));
        const string triggerHead =
            "ID,Active,Descript,Trigger,ScreenNum,PlayList,PlayFile,Volume,Priority,Length,Counter,RestSeconds,Loop,Defaults\r\n";
        File.WriteAllText(
            Path.Combine(fullDmdPack, "triggers.pup"),
            triggerHead + "83,1,MOVIE,E800,12,Backglass,fond.mp4,1,3,,,,Loop,0\r\n"
        );
        var onlyOnce = VrBackglass.Find(fullDmd);
        File.WriteAllText(
            Path.Combine(fullDmdPack, "triggers.pup"),
            triggerHead + "84,1,BG,E801,2,Backglass,fond.mp4,1,3,,,,Loop,0\r\n"
        );
        var triggered = VrBackglass.Find(fullDmd);
        File.Delete(Path.Combine(fullDmdPack, "triggers.pup"));
        File.WriteAllText(Path.Combine(fullDmdPack, "screens.pup"), Screens("1"));
        var looping = VrBackglass.Find(fullDmd);
        results.Add(
            (
                onlyOnce == null && triggered != null && looping != null,
                "VR backglass: not for a pack whose screen 2 only plays one video once (Rocky's PuP on FullDMD); a trigger or loop on it counts"
            )
        );

        // Stranger Things: a media-only pack (no screens.pup) whose script opens screen 2 itself.
        const string opensBackglass =
            "Const pBackglass=2\r\nSet PuPlayer = CreateObject(\"PinUpPlayer.PinDisplay\")\r\nPuPlayer.Init pBackglass,\"STLE\"\r\n"
            + "PuPlayer.SetScreenex pBackglass,0,0,0,0,0\r\n";
        var scripted = Table(
            root,
            "scripted",
            [Panel("Primary_Backglass", "BackglassImage")],
            [Image("BackglassImage", 20_000)],
            pupBackglass: null,
            script: opensBackglass
        );
        var scriptedDmdOnly = Table(
            root,
            "scripted dmd only",
            [Panel("Primary_Backglass", "BackglassImage")],
            [Image("BackglassImage", 20_000)],
            pupBackglass: null,
            script: "Set PuPlayer = CreateObject(\"PinUpPlayer.PinDisplay\")\r\nPuPlayer.Init pDMD,\"x\"\r\n"
        );
        results.Add(
            (
                VrBackglass.Find(scripted) is { Panel: "Primary_Backglass" }
                    && VrBackglass.Find(scriptedDmdOnly) == null
                    && !RomDetector.OpensPupBackglass("Controller.Init 2, \"x\"\r\n"),
                "VR backglass: a pack without screens.pup gets it when the script opens PuP's screen 2 (Stranger Things), not otherwise"
            )
        );

        // Fish Tales names its panel VR_Backglass, the name VPX gives its own: the script couldn't tell them apart.
        var sameName = Table(
            root,
            "same name",
            [Panel("VR_Backglass", "")],
            [],
            pupBackglass: true
        );
        var block = VrBackglass.WithScript("", p);
        results.Add(
            (
                VrBackglass.Find(sameName) == null
                    && block.Contains("vrtmName = \"vr_backglass\" Or (Len(vrtmName) = 15")
                    && !block.Contains("Left(vrtmItem.Name"),
                "VR backglass: only VPX's own vr_backglass / vr_backglass### is moved; a table with an item of that name is left alone"
            )
        );

        // The script copy: the block in VR, gone again on the desktop; never twice.
        var withBlock = VrBackglass.WithScript("Option Explicit\r\n", p);
        var again = VrBackglass.WithScript(withBlock, p);
        results.Add(
            (
                withBlock.Contains("vrtmItem.X = 500\r\n")
                    && withBlock.Contains("vrtmItem.Y = -185\r\n")
                    && withBlock.Contains("vrtmItem.Height = 1300\r\n")
                    && withBlock.Contains("vrtmItem.RotX = -90\r\n")
                    && again == withBlock
                    && VrBackglass.WithScript(withBlock, null) == "Option Explicit\r\n",
                "VR backglass: the script block moves vr_backglass*, isn't added twice, and comes out again"
            )
        );

        // The call runs first (after Option Explicit), so an error in the table's own top-level code can't skip it.
        const string tableCode = "' table\r\nDim x\r\nx = 1 / 0\r\n";
        var called = VrBackglass.WithScript("Option Explicit\r\n" + tableCode, p, @"C:\t\r.txt");
        var bare = VrBackglass.WithScript(tableCode, p);
        results.Add(
            (
                called.StartsWith("Option Explicit\r\nVrtmPlaceVrBackglass ")
                    && called.IndexOf("Sub VrtmPlaceVrBackglass", StringComparison.Ordinal)
                        > called.IndexOf("x = 1 / 0", StringComparison.Ordinal)
                    && called.Contains("CreateTextFile(\"C:\\t\\r.txt\", True)")
                    && !called.Contains("IIf(")
                    && bare.StartsWith("VrtmPlaceVrBackglass ")
                    && VrBackglass.WithScript(called, null) == "Option Explicit\r\n" + tableCode
                    && VrBackglass.WithScript(bare, null) == tableCode,
                "VR backglass: the call goes at the top (after Option Explicit), reports to a file, and comes out cleanly"
            )
        );

        // Stranger Things: its VR room is a table option; at Off the script draws no VR cabinet.
        const string roomScript =
            "Sub Table1_OptionEvent(ByVal eventId)\r\n"
            + "\t'VRRoomChoice = Table1.Option(\"VR Room Old\", 0, 2, 1, 0, 0)\r\n"
            + "\tVRRoomChoice = Table1.Option(\"VR Room\", 0, 4, 1, 4, 0, Array(\"Off\", \"Minimal Room\", \"Hallway\", \"Mall\", \"VR_ByersHouse\"))\r\n"
            + "End Sub\r\n";
        var roomDir = Path.Combine(root, "vr room option");
        Directory.CreateDirectory(roomDir);
        var roomVpx = Path.Combine(roomDir, "st.vpx");
        var roomIni = Path.Combine(roomDir, "st.ini");
        File.WriteAllText(
            roomIni,
            "[TableOption]\r\nRails Visible = 0.000000\r\nVR Room = 0.000000\r\n"
        );
        var roomLog = VrRoomOption.ForVr(roomVpx, roomScript);
        var roomSet = IniFile.Read(roomIni)[("TableOption", "VR_Room")];
        var roomAgain = VrRoomOption.ForVr(roomVpx, roomScript);
        File.WriteAllText(roomIni, "[TableOption]\r\nVR Room = 2.000000\r\n");
        var roomChosen = VrRoomOption.ForVr(roomVpx, roomScript);
        // Default Off, nothing saved: the first room.
        File.Delete(roomIni);
        var firstLog = VrRoomOption.ForVr(
            roomVpx,
            "x = Table1.Option(\"VRRoom\", 0, 2, 1, 0, 0)\r\n"
        );
        var first = IniFile.Read(roomIni)[("TableOption", "VRRoom")];
        results.Add(
            (
                roomLog
                    == "table option \"VR Room\" was Off (no VR cabinet), set to VR_ByersHouse for VR"
                    && roomSet == "4"
                    && roomAgain == null
                    && roomChosen == null
                    && IniFile.Read(roomIni)[("TableOption", "VRRoom")] == "1"
                    && firstLog != null
                    && first == "1"
                    && VrRoomOption.Find(
                        "x = Table1.Option(\"VR Room\", 1, 3, 1, 1, 0, Array(\"Min\", \"Hall\", \"Mall\"))\r\n"
                    ) == null,
                "VR room option: Off goes to the table's default room (or the first) for VR; a room picked stays"
            )
        );

        // Only an option named just "VR Room" (not "VR Room Size"); a Rem comment doesn't count; a label may hold
        // a parenthesis; a key the .ini has with underscores is the one changed.
        File.WriteAllText(roomIni, "[TableOption]\r\nVR_Room = 0.000000\r\n");
        var underscoreLog = VrRoomOption.ForVr(
            roomVpx,
            "Rem x = Table1.Option(\"VR Room\", 0, 1, 1, 0, 0)\r\n"
                + "y = Table1.Option(\"VR Room Size\", 0, 2, 1, 0, 0)\r\n"
                + "z = Table1.Option(\"VR Room\", 0, 2, 1, 0, 0, Array(\"Off\", \"Bar (small)\", \"Hall\"))\r\n"
        );
        var roomValues = IniFile.Read(roomIni);
        results.Add(
            (
                underscoreLog
                    == "table option \"VR Room\" was Off (no VR cabinet), set to Bar (small) for VR"
                    && roomValues[("TableOption", "VR_Room")] == "1"
                    && !roomValues.ContainsKey(("TableOption", "VR Room"))
                    && VrRoomOption.Find("y = Table1.Option(\"VR Room Size\", 0, 2, 1, 0, 0)\r\n")
                        == null,
                "VR room option: only \"VR Room\" itself, not in a Rem comment; labels with parentheses; the .ini's own spelling of the key kept"
            )
        );

        // Die Hard Trilogy: its panel is a little wider at the bottom, and its pack shows only still pictures.
        string Skewed(string name, string playFile)
        {
            var vpx = Table(
                root,
                name,
                [Turned(Panel("PinCab_Backglass", ""), 0.12f)],
                [],
                pupBackglass: true
            );
            File.WriteAllText(
                Path.Combine(Path.GetDirectoryName(vpx)!, "pupvideos", "pack", "triggers.pup"),
                "ID,Active,Descript,Trigger,ScreenNum,PlayList,PlayFile\r\n1,1,on,D1,2,art,"
                    + playFile
                    + "\r\n"
            );
            return vpx;
        }
        results.Add(
            (
                VrBackglass.Find(Skewed("stills", "on.png")) == null,
                "VR backglass: a panel not quite square is left alone when the pack shows only stills (Die Hard Trilogy)"
            )
        );

        // Teenage Mutant Ninja Turtles: the painted panel is left just behind the PuP screen.
        var painted = Panel("PinCab_Backglass", "art");
        // VPOS y: 10 away from the player.
        BitConverter.GetBytes(-10f).CopyTo(painted, painted.AsSpan().IndexOf("VPOS"u8) + 8);
        var underPaint = Table(
            root,
            "screen over painted",
            [Flasher("Bulb"), Panel("PinCab_PUP_backglass", "backglassimage", Rec("U3DM", I32(1))), painted],
            [Image("backglassimage", 20_000)],
            pupBackglass: true
        );
        VrDmdFix.Apply(underPaint);
        var (_, last, _) = ReadItem(underPaint, 1);
        results.Add(
            (
                Math.Abs(BitConverter.ToSingle(last["FLDB"], 0) + 10000) < 0.001
                    && Math.Abs(BitConverter.ToSingle(last["FLAY"], 0) - -185) < 0.5,
                "VR backglass fix: a screen over a painted panel is drawn last, 15 in front (TMNT)"
            )
        );

        // Transformers: its panel is turned a tenth of a degree, which lifts one end about 2 units.
        results.Add(
            (
                VrBackglass.Find(Skewed("videos", "on.mp4")) is { Panel: "PinCab_Backglass", DrawLast: false },
                "VR backglass: a panel turned a fraction of a degree gets it when the pack plays video (Transformers)"
            )
        );

        // Terminator 2: the backglass is flashers the script stands up.
        const string standUp =
            "Sub SetBackglass()\r\n\tFor Each obj In VRBackglass\r\n\t\tobj.visible = 1\r\n\tNext\r\n"
            + "\tFor Each obj In VRBackglass\r\n\t\tobj.x = obj.x - 30\r\n\t\tobj.Rotx = -90\r\n"
            + "\t\tobj.height = - obj.y + 255\r\n\t\tobj.y = -75 'out\r\n\tNext\r\nEnd Sub\r\n";
        var flashers = Table(
            root,
            "flashers",
            [DarkArt("BGDark")],
            [],
            pupBackglass: true,
            script: standUp
        );
        AddCollection(flashers, "VRBackglass", "BGDark");
        var unmoved = Table(root, "unmoved", [DarkArt("BGDark")], [], pupBackglass: true);
        // Tales from the Crypt: a panel the script hides for the flashers.
        string Swapped(string name, string script)
        {
            var vpx = Table(
                root,
                name,
                [DarkArt("BGDark"), Panel("PinCab_Backglass", "")],
                [],
                pupBackglass: true,
                script: script
            );
            AddCollection(vpx, "VRBackglass", "BGDark");
            return vpx;
        }
        results.Add(
            (
                VrBackglass.Find(
                    Swapped("swapped", standUp + "BGDark.visible = 1\r\nPinCab_Backglass.visible = 0\r\n")
                ) is { Panel: "BGDark", DrawLast: true }
                    && VrBackglass.Find(Swapped("kept", standUp)) is { Panel: "PinCab_Backglass" },
                "VR backglass: flashers the script swaps for the panel get it (Tales from the Crypt)"
            )
        );

        // The flashers' picture, bigger than VPX's backglass, is offered as the display itself.
        const string swap = "BGDark.visible = 1\r\nPinCab_Backglass.visible = 0\r\n";
        var lit = Swapped("lit", standUp + swap);
        SetWidth(lit, 952); // VPX's backglass: 1142 wide, the picture 1242
        var narrow = Swapped("narrow", standUp + swap);
        SetWidth(narrow, 1100);
        var offer = VrDmdFix.Find(lit);
        VrDmdFix.Apply(lit);
        var (litType, shown, _) = ReadItem(lit, 0);
        results.Add(
            (
                offer is [{ Item: 0, Backglass: true, Art: true }]
                    && litType == 20
                    && BitConverter.ToInt32(shown["RDMD"]) == 4
                    && BitConverter.ToInt32(shown["RSTL"]) == 1
                    && VrBackglass.HasOwnDisplay(lit)
                    && VrDmdFix.BackupIsOriginal(lit)
                    && VrBackglass.Find(lit) == null
                    && VrDmdFix.Find(narrow).Count == 0,
                "VR backglass: a flasher backglass bigger than VPX's is offered as the display (Tales from the Crypt)"
            )
        );

        // Star Trek: its panel is bigger than the backglass VPX adds.
        string Sized(string name, float width)
        {
            var vpx = Table(
                root,
                name,
                [Panel("PinCab_Backglass", "", Rec("U3DM", I32(1))), Flasher("bulb")],
                [],
                pupBackglass: true
            );
            SetWidth(vpx, width);
            return vpx;
        }
        var big = Sized("oversized", 750); // VPX's backglass: 900 wide, the panel 1000
        var bigOffer = VrDmdFix.Find(big);
        VrDmdFix.Apply(big);
        results.Add(
            (
                bigOffer is [{ Item: 0, Backglass: true, Oversized: true }]
                    && VrBackglass.HasOwnDisplay(big)
                    && VrDmdFix.BackupIsOriginal(big)
                    && VrDmdFix.Find(Sized("fits", 952)).Count == 0,
                "VR backglass: a panel bigger than VPX's backglass is offered a display of its size (Star Trek)"
            )
        );

        // Game of Thrones: the backglass is a flasher saved standing up, and the panel behind it is hidden.
        var saved = DarkArt("VRBackglassFlasher");
        BitConverter.GetBytes(272.8f).CopyTo(saved, saved.AsSpan().IndexOf("FROX"u8) + 4);
        var standing = Table(
            root,
            "standing",
            [saved, Flasher("VRBackglassFlasher2")],
            [],
            pupBackglass: true
        );
        results.Add(
            (
                VrBackglass.Find(standing)
                    is { Panel: "VRBackglassFlasher", DrawLast: true, RotX: < -87 and > -88 },
                "VR backglass: a standing backglass flasher gets VPX's in front of it (Game of Thrones)"
            )
        );

        SetWidth(standing, 1000); // VPX's backglass: 1200 wide, the flasher 1242
        var standingOffer = VrDmdFix.Find(standing);
        VrDmdFix.Apply(standing);
        results.Add(
            (
                standingOffer is [{ Item: 0, Art: true }]
                    && VrBackglass.HasOwnDisplay(standing)
                    && VrDmdFix.BackupIsOriginal(standing),
                "VR backglass: a standing flasher bigger than VPX's is offered as the display (Game of Thrones)"
            )
        );

        var stood = VrBackglass.Find(flashers);
        results.Add(
            (
                stood is { Panel: "BGDark", DrawLast: true }
                    && Math.Abs(stood.X - 444) < 0.01
                    && Math.Abs(stood.Y - (-60)) < 0.01
                    && Math.Abs(stood.Height - 1223) < 0.01
                    && VrBackglass.WithScript("", stood).Contains("vrtmItem.DepthBias = -10000\r\n")
                    && !VrBackglass.WithScript("", p).Contains("DepthBias")
                    && VrBackglass.Find(unmoved) == null,
                "VR backglass: a backglass made of flashers gets it where the script puts them, drawn last"
            )
        );

        VrRoomSwitch.Prepare(blank, vr: true, enabled: true, backglass: p);
        var vrScript = File.ReadAllText(VrRoomSwitch.ScriptPath(blank));
        var placeholder = VrBackglass.TakeReport(blank);
        VrRoomSwitch.Prepare(blank, vr: false, enabled: true, backglass: p);
        results.Add(
            (
                vrScript.Contains("VrtmPlaceVrBackglass")
                    && placeholder?.StartsWith("the script never ran the block") == true
                    && VrBackglass.TakeReport(blank) == null
                    && !File.Exists(VrRoomSwitch.ScriptPath(blank))
                    && !File.Exists(VrRoomSwitch.NotePath(blank)),
                "VR backglass: a VR launch plays a script copy with the block; the desktop plays the table's own script"
            )
        );
        return results;
    }
}
